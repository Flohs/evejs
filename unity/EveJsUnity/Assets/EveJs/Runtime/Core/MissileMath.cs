using System;
using Unity.Mathematics;

namespace EveJs.Movement
{
    public enum MissileCollisionReason : byte
    {
        None = 0,
        AlreadyInsideRadius = 1,
        RelativeSweep = 2,
    }

    /// <summary>Result of a swept-sphere missile/target intersection test
    /// (runtime.js resolveMissileSweptImpact).</summary>
    public readonly struct MissileSweptImpact
    {
        public readonly bool ImpactOccurred;
        public readonly MissileCollisionReason CollisionReason;

        /// <summary>Impact time within the step in seconds (rounded to 6 decimals like the server); NaN when no impact.</summary>
        public readonly double ImpactTimeSeconds;

        /// <summary>Impact time in ms (rounded to 3 decimals); NaN when no impact.</summary>
        public readonly double ImpactTimeMs;

        public readonly double ClosestTimeSeconds;
        public readonly double StartSurfaceDistance;
        public readonly double ClosestSurfaceDistance;

        /// <summary>Missile position at impact/closest approach. NOTE: rounded to
        /// 0.1 m, exactly like the server (its debug summarization feeds sim state).</summary>
        public readonly double3 MissileImpactPosition;

        /// <summary>Target position at impact/closest approach (rounded to 0.1 m).</summary>
        public readonly double3 TargetImpactPosition;

        public MissileSweptImpact(
            bool impactOccurred,
            MissileCollisionReason collisionReason,
            double impactTimeSeconds,
            double impactTimeMs,
            double closestTimeSeconds,
            double startSurfaceDistance,
            double closestSurfaceDistance,
            double3 missileImpactPosition,
            double3 targetImpactPosition)
        {
            ImpactOccurred = impactOccurred;
            CollisionReason = collisionReason;
            ImpactTimeSeconds = impactTimeSeconds;
            ImpactTimeMs = impactTimeMs;
            ClosestTimeSeconds = closestTimeSeconds;
            StartSurfaceDistance = startSurfaceDistance;
            ClosestSurfaceDistance = closestSurfaceDistance;
            MissileImpactPosition = missileImpactPosition;
            TargetImpactPosition = targetImpactPosition;
        }
    }

    /// <summary>
    /// Missile flight and collision, ported from runtime.js. Missiles are FOLLOW
    /// balls that fly at max velocity directly at the target's current position
    /// with near-instant turning, and impact via a relative swept-sphere test so
    /// fast missiles cannot tunnel through targets between ticks.
    /// </summary>
    public static class MissileMath
    {
        private static double Round(double value, int decimals)
        {
            double factor = Math.Pow(10, decimals);
            return Math.Round(value * factor, MidpointRounding.AwayFromZero) / factor;
        }

        private static double3 RoundVector1(in double3 v)
        {
            // runtime.js summarizeVector — 1 decimal.
            return new double3(Round(v.x, 1), Round(v.y, 1), Round(v.z, 1));
        }

        /// <summary>runtime.js getMissileImpactDistance — surface distance using the
        /// TARGET radius only (the missile radius is visual).</summary>
        public static double GetMissileImpactDistance(SpaceEntity missile, SpaceEntity target)
        {
            return math.max(
                0.0,
                math.distance(missile.Position, target.Position) - math.max(1.0, target.Stats.Radius));
        }

        /// <summary>runtime.js resolveMissileTargetStepStartPosition (fallback path:
        /// rewind the target by its velocity; the server's motion-debug shortcut is
        /// equivalent for entities advanced with the standard integrator).</summary>
        public static double3 ResolveTargetStepStartPosition(SpaceEntity target, double deltaSeconds)
        {
            double3 currentTargetPosition = target.Position;
            if (math.max(0.0, deltaSeconds) <= 0.000001)
            {
                return currentTargetPosition;
            }
            return currentTargetPosition - target.Velocity * deltaSeconds;
        }

        /// <summary>runtime.js resolveMissileSweptImpact — quadratic sweep of the
        /// missile point against the target sphere in the target's relative frame.</summary>
        public static MissileSweptImpact ResolveSweptImpact(
            in double3 missileStartPosition,
            in double3 missileVelocity,
            in double3 targetStartPosition,
            in double3 targetEndPosition,
            double targetRadius,
            double deltaSeconds)
        {
            double stepSeconds = math.max(0.0, deltaSeconds);
            double impactRadius = math.max(1.0, targetRadius);
            double3 targetStepVelocity = stepSeconds > 0.000001
                ? (targetEndPosition - targetStartPosition) / stepSeconds
                : double3.zero;
            double3 relativeStart = missileStartPosition - targetStartPosition;
            double3 relativeVelocity = missileVelocity - targetStepVelocity;
            double relativeVelocityMagnitudeSquared = math.dot(relativeVelocity, relativeVelocity);
            double startCenterDistance = math.length(relativeStart);
            double startSurfaceDistance = math.max(0.0, startCenterDistance - impactRadius);

            double closestTimeSeconds = 0.0;
            if (relativeVelocityMagnitudeSquared > 0.000001)
            {
                closestTimeSeconds = math.clamp(
                    -math.dot(relativeStart, relativeVelocity) / relativeVelocityMagnitudeSquared,
                    0.0,
                    stepSeconds);
            }
            double3 relativeClosestVector = relativeStart + relativeVelocity * closestTimeSeconds;
            double closestCenterDistance = math.length(relativeClosestVector);
            double closestSurfaceDistance = math.max(0.0, closestCenterDistance - impactRadius);

            double quadraticB = 2.0 * math.dot(relativeStart, relativeVelocity);
            double quadraticC = math.dot(relativeStart, relativeStart) - impactRadius * impactRadius;
            double impactTimeSeconds = double.NaN;
            MissileCollisionReason collisionReason = MissileCollisionReason.None;

            if (quadraticC <= 0.0)
            {
                impactTimeSeconds = 0.0;
                collisionReason = MissileCollisionReason.AlreadyInsideRadius;
            }
            else if (relativeVelocityMagnitudeSquared > 0.000001)
            {
                double discriminant = quadraticB * quadraticB - 4.0 * relativeVelocityMagnitudeSquared * quadraticC;
                if (discriminant >= 0.0)
                {
                    double sqrtDiscriminant = math.sqrt(discriminant);
                    double t1 = (-quadraticB - sqrtDiscriminant) / (2.0 * relativeVelocityMagnitudeSquared);
                    double t2 = (-quadraticB + sqrtDiscriminant) / (2.0 * relativeVelocityMagnitudeSquared);
                    double best = double.NaN;
                    if (double.IsFinite(t1) && t1 >= -0.000001 && t1 <= stepSeconds + 0.000001)
                    {
                        best = t1;
                    }
                    if (double.IsFinite(t2) && t2 >= -0.000001 && t2 <= stepSeconds + 0.000001)
                    {
                        best = double.IsNaN(best) ? t2 : math.min(best, t2);
                    }
                    if (!double.IsNaN(best))
                    {
                        impactTimeSeconds = math.clamp(best, 0.0, stepSeconds);
                        collisionReason = MissileCollisionReason.RelativeSweep;
                    }
                }
            }

            bool impactOccurred = !double.IsNaN(impactTimeSeconds);
            double resolvedImpactTimeSeconds = impactOccurred ? impactTimeSeconds : closestTimeSeconds;
            double3 missileImpactPosition = missileStartPosition + missileVelocity * resolvedImpactTimeSeconds;
            double3 targetImpactPosition = targetStartPosition + targetStepVelocity * resolvedImpactTimeSeconds;

            return new MissileSweptImpact(
                impactOccurred,
                collisionReason,
                impactOccurred ? Round(impactTimeSeconds, 6) : double.NaN,
                impactOccurred ? Round(impactTimeSeconds * 1000.0, 3) : double.NaN,
                Round(closestTimeSeconds, 6),
                Round(startSurfaceDistance, 6),
                Round(closestSurfaceDistance, 6),
                RoundVector1(missileImpactPosition),
                RoundVector1(targetImpactPosition));
        }

        /// <summary>
        /// runtime.js advanceMissileMovement — one missile step: fly straight at
        /// the target's current position at max velocity, then swept-impact test.
        /// On impact the missile freezes at the (0.1 m rounded) impact position and
        /// PendingGeometryImpact/AtMs are set; the simulation resolves the hit when
        /// the sim clock passes that time. Mutates the missile entity.
        /// </summary>
        public static void AdvanceMissileMovement(SpaceEntity entity, SpaceEntity target, double deltaSeconds, double nowMs)
        {
            if (entity.PendingGeometryImpact)
            {
                entity.Position = entity.PendingGeometryImpactPosition;
                entity.TargetPoint = entity.PendingGeometryImpactPosition;
                entity.Velocity = double3.zero;
                entity.SpeedFraction = 0.0;
                return;
            }
            if (target == null)
            {
                return;
            }

            double3 previousPosition = entity.Position;
            double3 targetPosition = target.Position;
            double3 targetStepStartPosition = ResolveTargetStepStartPosition(target, deltaSeconds);
            double3 desiredDirection = EveMath.NormalizeSafe(targetPosition - previousPosition, entity.Direction);

            double stepStartMs = math.max(0.0, nowMs - math.max(0.0, deltaSeconds) * 1000.0);
            double launchAtMs = math.max(0.0, entity.LaunchedAtMs > 0 ? entity.LaunchedAtMs : stepStartMs);
            // A missile launched mid-tick must not consume the whole tick's delta.
            double activeStepStartMs = math.max(stepStartMs, launchAtMs);
            double activeDeltaSeconds = math.max(0.0, (math.max(activeStepStartMs, nowMs) - activeStepStartMs) / 1000.0);
            double remainingFlightSeconds = entity.ExpiresAtMs > 0
                ? math.max(0.0, (entity.ExpiresAtMs - activeStepStartMs) / 1000.0)
                : math.max(0.0, deltaSeconds);
            double effectiveDeltaSeconds = math.min(
                math.min(math.max(0.0, deltaSeconds), activeDeltaSeconds),
                remainingFlightSeconds);

            double desiredSpeed = math.max(0.0, entity.Stats.MaxVelocityMs);
            entity.TargetPoint = targetPosition;
            entity.FollowRange = 0.0;
            entity.SpeedFraction = desiredSpeed > 0 ? 1.0 : 0.0;
            // Near-instant homing: the live Destiny missile ball flies at its own
            // max speed straight at the target (no ship-velocity injection).
            entity.Direction = desiredSpeed > 0
                ? desiredDirection
                : EveMath.NormalizeSafe(entity.Direction, desiredDirection);
            entity.Velocity = desiredSpeed > 0 ? desiredDirection * desiredSpeed : double3.zero;
            entity.Position = previousPosition + entity.Velocity * effectiveDeltaSeconds;

            MissileSweptImpact sweptImpact = ResolveSweptImpact(
                previousPosition,
                entity.Velocity,
                targetStepStartPosition,
                targetPosition,
                math.max(1.0, target.Stats.Radius),
                effectiveDeltaSeconds);

            if (sweptImpact.ImpactOccurred)
            {
                double3 impactPosition = sweptImpact.MissileImpactPosition;
                entity.PendingGeometryImpact = true;
                entity.PendingGeometryImpactAtMs = Round(
                    math.max(stepStartMs, activeStepStartMs + sweptImpact.ImpactTimeMs),
                    3);
                entity.PendingGeometryImpactPosition = impactPosition;
                entity.Position = impactPosition;
                entity.TargetPoint = sweptImpact.TargetImpactPosition;
                entity.Velocity = double3.zero;
                entity.SpeedFraction = 0.0;
            }
        }
    }
}
