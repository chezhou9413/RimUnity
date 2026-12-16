using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using RimUnity;

// Exercise real CPU storage without a GPU. Use one runtime per process.
internal sealed class ChannelUploadChecks
{
    private delegate void AppendStrip(Mesh mesh, List<Vector3> positions, List<Vector3> normals,
        List<Vector4> tangents, List<Color> colors, List<Vector2> uv, List<int> indices, int range);
    private static readonly AppendStrip Append = typeof(Mesh).GetMethod("AppendStripGeometry",
        BindingFlags.NonPublic | BindingFlags.Instance).CreateDelegate<AppendStrip>();
    private readonly List<Vector3> positions = new(), normals = new();
    private readonly List<Vector4> tangents = new(), uv0 = new(), uv1 = new(), uv2 = new();
    private readonly List<Vector2> uv = new();
    private readonly List<Color> colors = new();
    private readonly List<Color32> bytes = new();
    private readonly List<int> indices = new();

    private ChannelUploadChecks(int count)
    {
        for (int i = 0; i < count; i++)
        {
            positions.Add(new(i * .3f, -i, i % 9)); normals.Add(new(-0f, .7f, i));
            tangents.Add(new(i, -.1f, .2f, i % 2 == 0 ? -1 : 1));
            colors.Add(new(-.1f, .5f, (i % 19) / 18f, 1.1f)); bytes.Add(colors[i]);
            uv.Add(new(i, -0f)); uv0.Add(new(i, -0f, .3f, -.5f));
            uv1.Add(new(1, 2, 3, i)); uv2.Add(new(i, -1, -2, -3));
            if (i >= 2) { indices.Add(i - 2); indices.Add(i - 1); indices.Add(i); }
        }
    }

    private void Build(Mesh mesh, int mask, int inputs)
    {
        mesh.Clear();
        for (int i = 0; i < inputs; i++)
            if (mask == 63)
                mesh.AppendParticleGeometry(positions, normals, tangents, bytes, uv0, uv1, uv2, indices, i / 2);
            else
                Append(mesh, positions, mask == 15 ? normals : null, mask == 15 ? tangents : null,
                    colors, uv, indices, i / 2);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Run()
    {
        RimUnity.Runtime.NativeRuntime.InitializeOnCurrentThread();
        Console.WriteLine($"Core MVID {typeof(Mesh).Module.ModuleVersionId} tiered={Environment.GetEnvironmentVariable("DOTNET_TieredCompilation")}");
        var mesh = new Mesh();
        try
        {
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (var format in new[] { IndexFormat.UInt16, IndexFormat.UInt32 })
            foreach (int count in new[] { 3, 17, 512 })
            {
                mesh.indexFormat = format;
                var data = new ChannelUploadChecks(count);
                foreach (int mask in new[] { 12, 15, 63, 15, 12 }) data.Check(mesh, mask, digest);
            }
            Console.WriteLine("CHANNEL DIGEST " + Convert.ToHexString(digest.GetHashAndReset()));
            var bench = new ChannelUploadChecks(256);
            foreach (int mask in new[] { 12, 15, 63 })
            {
                void Frame() { bench.Build(mesh, mask, 32); _ = mesh.EngineMesh; }
                void Flush() { mesh.indexFormat = IndexFormat.UInt32; _ = mesh.EngineMesh; }
                Frame();
                Measure(mask, "flush", Flush);
                Measure(mask, "build", Frame);
            }
        }
        finally { RimUnity.Object.DestroyImmediate(mesh); }
    }

    private unsafe void Check(Mesh mesh, int mask, IncrementalHash digest)
    {
        const int inputs = 3;
        Build(mesh, mask, inputs);
        var storage = mesh.EngineMesh.CpuStorage;
        int stride = mask == 12 ? 32 : mask == 15 ? 60 : 92;
        if (storage.Layout.GetStreamStride(0) != stride || storage.SubMeshes.Length != 2)
            throw new Exception("Unexpected channel layout or range count");
        for (int range = 0; range < 2; range++)
        {
            var part = storage.SubMeshes[range];
            if (part.IndexStart != range * 2 * indices.Count || part.IndexCount != (2 - range) * indices.Count)
                throw new Exception("Incorrect range");
            digest.AppendData(MemoryMarshal.AsBytes(new[] { part.Bounds }.AsSpan()));
        }
        digest.AppendData(MemoryMarshal.AsBytes(new[] { storage.Bounds }.AsSpan()));
        var buffer = storage.GetIndexBuffer();
        digest.AppendData(new ReadOnlySpan<byte>((void*)buffer.Pointer, buffer.LengthBytes));
        // Exercise the same masks on arbitrary public Mesh data, including nonzero UV.zw.
        foreach (bool edit in new[] { false, true })
        {
            if (edit) mesh.SetUVs(0, Enumerable.Repeat(uv0, inputs).SelectMany(x => x).ToList());
            var stream = mesh.EngineMesh.CpuStorage.GetVertexStream(0);
            var actual = new ReadOnlySpan<byte>((void*)stream.Pointer, stream.LengthBytes);
            using var expected = new MemoryStream();
            void Write<T>(T value) where T : unmanaged =>
                expected.Write(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref value, 1)));
            for (int input = 0; input < inputs; input++)
            for (int i = 0; i < positions.Count; i++)
            {
                Write(positions[i]);
                if (mask != 12) { Write(normals[i]); Write(tangents[i]); }
                Write(bytes[i]); Write(edit || mask == 63 ? uv0[i] : new Vector4(uv[i].x, uv[i].y));
                if (mask == 63) { Write(uv1[i]); Write(uv2[i]); }
            }
            if (!actual.SequenceEqual(expected.ToArray())) throw new Exception($"Vertex bytes differ for mask {mask}");
            digest.AppendData(actual);
        }
        mesh.SetTriangles(new[] { -1, 1, 2 }, 0, false);
        if (mask == 63) mesh.AppendParticleGeometry(positions, normals, tangents, bytes, uv0, uv1, uv2, indices, 1);
        else Append(mesh, positions, mask == 15 ? normals : null, mask == 15 ? tangents : null, colors, uv, indices, 1);
        try { _ = mesh.EngineMesh; throw new Exception("Invalid earlier range escaped validation"); }
        catch (ArgumentOutOfRangeException) { }
    }

    private static void Measure(int mask, string stage, Action frame)
    {
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < 1000 || Stopwatch.GetElapsedTime(start).TotalMilliseconds < 300; i++) frame();
        const int frames = 300;
        for (int run = 0; run < 7; run++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            start = Stopwatch.GetTimestamp();
            for (int i = 0; i < frames; i++) frame();
            double us = Stopwatch.GetElapsedTime(start).TotalMicroseconds / frames;
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            if (allocated != 0) throw new Exception($"Warmed {stage} allocated {allocated} bytes");
            Console.WriteLine(FormattableString.Invariant($"mask={mask} {stage} {us:F3} us/frame 0 B/frame"));
        }
    }
}
