
using System.Collections;
using System.Diagnostics;
using System.Linq.Expressions;
using System.Reflection;
using RimUnity;

internal static partial class Program
{
    private static void CheckParticleBounds()
    {
        RimUnity.Runtime.NativeRuntime.InitializeOnCurrentThread();
        var vertex = typeof(Mesh).Assembly.GetType("RimUnity.ParticleVertex", true);
        var position = vertex.GetField("Position", Flags);
        var append = typeof(Mesh).GetMethods(Flags).Single(m => m.Name == "AppendParticleGeometry" && m.GetParameters().Length == 10);
        var packedType = append.GetParameters()[9].ParameterType;

        Action<Mesh, int> BuildAppend(Vector3[] points)
        {
            var packed = (IList)Activator.CreateInstance(packedType);
            foreach (var point in points)
            {
                var item = Activator.CreateInstance(vertex);
                position.SetValue(item, point);
                packed.Add(item);
            }
            var page = Expression.Parameter(typeof(Mesh));
            var range = Expression.Parameter(typeof(int));
            var indices = new List<int>(points.Length / 4 * 6 + 3);
            for (int i = 0; i + 3 < points.Length; i += 4)
            {
                indices.Add(i); indices.Add(i + 1); indices.Add(i + 2);
                indices.Add(i); indices.Add(i + 2); indices.Add(i + 3);
            }
            if (indices.Count == 0) indices.AddRange(new[] { 0, 0, 0 });
            var args = append.GetParameters().Take(7).Select(x => (Expression)Expression.Constant(null, x.ParameterType))
                .Append(Expression.Constant(indices)).Append(range).Append(Expression.Constant(packed, packedType));
            return Expression.Lambda<Action<Mesh, int>>(Expression.Call(page, append, args), page, range).Compile();
        }

        float nanA = BitConverter.Int32BitsToSingle(unchecked((int)0x7fc00011));
        float nanB = BitConverter.Int32BitsToSingle(unchecked((int)0xffc00022));
        var points = new[]
        {
            new Vector3(0f, -0f, 4f), new Vector3(-0f, 0f, -4f),
            new Vector3(float.PositiveInfinity, -2f, 1f), new Vector3(float.NegativeInfinity, 2f, 1f),
            new Vector3(nanA, -0f, nanB), new Vector3(nanB, 0f, nanA),
        };
        int[] Bits(Vector3 v) => new[] { BitConverter.SingleToInt32Bits(v.x), BitConverter.SingleToInt32Bits(v.y), BitConverter.SingleToInt32Bits(v.z) };
        var page = new Mesh { indexFormat = IndexFormat.UInt32 };
        try
        {
            var ranges = typeof(Mesh).GetField("particleSubmeshBounds", Flags);
            foreach (var a in points)
            foreach (var b in points)
            {
                page.Clear();
                BuildAppend(new[] { a, b })(page, 0);
                Bounds expected = default;
                expected.SetMinMax(Vector3.Min(a, b), Vector3.Max(a, b));
                var range = ((List<Bounds>)ranges.GetValue(page))[0];
                Check(Bits(expected.center).SequenceEqual(Bits(page.bounds.center)) &&
                    Bits(expected.extents).SequenceEqual(Bits(page.bounds.extents)) &&
                    Bits(expected.center).SequenceEqual(Bits(range.center)) &&
                    Bits(expected.extents).SequenceEqual(Bits(range.extents)), "packed bounds differ bitwise");
            }
            var random = new Random(9413);
            var input = Enumerable.Range(0, 256).Select(_ => new Vector3(random.NextSingle() * 100 - 50,
                random.NextSingle() * 2 - 1, random.NextSingle() * 100 - 50)).ToArray();
            var add = BuildAppend(input);
            Bounds expectedRange = default;
            expectedRange.SetMinMax(input.Aggregate(Vector3.Min), input.Aggregate(Vector3.Max));
            void Draw()
            {
                page.Clear();
                for (int range = 0; range < 48; range++) add(page, range);
            }
            Draw();
            Check(page.vertexCount == 48 * input.Length && page.subMeshCount == 48, "ordered page shape differs");
            Check(((List<Bounds>)ranges.GetValue(page)).All(r => Bits(r.center).SequenceEqual(Bits(expectedRange.center)) &&
                Bits(r.extents).SequenceEqual(Bits(expectedRange.extents))), "ordered range bounds differ");
            Console.WriteLine("PASS packed bounds bits: ordered ranges, signed zero, infinities and NaN payloads.");
            for (int i = 0; i < 1000; i++) Draw();
            long bytes = GC.GetAllocatedBytesForCurrentThread(), ticks = Stopwatch.GetTimestamp();
            for (int i = 0; i < 3000; i++) Draw();
            double elapsed = Stopwatch.GetElapsedTime(ticks).TotalMilliseconds / 3000;
            long allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
            Check(allocated == 0, "packed page allocates after warmup");
            Console.WriteLine(FormattableString.Invariant($"Packed append: {elapsed:F6} ms per 48 ranges; 0 B; CPU only."));
        }
        finally { RimUnity.Object.DestroyImmediate(page); }
    }
}
