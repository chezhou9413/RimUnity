using System;

namespace RimUnity;

//发射和形状采样与每粒子更新分开，避免模块配置混入动态状态。
public sealed partial class ParticleSystem
{
    //位置分段与时间小步保持一致，距离发射不会全部挤在本帧终点。
    private void Step(float dt, Vector3 emitterFrom, Vector3 emitterTo)
    {
        stepEmitterVelocity = dt > 0 ? (emitterTo - emitterFrom) * (main.simulationSpeed / dt) : Vector3.zero;
        if (dt <= 0)
        {
            if (subEmissionEvents.Count != 0)
                foreach (ref readonly Particle particle in particles.AsSpan(0, count))
                    CaptureParentMotion(particle, WorldPosition(particle), 0);
            AdvanceSubEmissions(0);
            previousPosition = emitterTo;
            return;
        }
        if (!playing && !emitting && count == 0 && trailStates.Count == 0 && subEmissionEvents.Count == 0) { previousPosition = emitterTo; return; }
        EnsureCapacity();
        // Age existing points before emission/integration records new points at this step.
        AgeTrails(dt);
        if (main.duration <= 0 || !float.IsFinite(main.duration)) throw new InvalidOperationException("粒子 duration 必须为有限正数。");
        float before = elapsed - delay;
        elapsed += dt;
        float now = elapsed - delay;
        PrepareCollisionCandidates();

#if RIMUNITY_PARTICLE_ANALYSIS
        using (Diagnostics.LabParticleDetail.Measure(Diagnostics.ParticleDetailStage.EmissionSchedule))
#endif
        {
        scheduledEmissions.Clear();
        if (emitting && emission.enabled && now >= 0)
        {
            float from = Math.Max(0, before), to = main.loop ? now : Math.Min(now, main.duration);
            if (to >= from)
            {
                float normalized = Mathf.Repeat(to, main.duration) / main.duration;
                float start = Mathf.Clamp01((from - before) / dt), end = Mathf.Clamp01((to - before) / dt);
                float rate = Math.Max(0, emission.rateOverTime.Evaluate(normalized, Random(randomSeed, 2)));
                ScheduleContinuous(ref carry, rate * (to - from), from, to, start, end);
                float distanceRate = Math.Max(0, emission.rateOverDistance.Evaluate(normalized, Random(randomSeed, 3)));
                if (distanceRate != 0)
                    ScheduleContinuous(ref distanceCarry, distanceRate * Vector3.Distance(emitterFrom, emitterTo) * (end - start), from, to, start, end);
                int first = (int)(from / main.duration), last = main.loop ? (int)(to / main.duration) : 0;
                for (int loop = first; loop <= last; loop++) foreach (Burst burst in emission.bursts)
                    for (int cycle = 0; cycle < BurstCycles(burst); cycle++)
                    {
                        float at = loop * main.duration + burst.time + cycle * burst.repeatInterval;
                        if (at >= loop * main.duration + main.duration || at > to || !(at > from || at == 0 && before <= 0 && now > 0)) continue;
                        if (Random01() < burst.probability)
                        {
                            float phase = (at - loop * main.duration) / main.duration;
                            float offset = Mathf.Clamp01((at - before) / dt);
                            int amount = Math.Max(0, Mathf.RoundToInt(burst.count.Evaluate(phase, Random01())));
                            if (amount > 0) scheduledEmissions.Add(new ScheduledEmission
                            { from = at, to = at, start = offset, end = offset, phase = phase, count = amount, burst = true });
                        }
                    }
            }
        }
        }
        //duration 与 emission 开关无关，禁用发射模块也必须结束非循环系统。
        if (emitting && !main.loop && now >= main.duration) emitting = false;
        previousPosition = emitterTo;
        EmitScheduled(dt, emitterFrom, emitterTo);
        collisionCandidates.Clear();
        AdvanceSubEmissions(dt);
        if (!emitting && count == 0 && trailStates.Count == 0 && subEmissionEvents.Count == 0 && !completed)
        {
            completed = true; playing = false;
            if (main.stopAction == ParticleSystemStopAction.Disable) gameObject.SetActive(false);
            else if (main.stopAction == ParticleSystemStopAction.Destroy) Destroy(gameObject);
            else if (main.stopAction == ParticleSystemStopAction.Callback) ParticleMessages.Send(gameObject, "OnParticleSystemStopped");
        }
    }

    private void AdvanceParticles(float to, float from)
    {
#if RIMUNITY_PARTICLE_ANALYSIS
        using var particleDetailScope = Diagnostics.LabParticleDetail.Measure(Diagnostics.ParticleDetailStage.AdvanceParticles);
#endif

        // No script callbacks run inside this synchronous advance. Module switches
        // are read again at every emission/physics checkpoint, never cached across Steps.
        bool physics = collision.enabled || trigger.enabled;
        bool recordTrails = trails.enabled && trails.mode != ParticleSystemTrailMode.Ribbon;
        bool constantGravity = main.gravityModifier.mode == ParticleSystemCurveMode.Constant;
        bool gravityOnly = constantGravity && !forceOverLifetime.enabled && !externalForces.enabled
            && !inheritVelocity.enabled && !velocityOverLifetime.enabled && !limitVelocityOverLifetime.enabled
            && !noise.enabled && !rotationOverLifetime.enabled && !rotationBySpeed.enabled;
        Vector3? systemGravity = null;
        var step = new IntegrationStep(this, Mathf.Max(0, to - from));
        for (int i = count - 1; i >= 0; i--)
        {

#if RIMUNITY_PARTICLE_ANALYSIS
        Diagnostics.LabParticleDetail.Work(Diagnostics.ParticleDetailWork.ParticleVisits, 1);
#endif
            ref Particle p = ref particles[i];
            if (p.birthOffset > to) continue;
            float birthOffset = Mathf.Max(from, p.birthOffset);
            // Death/collision subemitters may add events while this loop runs.
            // Keep the event count live; disabled emission modules do not retire events.
            Vector3 fromPosition = physics || subEmissionEvents.Count != 0 ? WorldPosition(p) : default;
            float particleDt = Mathf.Max(0, to - birthOffset); p.birthOffset = to;
            bool ring = main.ringBufferMode != ParticleSystemRingBufferMode.Disabled && p.remainingLifetime >= 0;
            float aliveDt = Mathf.Min(particleDt, Mathf.Max(0, p.remainingLifetime));
            if (ring && main.ringBufferMode == ParticleSystemRingBufferMode.LoopUntilReplaced) aliveDt = particleDt;
            p.elapsedAge += aliveDt;
            p.remainingLifetime -= particleDt;
            if (ring) UpdateRingAge(ref p);
            bool useSystemGravity = constantGravity && p.eventSpace is not { local: true };
            if (useSystemGravity && !systemGravity.HasValue)
                systemGravity = ConvertSpace(new Vector3(0, -9.81f * main.gravityModifier.constant, 0),
                    ParticleSystemSimulationSpace.World, null);
            if (gravityOnly && useSystemGravity)
                IntegrateGravityOnly(ref p, aliveDt, systemGravity.GetValueOrDefault());
            else
                Integrate(ref p, aliveDt, useSystemGravity ? systemGravity : null, in step);
            if (physics) ApplyParticlePhysics(ref p, fromPosition, aliveDt, birthOffset);
            if (recordTrails) RecordTrailCore(p, in step.Positions, true);
            if (subEmissionEvents.Count != 0) CaptureParentMotion(p, fromPosition, aliveDt);
            if (p.physicsKilled || p.remainingLifetime < 0 || p.remainingLifetime == 0 && !ring)
            {
                SubEmit(p, 2, birthOffset + aliveDt); ReleaseParticle(p.identity);
                particles[i] = particles[--count]; particles[count] = default; continue;
            }
        }
    }

    //零循环次数表示在系统时长内重复；非法间隔不能产生无界循环。
    private int BurstCycles(Burst burst)
    {
        if (burst.cycleCount < 0 || burst.probability < 0 || burst.probability > 1 || !float.IsFinite(burst.time) || !float.IsFinite(burst.repeatInterval))
            throw new InvalidOperationException("Burst 的次数、概率或时间不合法。");
        if (burst.cycleCount == 1) return 1;
        if (burst.repeatInterval <= 0) throw new InvalidOperationException("重复 Burst 的间隔必须大于零。");
        int available = Math.Max(0, Mathf.CeilToInt((main.duration - burst.time) / burst.repeatInterval));
        return burst.cycleCount == 0 ? available : Math.Min(burst.cycleCount, available);
    }

    //分别累计时间与距离余量，在跨过每个整数阈值的位置出生。
    private void ScheduleContinuous(ref float remainder, float amount, float from, float to, float start, float end)
    {
        // Drop only this invalid emission sample, preserving the last valid carry so
        // later samples can resume without NaN contamination or catch-up emission.
        if (!float.IsFinite(amount)) return;
        float old = remainder, total = old + amount;
        int number = (int)Math.Min(int.MaxValue, Math.Floor(total));
        remainder = total - (float)Math.Floor(total);
        if (number > 0) scheduledEmissions.Add(new ScheduledEmission
        { from = from, to = to, start = start, end = end, amount = amount, remainder = old, count = number });
    }

    //出生属性的不同随机通道互不影响。
    private void Spawn(EmitParams args, Vector3? emitterPosition = null, float? sampleTime = null, float birthOffset = 0,
        float? emissionTime = null, int batchIndex = 0, int batchCount = 1)
    {
#if RIMUNITY_PARTICLE_ANALYSIS
        using var particleDetailScope = Diagnostics.LabParticleDetail.Measure(Diagnostics.ParticleDetailStage.Spawn);
#endif

#if RIMUNITY_PARTICLE_ANALYSIS
        Diagnostics.LabParticleDetail.Work(Diagnostics.ParticleDetailWork.SpawnAttempts);
#endif
        float t = args.sampleTime ?? sampleTime ?? (main.duration > 0 ? Mathf.Repeat(Math.Max(0, elapsed - delay), main.duration) / main.duration : 0);
        uint seed = args.seed ?? (uint)(Random01() * uint.MaxValue);
        float Eval(MinMaxCurve c, uint salt) => c.Evaluate(t, Random(seed, salt));
        float shapeTime = emissionTime ?? (args.sampleTime.HasValue ? t * main.duration : Math.Max(0, elapsed - delay));
        Shape(shapeTime, batchIndex, batchCount, out Vector3 point, out Vector3 direction, out Color shapeColor);
        if (shapeRejected) return;
        Vector3 emitter = args.emitterWorld ?? emitterPosition ?? transform.position;
        point = ShapeWorldPosition(point) + emitter - transform.position;
        direction = transform.TransformDirection(direction);
        var p = new Particle
        {
            randomSeed = seed,
            initialEmitterVelocity = inheritVelocity.enabled && main.simulationSpace == ParticleSystemSimulationSpace.World ? InheritedSourceVelocity(args.eventSpace) : Vector3.zero,
            angularVelocity3D = args.angular ?? Vector3.zero,
            identity = ++nextIdentity, birthOffset = args.scheduledOffset ?? birthOffset,
            eventSpace = args.eventSpace,
            position = args.p.HasValue ? args.p.Value + (args.applyShapeToPosition ? FromWorld(point, args.eventSpace) - FromWorld(emitter, args.eventSpace) : Vector3.zero) : FromWorld(point, args.eventSpace),
            velocity = args.v ?? FromWorldVector(direction, args.eventSpace) * Eval(main.startSpeed, 1),
            startLifetime = args.life ?? Eval(main.startLifetime, 2),
            startSize3D = args.s ?? (main.startSize3D ? new Vector3(Eval(main.startSizeX, 3), Eval(main.startSizeY, 4), Eval(main.startSizeZ, 5)) : Vector3.one * Eval(main.startSize, 3)),
            rotation3D = args.r ?? ((main.startRotation3D ? new Vector3(Eval(main.startRotationX, 6), Eval(main.startRotationY, 7), Eval(main.startRotationZ, 8)) : new Vector3(0, 0, Eval(main.startRotation, 8))) * Mathf.Rad2Deg),
            startColor = args.c ?? (Color32)main.startColor.Evaluate(t, Random(seed, 9))
        };
        if (shape.enabled && shape.alignToDirection && !args.r.HasValue && direction.sqrMagnitude > 0)
        {
            p.alignedToDirection = true;
            p.rotation3D = (Quaternion.FromToRotation(Vector3.forward, FromWorldVector(direction, args.eventSpace)) * Quaternion.Euler(p.rotation3D)).eulerAngles;
        }
        p.startColor = (Color)p.startColor * shapeColor;
        if (Random(seed, 223) < main.flipRotation) p.rotation3D = -p.rotation3D;
        if (lifetimeByEmitterSpeed.enabled)
        {
            float speed = InheritedSourceVelocity(args.eventSpace).magnitude;
            float phase = Mathf.InverseLerp(lifetimeByEmitterSpeed.range.x, lifetimeByEmitterSpeed.range.y, speed);
            p.startLifetime *= lifetimeByEmitterSpeed.curve.Evaluate(phase, Random(seed, 224));
        }
        if (args.inheritedColor.HasValue) p.startColor = (Color)p.startColor * args.inheritedColor.Value;
        if (args.inheritedSize.HasValue) p.startSize3D = Vector3.Scale(p.startSize3D, args.inheritedSize.Value);
        if (args.inheritedRotation.HasValue) p.rotation3D += args.inheritedRotation.Value;
        if (args.inheritedLifetime.HasValue) p.startLifetime *= args.inheritedLifetime.Value;
        p.remainingLifetime = p.startLifetime;
        if (p.startLifetime <= 0) return;
        ReserveParticleSlot();

#if RIMUNITY_PARTICLE_ANALYSIS
        Diagnostics.LabParticleDetail.Work(Diagnostics.ParticleDetailWork.Births, 1);
#endif
        completed = false; particles[count++] = p; RecordTrail(p); SubEmit(p, 0, p.birthOffset);
    }

}
