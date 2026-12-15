using System.Collections;
using System.Diagnostics;
using System.Reflection;
using RimUnity;
using PS = RimUnity.ParticleSystem;

internal static class AliveQueryChecks
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly MethodInfo Collect = typeof(PS).GetMethod("CollectSimulationSystems", Private);
    private static readonly FieldInfo Emitting = typeof(PS).GetField("emitting", Private);
    private static readonly FieldInfo Events = typeof(PS).GetField("subEmissionEvents", Private);
    private static readonly FieldInfo Trails = typeof(PS).GetField("trailStates", Private);

    // Keep the original graph construction as the oracle, including cycle errors.
    private static string Reference(PS root, bool children)
    {
        try
        {
            var systems = (List<PS>)Collect.Invoke(root, new object[] { children, children });
            return systems.Any(s => (bool)Emitting.GetValue(s) || s.particleCount > 0 ||
                ((ICollection)Trails.GetValue(s)).Count > 0 || ((ICollection)Events.GetValue(s)).Count > 0).ToString();
        }
        catch (TargetInvocationException e) when (e.InnerException is InvalidOperationException)
        { return e.InnerException.Message; }
    }

    private static PS Create(PS parent = null)
    {
        var go = new GameObject("query");
        if (parent != null) go.transform.parent = parent.transform;
        var ps = go.AddComponent<PS>();
        ps.main.maxParticles = 4;
        ps.main.playOnAwake = false;
        return ps;
    }

    private static void Link(PS from, PS to)
    {
        from.subEmitters.enabled = true;
        from.subEmitters.AddSubEmitter(to, ParticleSystemSubEmitterType.Manual, ParticleSystemSubEmitterProperties.InheritNothing);
    }

    internal static void Run()
    {
        RimUnity.Runtime.NativeRuntime.InitializeOnCurrentThread();
        int checks = 0, cycles = 0;
        void Compare(PS root)
        {
            foreach (bool children in new[] { false, true })
            {
                string expected = Reference(root, children), actual;
                try { actual = root.IsAlive(children).ToString(); }
                catch (InvalidOperationException e) { actual = e.Message; cycles++; }
                if (expected != actual) throw new Exception($"Query {checks}, children={children}: {expected} != {actual}");
                checks++;
            }
        }

        PS a = Create(), b = Create(a), c = Create(), d = Create(c);
        b.gameObject.SetActive(false); b.enabled = false;
        d.Emit(1); Link(b, c); Compare(a);
        if (a.IsAlive()) throw new Exception("External descendants leaked into query");
        c.Emit(1); Compare(a); c.Clear(false);
        b.Emit(1); Compare(a); b.Clear(false);
        a.Play(false); a.Pause(false); Compare(a);
        Link(c, b); Compare(a); c.subEmitters.enabled = false; Compare(a);
        a.Stop(false); Link(a, a); Compare(a); a.subEmitters.RemoveSubEmitter(0);
        Link(a, c); Link(a, null); Compare(a);
        c.main.startDelay = 2;
        var particle = new PS.Particle { startLifetime = 1, remainingLifetime = 1 };
        a.TriggerSubEmitter(0, ref particle);
        a.subEmitters.enabled = false; b.subEmitters.enabled = false;
        if (!a.IsAlive(false)) throw new Exception("Missing retained event");
        Compare(a); Link(c, a); Compare(a); c.subEmitters.enabled = false;
        RimUnity.Object.DestroyImmediate(c.gameObject); Compare(a); a.Clear(false); Compare(a);

        // A destroyed root can still be queried through a retained managed reference.
        PS self = Create();
        self.main.startDelay = 2;
        Link(self, self);
        self.TriggerSubEmitter(0, ref particle);
        self.subEmitters.enabled = false;
        Compare(self);
        RimUnity.Object.DestroyImmediate(self.gameObject);
        Compare(self);

        PS trail = Create();
        trail.emission.enabled = false; trail.trails.enabled = true; trail.trails.dieWithParticles = false;
        trail.trails.lifetime = 10; trail.main.startLifetime = .1f;
        trail.Emit(1); trail.Simulate(.15f, false, false); trail.Stop(false);
        if (trail.particleCount != 0 || !trail.IsAlive()) throw new Exception("Expected trail alone");
        Compare(trail); trail.Clear(); Compare(trail);

        var nodes = Enumerable.Range(0, 12).Select(_ => Create()).ToArray();
        var rng = new Random(238);
        for (int i = 0; i < 800; i++)
        {
            var p = nodes[rng.Next(nodes.Length)];
            p.subEmitters.entries = Array.Empty<PS.SubEmitter>();
            for (int j = rng.Next(4); j > 0; j--) Link(p, nodes[rng.Next(nodes.Length)]);
            p.subEmitters.enabled = rng.Next(4) != 0;
            p.transform.parent = p != nodes[0] && rng.Next(2) == 0 ? nodes[0].transform : null;
            p.gameObject.SetActive(rng.Next(2) == 0);
            if (rng.Next(2) == 0) p.Emit(1); else p.SetParticles(Array.Empty<PS.Particle>(), 0);
            Compare(nodes[0]); Compare(p);
        }
        Console.WriteLine($"PASS {checks} queries including {cycles} cycle exceptions");

        var roots = Enumerable.Range(0, 1170).Select(_ => Create()).ToArray();
        for (int i = 0; i < roots.Length; i++)
        {
            var p = roots[i];
            if (i % 3 == 1) p = Create(p);
            if (i % 3 == 2) { var target = Create(); Link(p, target); p = target; }
            if (i % 2 == 0) p.Emit(1);
        }
        int Sweep()
        {
            int live = 0;
            foreach (var p in roots) if (p.IsAlive()) live++;
            return live;
        }
        for (int i = 0; i < 10; i++) Sweep();
        var times = new double[7];
        long bytes = 0;
        var watch = new Stopwatch();
        for (int i = 0; i < times.Length; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            watch.Restart();
            for (int j = 0; j < 100; j++) if (Sweep() != 585) throw new Exception("Unexpected live count");
            watch.Stop();
            bytes += GC.GetAllocatedBytesForCurrentThread() - before;
            times[i] = watch.Elapsed.TotalMilliseconds;
        }
        Array.Sort(times);
        Console.WriteLine($"1170 x 100 queries, median {times[3]:F3} ms, {bytes / 7} bytes per run");
    }
}
