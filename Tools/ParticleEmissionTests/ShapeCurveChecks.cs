using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using RimUnity;
using Curve = RimUnity.ParticleSystem.MinMaxCurve;

internal static class ShapeCurveChecks
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Run(bool baseline)
    {
        var area = typeof(ParticleSystem).GetMethod("CurveArea", BindingFlags.NonPublic | BindingFlags.Static)!
            .CreateDelegate<Func<Curve, float, float, float>>();
        var low = new AnimationCurve(new Keyframe(0, 1), new Keyframe(.4f, -1), new Keyframe(1, 2));
        var high = new AnimationCurve(new Keyframe(0, 0), new Keyframe(.6f, 4), new Keyframe(1, .5f));
        var both = new Curve(.75f, low, high);
        void Verify(Curve curve)
        {
            foreach (float end in new[] { 0, .001f, .4f, .5f, .6f, .999f, 1, 1.2f })
            foreach (float factor in new[] { 0, .37f, 1 })
            {
                float expected = Reference(curve, end, factor), actual = area(curve, end, factor);
                if (BitConverter.SingleToInt32Bits(actual) != BitConverter.SingleToInt32Bits(expected))
                    throw new Exception($"Shape curve integral mismatch at {end}/{factor}");
            }
        }
        Verify(new Curve(1, new AnimationCurve()));
        Verify(new Curve(1, low));
        Verify(both);
        const int iterations = 20000;
        float sum = 0;
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < iterations || Stopwatch.GetElapsedTime(start).TotalMilliseconds < 250; i++)
            sum += area(both, .9f, .37f);
        for (int run = 0; run < 5; run++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            start = Stopwatch.GetTimestamp();
            for (int i = 0; i < iterations; i++) sum += area(both, .9f, .37f);
            double ns = Stopwatch.GetElapsedTime(start).TotalNanoseconds / iterations;
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            if (!baseline && bytes != 0) throw new Exception($"Warmed curve integration allocated {bytes} B");
            Console.WriteLine(FormattableString.Invariant($"CurveArea {ns:F2} ns/call {bytes / (double)iterations:F1} B/call"));
        }
        if (!float.IsFinite(sum)) throw new Exception("Nonfinite shape integral");
        high.keys = new[] { new Keyframe(.6f, 5), new Keyframe(.4f, 3, 2, -1, .2f, .7f),
            new Keyframe(.4f, 2), new Keyframe(-1, 1, 0, float.PositiveInfinity), new Keyframe(1, 0) };
        low.postWrapMode = WrapMode.Loop;
        Verify(both);
        low.RemoveKey(1);
        Verify(both);
        Console.WriteLine("PASS 120 bitwise shape curve integral checks including key edits, weights, steps and duplicates.");
    }

    // Original split and quadrature order, including keys present in just one curve.
    private static float Reference(Curve curve, float end, float factor)
    {
        var min = curve.curveMin?.keys ?? Array.Empty<Keyframe>();
        var max = curve.curveMax?.keys ?? Array.Empty<Keyframe>();
        float area = 0, from = 0;
        while (from < end)
        {
            float to = end;
            foreach (var key in min) if (key.time > from && key.time < to) to = key.time;
            foreach (var key in max) if (key.time > from && key.time < to) to = key.time;
            float half = (to - from) / 16;
            for (int i = 0; i < 8; i++)
            {
                float center = from + half * (2 * i + 1), offset = half * .57735026919f;
                area += half * (curve.Evaluate(center - offset, factor) + curve.Evaluate(center + offset, factor));
            }
            from = to;
        }
        return area;
    }
}
