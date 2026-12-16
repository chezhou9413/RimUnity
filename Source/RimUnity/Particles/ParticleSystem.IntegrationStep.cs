namespace RimUnity;

public sealed partial class ParticleSystem
{
    // Numeric snapshot for a single synchronous AdvanceParticles interval.
    // Event-local transforms still come from each particle.
    private readonly struct IntegrationStep
    {
        internal readonly float Duration, Damping;
        internal readonly bool Transformed;
        internal readonly Quaternion Local, InverseLocal, Simulation, InverseSimulation;
        internal readonly Vector3 Origin;
        internal readonly DrawSpace Positions;

        internal IntegrationStep(ParticleSystem system, float duration)
        {
            this = default;
            if (system.count == 0) return;
            var limit = system.limitVelocityOverLifetime;
            var velocity = system.velocityOverLifetime;
            var force = system.forceOverLifetime;
            if (limit.enabled)
            {
                Duration = duration;
                Damping = DampingFactor(limit.dampen, duration);
            }
            if (velocity.enabled || system.trails.enabled && system.trails.worldSpace
                && system.trails.mode != ParticleSystemTrailMode.Ribbon)
                Positions = new DrawSpace(system);
            bool axes = limit.enabled && limit.separateAxes;
            if (!velocity.enabled && !force.enabled && !axes &&
                system.main.gravityModifier.mode == ParticleSystemCurveMode.Constant) return;
            if (velocity.enabled) Origin = system.transform.position;
            if (velocity.enabled && velocity.space == ParticleSystemSimulationSpace.Local
                || force.enabled && force.space == ParticleSystemSimulationSpace.Local
                || axes && limit.space == ParticleSystemSimulationSpace.Local)
            {
                Local = system.transform.rotation;
                InverseLocal = Quaternion.Inverse(Local);
            }
            var source = system.SimulationTransform;
            Transformed = source != null;
            if (Transformed)
            {
                Simulation = source.rotation;
                InverseSimulation = Quaternion.Inverse(Simulation);
            }
        }
    }
}
