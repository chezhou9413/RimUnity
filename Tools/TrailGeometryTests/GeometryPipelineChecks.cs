using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using RimUnity;
using Object = RimUnity.Object;
using Stream = RimUnity.ParticleSystemVertexStream;

// Load a single runtime per process. All reflection and hash work is outside measurements.
internal static partial class GeometryPipelineChecks
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Type Batch = typeof(ParticleSystem).Assembly.GetType("RimUnity.ParticleDrawBatch", true);
    private static readonly Action Begin = Batch.GetMethod("Begin", Static).CreateDelegate<Action>();
    private static readonly Action End = Batch.GetMethod("End", Static).CreateDelegate<Action>();
    private static readonly Action Clear = Batch.GetMethod("Clear", Static).CreateDelegate<Action>();
    private static readonly Action<float> Advance = typeof(Time).GetMethod("Advance", Static).CreateDelegate<Action<float>>();
    private static readonly Action<ParticleSystemRenderer, ParticleSystem, Camera> Draw =
        typeof(ParticleSystemRenderer).GetMethod("Draw", Instance).CreateDelegate<Action<ParticleSystemRenderer, ParticleSystem, Camera>>();
    private static readonly Func<Mesh, object> Flush = typeof(Mesh).GetProperty("EngineMesh").GetMethod.CreateDelegate<Func<Mesh, object>>();
    private static readonly Func<Mesh> Page = GetPage();
    private static readonly IncrementalHash Hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private static bool measure;

    private static Func<Mesh> GetPage()
    {
        var pending = Expression.Field(null, Batch.GetField("pending", Static));
        return Expression.Lambda<Func<Mesh>>(Expression.Field(pending, "Mesh")).Compile();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Run(object material, string mode)
    {
        RimUnity.Runtime.NativeRuntime.InitializeOnCurrentThread();
        measure = mode == "--bench";
        bool hot = mode is "--hot" or "--hot-reference" or "--hot-check" or "--detail" or "--math" or "--focus";
        if (!hot && !measure && mode != "--snapshots") throw new ArgumentException(mode);
        Console.WriteLine($"MVID {typeof(ParticleSystem).Module.ModuleVersionId} Core {typeof(Mesh).Module.ModuleVersionId}");
        var scene = new GameObject("geometry fixture");
        try
        {
            var camera = scene.AddComponent<Camera>();
            camera.pixelRect = new Rect(0, 0, 1024, 768);
            camera.transform.position = new Vector3(-2, 1, -7);
            camera.orthographic = true;
            if (mode == "--math")
            {
                measure = true;
                VectorChecks();
                return;
            }
            if (mode == "--focus")
            {
                measure = true;
                foreach (var kind in new[] { "general", "general-split", "atlas", "sprites", "billboard" })
                    RenderCase(kind, (Material)material, camera);
                foreach (var kind in new[] { "noise-low", "noise-medium", "noise-high" }) SimCase(kind);
                Console.WriteLine("FOCUS " + Convert.ToHexString(Hash.GetHashAndReset()));
                return;
            }
            if (mode == "--detail")
            {
                Detail((Material)material, camera, false);
                Detail((Material)material, camera, true);
                return;
            }
            if (hot)
            {
                measure = mode != "--hot-check";
                HotPaths((Material)material, camera, mode == "--hot-reference");
                return;
            }
            if (!measure) CapacityCheck((Material)material, camera);
            TrailAdvance();
            foreach (bool packedFirst in new[] { true, false })
            foreach (int size in new[] { 2, 17, 33, 4, 32, 128 })
                Particles((Material)material, camera, packedFirst, size);
            Console.WriteLine("PARTICLES " + Convert.ToHexString(Hash.GetHashAndReset()));
            Strips(camera);
            Console.WriteLine("STRIPS " + Convert.ToHexString(Hash.GetHashAndReset()));
        }
        finally { Clear(); Object.DestroyImmediate(scene); Object.DestroyImmediate((Material)material); }
    }

    private static object Get(object owner, string name) => owner.GetType().GetField(name, Instance).GetValue(owner);

    private static void Measure(string name, Action frame, int iterations, bool requireZero = true)
    {
        if (!measure) return;
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < 512 || Stopwatch.GetElapsedTime(start).TotalMilliseconds < 150; i++) frame();
        for (int run = 0; run < 5; run++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            start = Stopwatch.GetTimestamp();
            for (int i = 0; i < iterations; i++) frame();
            double ns = Stopwatch.GetElapsedTime(start).TotalNanoseconds / iterations;
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            if (requireZero && bytes != 0) throw new Exception($"Warmed {name} allocated {bytes} B");
            Console.WriteLine(FormattableString.Invariant($"TIME {name} {ns:F2} ns {bytes / (double)iterations:F2} B"));
        }
    }

    private static void Add<T>(T value) where T : unmanaged =>
        Hash.AppendData(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref value, 1)));

    private static unsafe void Native(Mesh mesh, bool sharedPage = true)
    {
        var engine = Flush(mesh);
        var storage = engine.GetType().GetProperty("CpuStorage").GetValue(engine);
        void Append(object buffer)
        {
            object Member(string name) => buffer.GetType().GetProperty(name)?.GetValue(buffer) ?? Get(buffer, name);
            object ptr = Member("Pointer");
            void* address = ptr is IntPtr p ? (void*)p : Pointer.Unbox(ptr);
            int length = (int)Member("LengthBytes");
            Add(length);
            Hash.AppendData(new ReadOnlySpan<byte>(address, length));
        }
        Add(mesh.vertexCount); Add(mesh.bounds); Add(mesh.subMeshCount);
        if (sharedPage)
            foreach (var range in (List<Bounds>)Get(mesh, "particleSubmeshBounds")) Add(range);
        Append(storage.GetType().GetMethod("GetVertexStream").Invoke(storage, new object[] { 0 }));
        Append(storage.GetType().GetMethod("GetIndexBuffer").Invoke(storage, null));
    }

    private static Mesh SourceMesh(int size)
    {
        var p = new Vector3[size]; var n = new Vector3[size]; var t = new Vector4[size];
        var uv = new Vector2[size]; var ix = new int[3 * (size - 2)];
        for (int i = 0; i < size; i++)
        {
            p[i] = new(i * .2f, i % 2, i * -.1f);
            n[i] = size == 4 ? Vector3.forward : new Vector3(.15f, i, -.1f);
            t[i] = new(1, 0, 0, i % 2 == 0 ? 1 : -1);
            uv[i] = new(i * .04f, .7f);
            if (i >= 2) { int j = (i - 2) * 3; ix[j] = i - 2; ix[j + 1] = i - 1; ix[j + 2] = i; }
        }
        return new Mesh { vertices = p, normals = n, tangents = t, uv = uv, uv3 = uv, uv4 = uv, triangles = ix };
    }

    private static long Scratch(ParticleSystemRenderer renderer)
    {
        long total = 0;
        foreach (var (field, size) in new[] { ("billboardVertices",92), ("vertices",12), ("normals",12), ("tangents",16),
            ("colors",4), ("indices",4), ("uv",8), ("packedUV",16), ("custom1",16), ("custom2",16),
            ("trailWorldPoints",12), ("trailDistances",4) })
        {
            var list = Get(renderer, field);
            total += (int)list.GetType().GetProperty("Capacity").GetValue(list) * size;
        }
        return total;
    }

    private static void Particles(Material material, Camera camera, bool packedFirst, int size)
    {
        Clear();
        var root = new GameObject("particle page");
        var prefix = root.AddComponent<ParticleSystem>();
        var first = root.AddComponent<ParticleSystemRenderer>();
        var system = root.AddComponent<ParticleSystem>();
        var renderer = root.AddComponent<ParticleSystemRenderer>();
        bool trail = size is 2 or 17 or 33;
        int count = trail ? 128 : 64;
        var mesh = trail ? null : SourceMesh(size);
        var particles = new ParticleSystem.Particle[count];
        for (int i = 0; i < count; i++)
            particles[i] = new ParticleSystem.Particle { startLifetime = 5, remainingLifetime = 4, randomSeed = (uint)i + 23,
                position = new(i, .2f, .1f), rotation3D = new(3, i, -i), startSize3D = new(-1, .5f, 2),
                startColor = new(60, 128, (byte)i, 220) };
        prefix.SetParticles(particles, 1);
        first.sharedMaterial = material;
        first.renderMode = ParticleSystemRenderMode.Billboard;
        if (!packedFirst) first.vertexStreams = new[] { Stream.UV, Stream.VertexID };
        system.SetParticles(particles);
        system.GetParticles(particles);
        renderer.pivot = new(.1f, .2f, -.4f); renderer.flip = new(.4f, .6f, .5f);
        if (trail)
        {
            renderer.trailMaterial = material;
            system.trails.enabled = true;
            system.trails.minVertexDistance = 0;
            system.trails.colorOverTrail = new Gradient();
            system.trails.widthOverTrail = new ParticleSystem.MinMaxCurve(.8f, AnimationCurve.Linear(0, .7f, 1, .2f));
            var particle = Expression.Parameter(typeof(ParticleSystem.Particle));
            var record = Expression.Lambda<Action<ParticleSystem.Particle>>(Expression.Call(Expression.Constant(system),
                typeof(ParticleSystem).GetMethod("RecordTrail", Instance), particle), particle).Compile();
            for (int j = 0; j < size; j++)
            for (int i = 0; i < count; i++)
            {
                particles[i].position = new Vector3(i + .3f * j, (i + j) % 7, j * .5f);
                record(particles[i]);
            }
        }
        else
        {
            renderer.renderMode = ParticleSystemRenderMode.Mesh; renderer.mesh = mesh; renderer.sharedMaterial = material;
            var custom = new List<Vector4>(count);
            for (int i = 0; i < count; i++) custom.Add(new Vector4(.5f, -i, 2, 4));
            system.SetCustomParticleData(custom, ParticleSystemCustomData.Custom1);
            custom.Reverse();
            system.SetCustomParticleData(custom, ParticleSystemCustomData.Custom2);
        }
        void Frame()
        {
            Advance(0);
            Begin();
            try
            {
                Draw(first, prefix, camera);
                Draw(renderer, system, camera);
                // Real Submit -> TryAppend. Flush CPU storage before discarding
                // this frame's draw commands, without invoking a game render queue.
                Flush(Page());
            }
            finally { End(); }
        }
        void Snapshot()
        {
            Frame();
            var page = (Mesh)Get(((IList)Batch.GetField("slots", Static).GetValue(null))[0], "Mesh");
            int expected = 4 + count * (trail ? (size - 1) * 4 : size);
            if (page.vertexCount != expected) throw new Exception($"Empty or truncated page {page.vertexCount}/{expected}");
            Native(page);
            Add((Vector3)Get(renderer, "streamNormal")); Add((Vector4)Get(renderer, "streamTangent"));
            Add((int)Get(renderer, "streamVertexId")); Add((Vector2)Get(renderer, "streamUV3")); Add((Vector2)Get(renderer, "streamUV4"));
        }
        try
        {
            Snapshot();
            string name = $"{(trail ? "trail" : "mesh")}-{size}-{(packedFirst ? "packed" : "split")}";
            Measure(name, Frame, 128);
            if (trail)
            {
                var width = system.trails.widthOverTrail;
                var gradient = system.trails.colorOverTrail;
                system.trails.widthOverTrail = .8f;
                system.trails.colorOverTrail = new Color(.3f, .5f, .8f, .4f);
                Snapshot();
                Measure("constant-" + name, Frame, 128);
                if (!measure)
                {
                    system.trails.widthOverTrail = -0f;
                    system.trails.colorOverLifetime = new Color(-0f, float.NaN, 1, .7f);
                    Snapshot();
                    system.trails.widthOverTrail = float.NaN;
                    Snapshot();
                    system.trails.colorOverLifetime = Color.white;
                }
                system.trails.widthOverTrail = width;
                system.trails.colorOverTrail = gradient;
            }
            var usage = Batch.GetMethod("ReadPoolUsage", Static).Invoke(null, null);
            long Bytes(string key) => (long)usage.GetType().GetProperty(key).GetValue(usage);
            Console.WriteLine($"MEM {name} packed={Get(renderer, "packedBillboards")} scratch={Scratch(first) + Scratch(renderer)} page={Bytes("ManagedBufferBytes")} native={Bytes("NativeCpuBytes")}");
            first.vertexStreams = packedFirst ? new[] { Stream.UV, Stream.VertexID } : Array.Empty<Stream>();
            Snapshot();
            usage = Batch.GetMethod("ReadPoolUsage", Static).Invoke(null, null);
            Console.WriteLine($"SWITCH {name} packed={Get(renderer, "packedBillboards")} scratch={Scratch(first) + Scratch(renderer)} page={Bytes("ManagedBufferBytes")} native={Bytes("NativeCpuBytes")}");
            if (trail) CheckRollback(system, renderer);
            first.vertexStreams = packedFirst ? Array.Empty<Stream>() : new[] { Stream.UV, Stream.VertexID };
            if (!measure) Independent(renderer, system, camera, trail);
            foreach (var streams in new[] { new[] { Stream.UV }, new[] { Stream.Position }, new[] { Stream.UV, Stream.VertexID } })
            {
                renderer.vertexStreams = streams;
                if (trail)
                    foreach (var mode in Enum.GetValues<ParticleSystemTrailTextureMode>()) { system.trails.textureMode = mode; Snapshot(); }
                else Snapshot();
            }
            renderer.vertexStreams = Array.Empty<Stream>();
            if (trail)
            {
                var legacy = typeof(ParticleSystemRenderer).GetField("LabLegacyTrailWrites", Instance);
                legacy.SetValue(renderer, true); Snapshot();
                if ((bool)Get(renderer, "packedBillboards")) throw new Exception("Legacy diagnostic path changed");
                legacy.SetValue(renderer, false);
                system.trails.mode = ParticleSystemTrailMode.Ribbon;
                Frame();
                Native((Mesh)Get(((IList)Batch.GetField("slots", Static).GetValue(null))[0], "Mesh"));
            }
            else
            {
                mesh.normals = Array.Empty<Vector3>(); mesh.tangents = Array.Empty<Vector4>();
                renderer.SetMeshes(new[] { mesh }); Snapshot();
            }
        }
        finally { Clear(); Object.DestroyImmediate(root); if (mesh != null) Object.DestroyImmediate(mesh); }
    }

    private static void Independent(ParticleSystemRenderer renderer, ParticleSystem system, Camera camera, bool trail)
    {
        var canPack = typeof(ParticleSystemRenderer).GetProperty("CanPackWorld", Instance);
        if (canPack != null)
        {
            if (!(bool)canPack.GetValue(renderer)) throw new Exception("Expected simple world stream");
            foreach (string name in new[] { "uiEntry", "cameraUiEntry" })
            {
                var entry = typeof(ParticleSystemRenderer).GetField(name, Instance);
                entry.SetValue(renderer, RuntimeHelpers.GetUninitializedObject(entry.FieldType));
                try { if ((bool)canPack.GetValue(renderer)) throw new Exception(name); }
                finally { entry.SetValue(renderer, null); }
            }
            var capturing = typeof(ParticleSystem).Assembly.GetType("RimUnity.Diagnostics.ParticleDebugWindow", true)
                .GetField("Capturing", Static);
            capturing.SetValue(null, true);
            try { if ((bool)canPack.GetValue(renderer)) throw new Exception("Capture packed"); }
            finally { capturing.SetValue(null, false); }
        }
        // Outside Begin/End, capture real independent draw commands locally.
        // Switch layouts on the same fallback mesh, including readback after packing.
        var capture = typeof(Graphics).GetMethod("Capture", Static);
        var commands = (IList)Activator.CreateInstance(capture.GetParameters()[0].ParameterType);
        Action draw = () => Draw(renderer, system, camera);
        foreach (var streams in new[] { Array.Empty<Stream>(), new[] { Stream.UV, Stream.VertexID }, Array.Empty<Stream>() })
        {
            renderer.vertexStreams = streams;
            commands.Clear();
            capture.Invoke(null, new object[] { commands, draw });
            if (commands.Count != 1) throw new Exception("Expected one independent particle draw");
            var target = (Mesh)Get(renderer, trail ? "trailBatch" : "batch");
            Native(target, false);
        }
    }

    private static void CheckRollback(ParticleSystem system, ParticleSystemRenderer renderer)
    {
        var states = ((IDictionary)Get(system, "trailStates")).Values.GetEnumerator();
        if (!states.MoveNext()) throw new Exception("Missing trail state");
        var space = Activator.CreateInstance(typeof(ParticleSystem).GetNestedType("DrawSpace", BindingFlags.NonPublic),
            Instance, null, new object[] { system }, null);
        var vertices = (IList)Get(renderer, (bool)Get(renderer, "packedBillboards") ? "billboardVertices" : "vertices");
        var indices = (IList)Get(renderer, "indices");
        int v = vertices.Count, i = indices.Count;
        if (v == 0 || i == 0) throw new Exception("Rollback should retain previous trails");
        var width = system.trails.widthOverTrail;
        system.trails.widthOverTrail = new ParticleSystem.MinMaxCurve(1, (AnimationCurve)null);
        try
        {
            typeof(ParticleSystemRenderer).GetMethod("AppendReservedTrail", Instance).Invoke(renderer,
                new object[] { system, states.Current, false, Vector3.forward, space });
            throw new Exception("Expected failure after reservation");
        }
        catch (TargetInvocationException e) when (e.InnerException is NullReferenceException)
        {
            if (vertices.Count != v || indices.Count != i) throw new Exception("Trail rollback lost alignment");
        }
        finally { system.trails.widthOverTrail = width; }
    }
}
