using System;
using System.Runtime.CompilerServices;
using RimUnity;

internal static partial class GeometryPipelineChecks
{
    private static void VectorChecks()
    {
        static void Equal(float a, float b)
        {
            if (BitConverter.SingleToInt32Bits(a) != BitConverter.SingleToInt32Bits(b))
                throw new Exception($"Normalization mismatch {a:R} / {b:R}");
        }
        float[] edges = { 0, -0f, float.Epsilon, -float.Epsilon, 1e-38f, -1e-38f,
            MathF.BitDecrement(1e-5f), 1e-5f, MathF.BitIncrement(1e-5f), -1e-5f,
            1, -1, 1e19f, float.MaxValue, float.MinValue, float.PositiveInfinity, float.NegativeInfinity,
            float.NaN, BitConverter.Int32BitsToSingle(0x7fc12345) };
        int checks = 0;
        void Check(float x, float y, float z, float w)
        {
            Vector2 a = new(x, y);
            Vector3 b = new(x, y, z);
            Vector4 c = new(x, y, z, w);
            var p = a.normalized;
            var q = b.normalized;
            var r = c.normalized;
            Vector2 p0 = a.magnitude > 1e-5f ? a / a.magnitude : Vector2.zero;
            Vector3 q0 = b.magnitude > 1e-5f ? b / b.magnitude : Vector3.zero;
            Vector4 r0 = c.magnitude > 1e-5f ? c / c.magnitude : Vector4.zero;
            Equal(p.x, p0.x); Equal(p.y, p0.y);
            Equal(q.x, q0.x); Equal(q.y, q0.y); Equal(q.z, q0.z);
            Equal(r.x, r0.x); Equal(r.y, r0.y); Equal(r.z, r0.z); Equal(r.w, r0.w);
            Add(p); Add(q); Add(r);
            Add(Vector2.ClampMagnitude(a, .75f)); Add(Vector3.ClampMagnitude(b, .75f));
            Add(Vector3.Project(b, new Vector3(w, y, z)));
            Add(Vector3.Angle(b, new Vector3(w, x, y)));
            Vector3 target = new(w, x, y);
            Add(Vector3.MoveTowards(b, target, .3f));
            Add(Vector3.MoveTowards(b, target, w));
            Add(Vector3.MoveTowards(b, target, Vector3.Distance(b, target)));
            Add(Quaternion.LookRotation(b, new Vector3(w, x, y)));
            checks++;
        }
        foreach (float x in edges) foreach (float y in edges)
        foreach (float z in edges) foreach (float w in edges) Check(x, y, z, w);
        var rng = new Random(9137);
        float Next() => BitConverter.Int32BitsToSingle((int)rng.NextInt64(1L << 32));
        for (int i = 0; i < 65536; i++) Check(Next(), Next(), Next(), Next());
        Console.WriteLine($"VECTORS {checks} tuples " + Convert.ToHexString(Hash.GetHashAndReset()));
        var method = typeof(ParticleSystem).Assembly.GetType("RimUnity.ParticleNoise", true).GetMethod("GradientIndex", Static);
        if (method != null)
        {
            var index = method.CreateDelegate<Func<uint, int>>();
            for (uint v = 0; v < 1u << 24; v++)
            {
                int expected = (int)(v / 16777216f * 12);
                if (index(v) != expected || index(v | 0xff000000u) != expected)
                    throw new Exception($"Gradient index mismatch at {v}");
            }
            Console.WriteLine("PASS 16777216 gradient indices with both high-byte masks");
        }
        else Console.WriteLine("No folded gradient index in this runtime");
        const int n = 1024;
        var a = new Vector2[n]; var b = new Vector3[n]; var c = new Vector4[n];
        var v2 = new Vector2[n]; var v3 = new Vector3[n]; var v4 = new Vector4[n];
        var angles = new float[n];
        for (int i = 0; i < n; i++)
        {
            float x = rng.NextSingle() - .5f, y = rng.NextSingle() - .5f;
            a[i] = new(x, y); b[i] = new(x, y, rng.NextSingle());
            c[i] = new(x, y, b[i].z, rng.NextSingle());
        }
        Measure("normalized2", () => { for (int i = 0; i < n; i++) v2[i] = a[i].normalized; }, 4096);
        Measure("normalized3", () => Normalize3(b, v3), 4096);
        Measure("normalized4", () => { for (int i = 0; i < n; i++) v4[i] = c[i].normalized; }, 4096);
        Measure("clamp2", () => { for (int i = 0; i < n; i++) v2[i] = Vector2.ClampMagnitude(a[i], .25f); }, 4096);
        Measure("clamp3", () => { for (int i = 0; i < n; i++) v3[i] = Vector3.ClampMagnitude(b[i], .25f); }, 4096);
        Measure("angle3", () => { for (int i = 0; i < n; i++) angles[i] = Vector3.Angle(b[i], b[n - i - 1]); }, 1024);
        Measure("project3", () => { for (int i = 0; i < n; i++) v3[i] = Vector3.Project(b[i], b[n - i - 1]); }, 4096);
        Measure("move3", () => { for (int i = 0; i < n; i++) v3[i] = Vector3.MoveTowards(b[i], b[n - i - 1], .1f); }, 2048);
        Add(v2[0]); Add(v3[0]); Add(v4[0]); Add(angles[0]);
        Console.WriteLine("MATHRESULT " + Convert.ToHexString(Hash.GetHashAndReset()));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Normalize3(Vector3[] input, Vector3[] output)
    {
        for (int i = 0; i < input.Length; i++) output[i] = input[i].normalized;
    }
}
