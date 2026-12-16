using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimUnity;
using Object = RimUnity.Object;
using Stream = RimUnity.ParticleSystemVertexStream;

internal static partial class GeometryPipelineChecks
{
    private static ParticleSystem.Particle Sample(int i) => new()
    {
        startLifetime = 4096, remainingLifetime = 4096 - i * 13, randomSeed = (uint)i + 41,
        startColor = new Color32((byte)i, (byte)(255 - i), (byte)(3 * i), (byte)(7 * i)),
        position = new Vector3(.1f * i, .4f * (i % 4), i * -.3f),
        velocity = new Vector3(.2f, .7f, -.13f), rotation = i * .6f, startSize3D = new Vector3(.4f, -.6f, 1)
    };

    private static void HotPaths(Material material, Camera camera, bool reference)
    {
        for (int i = 0; i < 256; i++)
        {
            Color32 color = Sample(i).startColor, roundtrip = (Color)color;
            if (!color.Equals(roundtrip)) throw new Exception("Color32 roundtrip " + i);
        }
        if (!measure) EdgeCases();
        Cameras(camera, reference);
        Triggers(reference);
        foreach (string kind in new[] { "billboard", "zero", "stretch", "horizontal", "vertical", "local", "atlas", "general", "general-split", "sprites", "custom" })
            RenderCase(kind, material, camera);
        Console.WriteLine("RENDER " + Convert.ToHexString(Hash.GetHashAndReset()));
        foreach (string kind in new[] { "gravity", "lifetime", "limit", "custom", "noise-low", "noise-medium", "noise-high" })
            SimCase(kind);
        Console.WriteLine("SIM " + Convert.ToHexString(Hash.GetHashAndReset()));
        Mixed(material, camera);
        SubEmitterAllocations();
    }

    private static void EdgeCases()
    {
        var root = new GameObject("partial lifetimes");
        var custom = new GameObject("custom space");
        try
        {
            var system = Setup(root, 7, null);
            var colorAt = typeof(ParticleSystem).GetMethod("Color32At", Instance);
            for (int i = 0; i < 256; i++)
            {
                var p = Sample(i);
                Color32 expected = p.GetCurrentColor(system);
                if (colorAt != null && !expected.Equals(colorAt.Invoke(system, new object[] { p })))
                    throw new Exception("Color32At " + i);
            }
            var advance = typeof(ParticleSystem).GetMethod("AdvanceParticles", Instance).CreateDelegate<Action<float, float>>(system);
            var module = system.limitVelocityOverLifetime;
            module.enabled = module.separateAxes = true;
            module.dampen = .15f; module.limitX = .11f; module.limitY = .18f; module.limitZ = .07f;
            system.main.gravityModifier = new ParticleSystem.MinMaxCurve(1, AnimationCurve.Linear(0, .03f, 1, -.07f));
            system.main.customSimulationSpace = custom.transform;
            custom.transform.localScale = new Vector3(-1, .25f, 3);
            var offset = typeof(ParticleSystem.Particle).GetField("birthOffset", Instance);
            var eventField = typeof(ParticleSystem.Particle).GetField("eventSpace", Instance);
            var space = Activator.CreateInstance(eventField.FieldType, true);
            eventField.FieldType.GetField("local", Instance).SetValue(space, true);
            eventField.FieldType.GetField("scale", Instance).SetValue(space, new Vector3(1, -2, 3));
            eventField.FieldType.GetField("rotation", Instance).SetValue(space, Quaternion.Euler(13, -27, 65));
            foreach (var simulation in Enum.GetValues<ParticleSystemSimulationSpace>())
            foreach (var scaling in Enum.GetValues<ParticleSystemScalingMode>())
            foreach (var axes in new[] { ParticleSystemSimulationSpace.World, ParticleSystemSimulationSpace.Local })
            {
                system.main.simulationSpace = simulation; system.main.scalingMode = scaling;
                system.velocityOverLifetime.space = system.forceOverLifetime.space = module.space = axes;
                var data = Enumerable.Range(0, 8).Select(Sample).ToArray();
                system.SetParticles(data);
                var live = (ParticleSystem.Particle[])Get(system, "particles");
                for (int i = 0; i < data.Length; i++)
                {
                    object boxed = live[i];
                    offset.SetValue(boxed, i % 4 * .003f);
                    if (i >= 4) eventField.SetValue(boxed, space);
                    live[i] = (ParticleSystem.Particle)boxed;
                }
                for (int i = 0; i < 8; i++)
                {
                    custom.transform.rotation = Quaternion.Euler(i * 8, 3, -17);
                    root.transform.position = new Vector3(-i, .1f, 2);
                    advance((i + 1) * .013f, i * .013f);
                    foreach (ref readonly var p in live.AsSpan(0, data.Length))
                    { Add(p.position); Add(p.velocity); Add(p.totalVelocity); }
                }
            }
            Console.WriteLine("PARTIAL " + Convert.ToHexString(Hash.GetHashAndReset()));
        }
        finally { Object.DestroyImmediate(root); Object.DestroyImmediate(custom); }
    }

    private static readonly MethodInfo Configure = typeof(ParticleSystem).Assembly
        .GetType("RimUnity.Diagnostics.LabStressScenario", true).GetMethod("Configure", Static);

    private static ParticleSystem Setup(GameObject root, int family, Material material, Mesh mesh = null)
    {
        root.SetActive(false);
        Configure.Invoke(null, new object[] { root, family, material, mesh });
        foreach (var system in root.GetComponentsInChildren<ParticleSystem>(true))
        {
            system.useAutoRandomSeed = false; system.randomSeed = (uint)(9413 + family);
        }
        root.transform.rotation = Quaternion.Euler(12, 21, -36);
        root.SetActive(true);
        return root.GetComponent<ParticleSystem>();
    }

    private static void RenderCase(string kind, Material material, Camera camera)
    {
        Clear();
        var root = new GameObject(kind);
        Texture2D a = null, b = null;
        Sprite[] sprites = Array.Empty<Sprite>();
        try
        {
            var system = Setup(root, kind switch { "stretch" => 1, "horizontal" => 2, "vertical" => 3, "atlas" or "sprites" => 8, "general" or "general-split" => 9, "custom" => 10, _ => 0 }, material);
            var renderer = root.GetComponent<ParticleSystemRenderer>();
            var prefix = root.AddComponent<ParticleSystem>();
            var first = root.AddComponent<ParticleSystemRenderer>(); first.sharedMaterial = material;
            first.renderMode = ParticleSystemRenderMode.Billboard;
            if (kind == "general-split") first.vertexStreams = new[] { Stream.UV, Stream.VertexID };
            if (kind == "local") renderer.alignment = ParticleSystemRenderSpace.Local;
            var data = Enumerable.Range(0, 256).Select(Sample).ToArray();
            if (kind == "zero") for (int i = 0; i < data.Length; i++) data[i].rotation = 0;
            prefix.SetParticles(data, 1);
            system.main.maxParticles = data.Length;
            system.SetParticles(data);
            if (kind == "sprites")
            {
                a = new Texture2D(8, 8); b = new Texture2D(16, 16);
                var copy = new Material(material);
                try
                {
                    for (int i = 0; i < 16; i++)
                    {
                        long before = GC.GetAllocatedBytesForCurrentThread();
                        copy.CopyPropertiesFromMaterial(material);
                        long after = GC.GetAllocatedBytesForCurrentThread();
                        copy.mainTexture = a;
                        long end = GC.GetAllocatedBytesForCurrentThread();
                        if (i == 15) Console.WriteLine($"SPRITE copy={after - before} texture={end - after}");
                    }
                }
                finally { Object.DestroyImmediate(copy); }
                sprites = new[] { Sprite.Create(a, new Rect(1, 2, 4, 4), Vector2.zero), Sprite.Create(b, new Rect(3, 4, 6, 8), Vector2.zero) };
                var sheet = system.textureSheetAnimation;
                sheet.sprites = sprites;
                sheet.mode = ParticleSystemAnimationMode.Sprites;
                sheet.timeMode = ParticleSystemAnimationTimeMode.Lifetime;
                sheet.frameOverTime = new ParticleSystem.MinMaxCurve(1, AnimationCurve.Linear(0, 0, 1, 1));
                sheet.cycleCount = 4;
            }
            void Frame()
            {
                Advance(0); Begin();
                try { Draw(first, prefix, camera); Draw(renderer, system, camera); Flush(Page()); }
                finally { End(); }
            }
            void Snapshot()
            {
                Frame();
                var page = (Mesh)Get(((IList)Batch.GetField("slots", Static).GetValue(null))[0], "Mesh");
                if (page.vertexCount != 4 * (1 + data.Length)) throw new Exception(kind + " truncated page " + page.vertexCount);
                if (kind == "sprites" && page.subMeshCount < 3) throw new Exception("Missing sprite transitions");
                Native(page);
                Add((float)Get(renderer, "streamFrame")); Add((float)Get(renderer, "streamBlend"));
                Add((Rect)Get(renderer, "streamCurrentUV")); Add((Rect)Get(renderer, "streamNextUV"));
                Add((int)Get(renderer, "streamVertexId"));
            }
            Snapshot();
            Console.WriteLine($"ROUTE {kind} packed={Get(renderer, "packedBillboards")}");
            Measure("draw-" + kind, Frame, 256, kind != "sprites");
            if (!measure && kind == "atlas")
            {
                system.textureSheetAnimation.numTilesX = 0;
                try { Frame(); throw new Exception("Expected atlas validation"); }
                catch (InvalidOperationException)
                {
                    if (((IList)Get(renderer, "billboardVertices")).Count != 0 || ((IList)Get(renderer, "indices")).Count != 0)
                        throw new Exception("Partial billboard batch survived failure");
                }
                system.textureSheetAnimation.numTilesX = 2;
                Snapshot();
            }
            if (!measure && kind == "sprites")
            {
                // Public texture callbacks run between atlas selection and geometry.
                // A value already selected for this particle must survive a script edit.
                bool edited = false;
                void Edit(Material _, int id, Texture texture)
                {
                    if (edited || (texture != a && texture != b)) return;
                    edited = true;
                    data[0].position += Vector3.up;
                    system.SetParticles(data);
                    system.textureSheetAnimation.startFrame = .25f;
                }
                Material.TextureChanged += Edit;
                try { Snapshot(); }
                finally { Material.TextureChanged -= Edit; }
                if (!edited) throw new Exception("Texture callback not exercised");
            }
            if (kind is "general" or "general-split" or "sprites")
            {
                renderer.flip = new Vector3(.3f, .6f, .8f);
                foreach (var plan in new[]
                {
                    new[] { Stream.UV, Stream.UV2, Stream.UV3, Stream.UV4, Stream.VertexID, Stream.VertexID, Stream.AnimBlend, Stream.AnimFrame },
                    new[] { Stream.UV2, Stream.UV, Stream.UV2, Stream.UV, Stream.UV3, Stream.UV4 },
                    new[] { Stream.VertexID, Stream.Speed, Stream.Velocity, Stream.Center, Stream.Custom1XYZW }
                }) { renderer.vertexStreams = plan; Snapshot(); }
            }
        }
        finally
        {
            Clear(); Object.DestroyImmediate(root);
            foreach (var sprite in sprites) Object.DestroyImmediate(sprite);
            if (a != null) Object.DestroyImmediate(a);
            if (b != null) Object.DestroyImmediate(b);
        }
    }

    private static void SimCase(string kind)
    {
        var root = new GameObject(kind);
        try
        {
            var system = Setup(root, kind.StartsWith("noise") ? 6 : kind == "gravity" ? 0 : 7, null);
            var data = Enumerable.Range(0, 128).Select(Sample).ToArray();
            system.main.maxParticles = data.Length;
            if (kind == "custom")
            {
                system.main.simulationSpace = ParticleSystemSimulationSpace.Custom;
                system.main.customSimulationSpace = root.transform;
            }
            if (kind is "limit" or "custom")
            {
                var limit = system.limitVelocityOverLifetime;
                limit.enabled = limit.separateAxes = true;
                limit.limitX = limit.limitY = limit.limitZ = new ParticleSystem.MinMaxCurve(1, AnimationCurve.Linear(0, .4f, 1, .1f));
                limit.dampen = .24f; limit.drag = .03f;
                limit.space = system.velocityOverLifetime.space = system.forceOverLifetime.space = ParticleSystemSimulationSpace.Local;
            }
            system.noise.quality = kind switch { "noise-low" => ParticleSystemNoiseQuality.Low,
                "noise-medium" => ParticleSystemNoiseQuality.Medium, _ => ParticleSystemNoiseQuality.High };
            system.SetParticles(data);
            var advance = typeof(ParticleSystem).GetMethod("AdvanceParticles", Instance).CreateDelegate<Action<float, float>>(system);
            float t = 0;
            void Step() { float from = t; t += 1f / 128; advance(t, from); }
            for (int i = 0; i < 64; i++)
            {
                Step();
                if (system.GetParticles(data) != data.Length) throw new Exception("Lost particles");
                foreach (ref readonly var item in data.AsSpan())
                {
                    Add(item.position); Add(item.velocity); Add(item.totalVelocity); Add(item.rotation3D);
                }
            }
            Measure("sim-" + kind, Step, 256);
            if (system.particleCount != data.Length) throw new Exception("Workload changed");
        }
        finally { Object.DestroyImmediate(root); }
    }

    private static void SubEmitterAllocations()
    {
        foreach (bool enabled in new[] { false, true })
        {
            var root = new GameObject("birth events");
            try
            {
                var system = Setup(root, 11, null);
                system.subEmitters.enabled = enabled;
                var events = (IList)Get(system, "subEmissionEvents");
                const float dt = 1f / 60;
                for (int i = 0; i < 480; i++) system.Simulate(dt, true, i == 0, false);
                long total = 0, births = 0;
                int changes = 0;
                for (int i = 0; i < 480; i++)
                {
                    object previous = events.Count == 0 ? null : events[events.Count - 1];
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    system.Simulate(dt, true, false, false);
                    long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                    total += bytes;
                    if (events.Count > 0 && !ReferenceEquals(previous, events[events.Count - 1]))
                    { changes++; births += bytes; }
                }
                Console.WriteLine($"SUB enabled={enabled} frames=480 bytes={total} newEvents={changes} onBirthFrames={births}");
            }
            finally { Object.DestroyImmediate(root); }
        }
    }

    private static void Detail(Material material, Camera camera, bool trails)
    {
        var type = typeof(ParticleSystem).Assembly.GetType("RimUnity.Diagnostics.LabParticleDetail", true);
        var capture = Activator.CreateInstance(type, Instance, null, new object[] { 1024, null }, null);
        Action Method(string name) => type.GetMethod(name, Instance).CreateDelegate<Action>(capture);
        var stop = Method("Stop");
        try { Mixed(material, camera, trails, Method("Start"), Method("BeginFrame"), Method("CompleteFrame")); }
        finally { stop(); }
        var result = type.GetMethod("Snapshot", Instance).Invoke(capture, null);
        Console.WriteLine("DETAIL " + (trails ? "trails " : "mixed ") + System.Text.Json.JsonSerializer.Serialize(result));
    }

    private static void Mixed(Material material, Camera camera, bool trails = false,
        Action start = null, Action beginFrame = null, Action endFrame = null)
    {
        Clear();
        var mesh = SourceMesh(4);
        var roots = new List<GameObject>();
        var emitters = new List<ParticleSystem>();
        var draws = new List<(ParticleSystemRenderer renderer, ParticleSystem system)>();
        try
        {
            for (int i = 0; i < (trails ? 4 : 48); i++)
            {
                var root = new GameObject("mixed"); roots.Add(root);
                emitters.Add(Setup(root, trails ? 5 : i % 12, material, mesh));
                foreach (var system in root.GetComponentsInChildren<ParticleSystem>(true))
                    draws.Add((system.GetComponent<ParticleSystemRenderer>(), system));
            }
            var previous = new Dictionary<ParticleSystemRenderer, bool>();
            int switches = 0, visits = 0, packed = 0;
            for (int tick = 0; tick < (start == null ? 320 : 360 + 31 * 20); tick++)
            {
                if (tick == 360) start?.Invoke();
                if (tick >= 360) beginFrame?.Invoke();
                Advance(1f / 60);
                foreach (var emitter in emitters) emitter.Simulate(1f / 60, true, tick == 0, false);
                Begin();
                try
                {
                    foreach (var (renderer, system) in draws)
                    {
                        Draw(renderer, system, camera);
                        if (start != null || system.particleCount == 0) continue;
                        bool layout = (bool)Get(renderer, "packedBillboards");
                        if (previous.TryGetValue(renderer, out bool last) && last != layout) switches++;
                        previous[renderer] = layout;
                        visits++;
                        if (layout) packed++;
                    }
                    if (tick >= 360) Flush(Page());
                }
                finally { End(); }
                if (tick >= 360) endFrame?.Invoke();
            }
            if (start == null) Console.WriteLine($"MIXED renderers={previous.Count} visits={visits} packed={packed} switches={switches}");
        }
        finally { Clear(); foreach (var root in roots) Object.DestroyImmediate(root); Object.DestroyImmediate(mesh); }
    }
}
