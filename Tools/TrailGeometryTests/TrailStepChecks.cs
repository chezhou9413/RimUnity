using System;
using System.Collections;
using System.Linq;
using RimUnity;
using Object = RimUnity.Object;

internal static partial class GeometryPipelineChecks
{
    private static void TrailAdvance()
    {
        const float dt = 1f / 128;
        var root = new GameObject("Trail advance");
        try
        {
            var system = Setup(root, 5, null);
            var particles = Enumerable.Range(0, 128).Select(Sample).ToArray();
            foreach (ref var p in particles.AsSpan()) p.startSize3D = Vector3.one;
            system.main.maxParticles = particles.Length;
            system.trails.minVertexDistance = 0;
            system.trails.worldSpace = system.trails.sizeAffectsWidth = system.trails.sizeAffectsLifetime = true;
            system.trails.lifetime = 17 * dt / 4096;
            system.sizeOverLifetime.enabled = true;
            system.sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1, AnimationCurve.Constant(0, 1, 1));
            system.SetParticles(particles);
            var advance = typeof(ParticleSystem).GetMethod("AdvanceParticles", Instance).CreateDelegate<Action<float, float>>(system);
            var age = typeof(ParticleSystem).GetMethod("AgeTrails", Instance).CreateDelegate<Action<float>>(system);
            float t = 0;
            void Step()
            {
                age(dt);
                float from = t;
                t += dt;
                advance(t, from);
            }
            for (int i = 0; i < 64; i++) Step();
            var trails = (IDictionary)Get(system, "trailStates");
            if (trails.Count != particles.Length) throw new Exception("Missing live trails");
            foreach (object state in trails.Values)
            {
                var points = (IList)Get(state, "points");
                if (points.Count < 16 || points.Count > 18) throw new Exception("Unexpected live length");
                Add(points.Count); Add((float)Get(state, "width"));
                foreach (object point in points)
                {
                    Add((Vector3)Get(point, "position")); Add((float)Get(point, "distance"));
                    Add((float)Get(point, "remaining")); Add((float)Get(point, "lifetime"));
                }
            }
            Measure("trail-aging", () => age(0), 1024);
            Measure("trail-advance-record-age", Step, 1024);
        }
        finally { Object.DestroyImmediate(root); }
    }

    // Hold the final page contents fixed after different warm-up prefixes.
    private static void CapacityCheck(Material material, Camera camera)
    {
        foreach (int seed in new[] { 3, 4 })
        {
            Clear();
            var root = new GameObject("Page capacity");
            try
            {
                var system = Setup(root, 0, material);
                var renderer = root.GetComponent<ParticleSystemRenderer>();
                var data = Enumerable.Range(0, 4).Select(Sample).ToArray();
                for (int frame = 0; frame < 2; frame++)
                {
                    Advance(0); Begin();
                    try
                    {
                        system.SetParticles(data, frame == 0 ? seed : 3);
                        for (int i = 0; i < (frame == 0 ? 1 : 1792); i++) Draw(renderer, system, camera);
                        var page = Page();
                        Flush(page);
                        var usage = Batch.GetMethod("ReadPoolUsage", Static).Invoke(null, null);
                        Console.WriteLine($"POOL seed={seed} vertices={page.vertexCount} {usage}");
                    }
                    finally { End(); }
                }
            }
            finally { Clear(); Object.DestroyImmediate(root); }
        }
        int Bits(float value) => BitConverter.SingleToInt32Bits(value);
        Vector3 f = new Vector3(.2f, .7f, -.13f).normalized;
        Vector3 direct = Vector3.Cross(Vector3.up, f.normalized).normalized;
        Vector3 exact = Quaternion.LookRotation(f, Vector3.up) * Vector3.right;
        var matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(-1, 1, 1));
        Console.WriteLine($"MATH basis {Bits(exact.x):X8}/{Bits(direct.x):X8} {Bits(exact.y):X8}/{Bits(direct.y):X8} {Bits(exact.z):X8}/{Bits(direct.z):X8} TRS m10 {Bits(matrix.m10):X8}/{Bits(Matrix4x4.identity.m10 * -1):X8} pivot {Bits(-0f + 0f):X8}/{Bits(-0f):X8}");
    }
}
