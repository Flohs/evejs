using Unity.Mathematics;

namespace EveJs.Movement
{
    /// <summary>Result of one velocity integration step.</summary>
    public readonly struct VelocityIntegration
    {
        public readonly double3 NextVelocity;
        public readonly double3 PositionDelta;
        public readonly double Decay;
        public readonly double Tau;

        public VelocityIntegration(double3 nextVelocity, double3 positionDelta, double decay, double tau)
        {
            NextVelocity = nextVelocity;
            PositionDelta = positionDelta;
            Decay = decay;
            Tau = tau;
        }
    }

    /// <summary>Result of one heading turn step (runtime.js rotateDirectionToward).</summary>
    public readonly struct TurnStep
    {
        public readonly double3 Direction;
        public readonly double Degrees;
        public readonly bool Snapped;

        public TurnStep(double3 direction, double degrees, bool snapped)
        {
            Direction = direction;
            Degrees = degrees;
            Snapped = snapped;
        }
    }

    /// <summary>
    /// The EVE subwarp flight model, ported from server/src/space/runtime.js.
    /// Ships are not force-integrated rigidbodies: velocity exponentially decays
    /// toward a desired velocity with time constant tau = mass * inertia / 1e6,
    /// and the position update uses the exact closed-form integral, so the result
    /// is independent of tick rate.
    /// </summary>
    public static class MovementIntegrator
    {
        /// <summary>runtime.js deriveOfficialTauSeconds.</summary>
        public static double DeriveOfficialTauSeconds(double massKg, double inertiaModifier)
        {
            double tau = massKg * inertiaModifier / 1_000_000.0;
            return tau > 0.0 ? tau : 0.0;
        }

        /// <summary>runtime.js calculateAlignTimeSecondsFromMassInertia.</summary>
        public static double CalculateAlignTimeSeconds(double massKg, double inertiaModifier, double fallback = 0.0)
        {
            if (massKg > 0.0 && inertiaModifier > 0.0)
            {
                return MovementConstants.DestinyAlignLogDenominator * massKg * inertiaModifier / 1_000_000.0;
            }
            return fallback;
        }

        /// <summary>
        /// runtime.js integrateVelocityTowardTarget — exact solution of
        /// dv/dt = (v_desired - v) / tau over a step of deltaSeconds:
        ///   v'   = v_d + (v - v_d) * e^(-dt/tau)
        ///   dpos = v_d * dt + (v - v_d) * tau * (1 - e^(-dt/tau))
        /// </summary>
        public static VelocityIntegration IntegrateVelocityTowardTarget(
            in double3 currentVelocity,
            in double3 desiredVelocity,
            double responseSeconds,
            double deltaSeconds)
        {
            double tau = math.max(responseSeconds, MovementConstants.MinAgilitySeconds);
            double delta = math.max(deltaSeconds, 0.0);
            double decay = math.exp(-(delta / tau));
            double3 velocityOffset = currentVelocity - desiredVelocity;
            double3 nextVelocity = desiredVelocity + velocityOffset * decay;
            double3 positionDelta = desiredVelocity * delta + velocityOffset * (tau * (1.0 - decay));
            return new VelocityIntegration(nextVelocity, positionDelta, decay, tau);
        }

        /// <summary>
        /// runtime.js deriveTurnDegreesPerTick — bounded inverse curve so capital
        /// hulls still converge while small hulls turn sharply. Per 100 ms tick.
        /// </summary>
        public static double DeriveTurnDegreesPerTick(double agilitySeconds)
        {
            double normalizedAgility = math.max(agilitySeconds, MovementConstants.MinAgilitySeconds);
            return math.clamp(75.0 / normalizedAgility, 0.75, 12.0);
        }

        /// <summary>
        /// runtime.js rotateDirectionToward — heading update. Within 4 degrees (or
        /// from near-rest) the nose snaps to the target, matching client behavior;
        /// otherwise it slerps by an agility-derived per-tick step.
        /// </summary>
        public static TurnStep RotateDirectionToward(
            in double3 currentDirection,
            in double3 targetDirection,
            double deltaSeconds,
            double agilitySeconds,
            double currentSpeedFraction)
        {
            double3 current = EveMath.NormalizeSafe(currentDirection, targetDirection);
            double3 target = EveMath.NormalizeSafe(targetDirection, current);
            TurnMetrics turnMetrics = EveMath.GetTurnMetrics(current, target);
            double degrees = turnMetrics.Degrees;

            if (!double.IsFinite(turnMetrics.Radians) || turnMetrics.Radians <= MovementConstants.TurnAlignmentRadians)
            {
                return new TurnStep(target, degrees, snapped: true);
            }

            // Destiny turns much faster than it changes speed; from near-rest the
            // client effectively snaps to the requested heading before accelerating.
            if (currentSpeedFraction <= 0.1)
            {
                return new TurnStep(target, degrees, snapped: true);
            }

            double degPerTick = DeriveTurnDegreesPerTick(agilitySeconds);
            double tickScale = math.max(deltaSeconds / 0.1, 0.05);
            double maxStepDegrees = degPerTick * tickScale;
            double turnPercent = math.clamp(maxStepDegrees / math.max(degrees, 0.001), 0.001, 1.0);
            return new TurnStep(
                EveMath.SlerpDirection(current, target, turnPercent, turnMetrics.Radians),
                degrees,
                snapped: false);
        }

        /// <summary>
        /// runtime.js applyDesiredVelocity — one subwarp step: integrate velocity
        /// toward desiredDirection * desiredSpeed and advance the heading.
        /// Mutates the entity. Returns true if the entity moved meaningfully.
        /// </summary>
        public static bool ApplyDesiredVelocity(
            SpaceEntity entity,
            in double3 desiredDirection,
            double desiredSpeed,
            double deltaSeconds)
        {
            double3 previousPosition = entity.Position;
            double3 previousVelocity = entity.Velocity;
            double3 headingSource = EveMath.NormalizeSafe(entity.Direction, desiredDirection);
            double3 targetDirection = EveMath.NormalizeSafe(desiredDirection, headingSource);
            double agilitySeconds = entity.Stats.AgilitySeconds;
            double currentSpeedFraction = entity.Stats.MaxVelocityMs > 0.0
                ? math.max(0.0, math.length(entity.Velocity) / entity.Stats.MaxVelocityMs)
                : 0.0;

            double3 desiredVelocity = targetDirection * math.max(0.0, desiredSpeed);
            VelocityIntegration integration = IntegrateVelocityTowardTarget(
                previousVelocity,
                desiredVelocity,
                agilitySeconds,
                deltaSeconds);
            double nextSpeed = math.length(integration.NextVelocity);

            TurnStep turnStep = RotateDirectionToward(
                headingSource,
                targetDirection,
                deltaSeconds,
                agilitySeconds,
                currentSpeedFraction);

            entity.Direction = nextSpeed > 0.05
                ? EveMath.NormalizeSafe(integration.NextVelocity, turnStep.Direction)
                : turnStep.Direction;
            entity.Velocity = nextSpeed <= 0.05 ? double3.zero : integration.NextVelocity;
            if (desiredSpeed <= 0.001 && math.length(entity.Velocity) < 0.1)
            {
                entity.Velocity = double3.zero;
            }

            entity.Position += integration.PositionDelta;

            return math.distance(previousPosition, entity.Position) > 1.0
                || math.distance(previousVelocity, entity.Velocity) > 0.5;
        }
    }
}
