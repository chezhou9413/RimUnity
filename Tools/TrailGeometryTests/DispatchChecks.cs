using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using RimUnity;
using Object = RimUnity.Object;
using Event = RimUnity.ParticleSystemTriggerEventType;
using Query = RimUnity.ParticleSystemColliderQueryMode;

internal static partial class GeometryPipelineChecks
{
    private static void Cameras(Camera first, bool reference)
    {
        var frame = typeof(Camera).Assembly.GetType("RimUnity.ParticleFrame", true);
        var active = (HashSet<Camera>)typeof(Camera).GetField("Active", Static).GetValue(null);
        // Reproduce the original loop with a no-op visitor instead of GPU rendering.
        void Baseline(Action<Camera> visit)
        {
            foreach (var camera in active.OrderBy(c => c.depth))
                if (camera.isActiveAndEnabled && camera.targetTexture != null) visit(camera);
        }
        var method = frame.GetMethod("RenderOffscreen", Static);
        Action<Action<Camera>> schedule = method == null ? Baseline : method.CreateDelegate<Action<Action<Camera>>>();
        if (measure && (method == null) != reference) throw new Exception("Wrong runtime selected");
        var target = (RenderTexture)RuntimeHelpers.GetUninitializedObject(typeof(RenderTexture));
        var root = new GameObject("offscreen sort");
        var cameras = new List<Camera> { first };
        try
        {
            int hits = 0;
            Action<Camera> visit = _ => hits++;
            if (active.Count != 1) throw new Exception("Expected one camera");
            Measure("camera-one", () => schedule(visit), 20000, !reference);
            if (hits != 0) throw new Exception("Unexpected offscreen visit");
            first.depth = 1;
            foreach (float depth in new[] { 1f, float.NaN, 2, float.NaN, -0f, 0f, float.NegativeInfinity })
            {
                var camera = root.AddComponent<Camera>(); camera.depth = depth;
                cameras.Add(camera);
            }
            foreach (var camera in cameras) camera.targetTexture = target;
            var expected = active.OrderBy(c => c.depth).ToArray();
            var actual = new List<Camera>();
            schedule(actual.Add);
            if (!actual.SequenceEqual(expected)) throw new Exception("Unstable depth/NaN sort");
            Measure("camera-eight", () => schedule(visit), 10000, !reference);

            actual.Clear();
            expected[^1].targetTexture = null;
            schedule(camera =>
            {
                actual.Add(camera);
                if (actual.Count != 1) return;
                expected[^1].targetTexture = target;
                expected[^1].depth = -100;
                var added = root.AddComponent<Camera>(); added.targetTexture = target;
                cameras.Add(added);
                var nested = new List<Camera>(); schedule(nested.Add);
                if (!nested.SequenceEqual(active.OrderBy(c => c.depth))) throw new Exception("Nested camera snapshot");
            });
            if (!actual.SequenceEqual(expected)) throw new Exception("Outer camera snapshot changed");
            try { schedule(_ => throw new ApplicationException()); }
            catch (ApplicationException) { }
            if (method != null && ((Camera[])frame.GetField("spareCameras", Static).GetValue(null)).Any(c => !ReferenceEquals(c, null)))
                throw new Exception("Retained camera reference");
            Console.WriteLine("PASS camera order, reentry, target change and exception cleanup");
        }
        finally
        {
            foreach (var camera in cameras) camera.targetTexture = null;
            Object.DestroyImmediate(root);
        }
    }

    private sealed class TriggerListener : MonoBehaviour
    {
        internal Action Callback;
        private void OnParticleTrigger() => Callback();
    }

    private delegate void Process(ref ParticleSystem.Particle particle, float offset);

    private static void Triggers(bool reference)
    {
        var root = new GameObject("trigger");
        try
        {
            var system = root.AddComponent<ParticleSystem>();
            var module = system.trigger;
            module.enabled = true;
            module.inside = module.outside = module.enter = module.exit = ParticleSystemOverlapAction.Callback;
            module.colliderQueryMode = Query.All;
            var left = root.AddComponent<SphereCollider>();
            var right = root.AddComponent<SphereCollider>();
            module.colliders = new Collider[] { left, right, left };
            var data = new[] { Sample(1), Sample(2) };
            data[0].position = Vector3.zero; data[1].position = Vector3.one * 10;
            system.SetParticles(data); system.GetParticles(data);
            var process = typeof(ParticleSystem).GetMethod("ProcessTriggers", Instance).CreateDelegate<Process>(system);
            var clear = typeof(ParticleSystem).GetMethod("ClearTriggerEvents", Instance).CreateDelegate<Action>(system);
            void Tick(int i) { clear(); process(ref data[i], 0); }
            var rows = new List<ParticleSystem.Particle>();
            Tick(1);
            if (system.GetTriggerParticles(Event.Outside, rows, out var outside) != 1 || outside.GetColliderCount(0) != 0)
                throw new Exception("Outside callback");
            Measure("trigger-outside", () => Tick(1), 10000, !reference);
            Tick(0);
            if (system.GetTriggerParticles(Event.Enter, rows, out var entered) != 1 || entered.GetColliderCount(0) != 2)
                throw new Exception("Missing distinct contacts");
            Measure("trigger-stay-all", () => Tick(0), 10000, !reference);
            module.colliderQueryMode = Query.One;
            module.colliders = new Collider[] { right, left };
            Tick(0);
            Measure("trigger-stay-one", () => Tick(0), 10000, !reference);
            if (system.GetTriggerParticles(Event.Enter, rows) != 0 ||
                system.GetTriggerParticles(Event.Inside, rows, out var one) != 1 ||
                one.GetColliderCount(0) != 1 || one.GetCollider(0, 0) != right) throw new Exception("Reordered contact");
            var particle = rows[0]; particle.velocity = new Vector3(8, 9, 10); rows[0] = particle;
            system.SetTriggerParticles(Event.Inside, rows);
            system.GetParticles(data);
            if (data[0].velocity != particle.velocity) throw new Exception("Trigger writeback");
            module.colliderQueryMode = Query.All;
            data[0].position = data[1].position;
            Tick(0);
            if (system.GetTriggerParticles(Event.Exit, rows, out var exited) != 1 || exited.GetCollider(0, 0) != right)
                throw new Exception("Missing last contacts");
            data[0].position = Vector3.zero; Tick(0);
            if (system.GetTriggerParticles(Event.Enter, rows) != 1 || entered.GetCollider(0, 0) != left ||
                entered.GetCollider(0, 1) != right || one.GetCollider(0, 0) != right) throw new Exception("Snapshot mutated on reentry");
            var dispatch = typeof(ParticleSystem).GetMethod("DispatchTriggerEvents", Instance).CreateDelegate<Action>(system);
            var listener = root.AddComponent<TriggerListener>();
            int calls = 0;
            listener.Callback = () =>
            {
                if (++calls != 1) return;
                system.GetTriggerParticles(Event.Inside, rows, out var saved);
                module.colliders = new Collider[] { left };
                Tick(0);
                dispatch();
                if (saved.GetColliderCount(0) != 2 || saved.GetCollider(0, 0) != right)
                    throw new Exception("Nested callback mutated contacts");
            };
            dispatch();
            if (calls != 2 || system.GetTriggerParticles(Event.Inside, rows) != 1)
                throw new Exception("Nested Trigger dispatch");
            module.colliderQueryMode = Query.Disabled;
            Tick(0);
            if (system.GetTriggerParticles(Event.Inside, rows, out var disabled) != 1 || disabled.GetColliderCount(0) != 0)
                throw new Exception("Disabled query exposed contacts");
            if (typeof(ParticleSystem).GetField("spareContacts", Instance)?.GetValue(system) is System.Collections.IList spare && spare.Count != 0)
                throw new Exception("Retained scratch contacts");
            particle = rows[0]; particle.remainingLifetime = 0; rows[0] = particle;
            system.SetTriggerParticles(Event.Inside, rows);
            if (system.particleCount != 1) throw new Exception("Death writeback");
            Console.WriteLine("PASS Trigger outside, enter, stay, duplicate, reorder, exit, reentry, ownership and writeback");
        }
        finally { Object.DestroyImmediate(root); }
    }
}
