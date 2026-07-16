using Unity.Mathematics;

namespace EveJs.Movement
{
    /// <summary>
    /// Per-mode steering behaviors (runtime.js advanceGotoMovement /
    /// advanceFollowMovement / advanceOrbitMovement), exposed as pure functions so
    /// they can be exercised and parity-tested exactly like the server code.
    /// </summary>
    public static class MovementSteering
    {
        public static void StopEntity(SpaceEntity entity)
        {
            entity.Mode = BallMode.Stop;
            entity.SpeedFraction = 0.0;
            entity.Velocity = double3.zero;
            entity.TargetPoint = entity.Position;
        }

        /// <summary>runtime.js advanceGotoMovement.</summary>
        public static void AdvanceGoto(SpaceEntity entity, double deltaSeconds)
        {
            double3 desiredDirection = entity.CommandDirection();
            double desiredSpeed = entity.Stats.MaxVelocityMs
                * math.clamp(entity.SpeedFraction, 0.0, MovementConstants.MaxSubwarpSpeedFraction);
            MovementIntegrator.ApplyDesiredVelocity(entity, desiredDirection, desiredSpeed, deltaSeconds);
        }

        /// <summary>runtime.js advanceFollowMovement (approach / keep-at-range).</summary>
        public static void AdvanceFollow(SpaceEntity entity, SpaceEntity target, double deltaSeconds)
        {
            if (target == null)
            {
                StopEntity(entity);
                return;
            }

            double3 targetPoint = target.Position;
            double3 separation = targetPoint - entity.Position;
            double currentDistance = math.length(separation);
            double desiredRange = math.max(
                0.0,
                entity.FollowRange + entity.Stats.Radius + math.max(0.0, target.Stats.Radius));
            double gap = currentDistance - desiredRange;
            double targetSpeed = math.length(target.Velocity);
            double3 towardTarget = EveMath.NormalizeSafe(separation, entity.Direction);
            double3 desiredDirection = gap > 50.0
                ? towardTarget
                : EveMath.NormalizeSafe(target.Velocity, towardTarget);
            double maxVelocity = entity.Stats.MaxVelocityMs;
            double desiredSpeed = gap > 50.0
                ? math.min(maxVelocity, math.max(targetSpeed, math.max(gap * 0.5, maxVelocity * 0.25)))
                : math.min(maxVelocity, targetSpeed);

            entity.TargetPoint = targetPoint;
            MovementIntegrator.ApplyDesiredVelocity(entity, desiredDirection, desiredSpeed, deltaSeconds);
        }

        /// <summary>runtime.js advanceOrbitMovement — tangent flight with a clamped
        /// radial correction toward the desired orbit distance.</summary>
        public static void AdvanceOrbit(SpaceEntity entity, SpaceEntity target, double deltaSeconds)
        {
            if (target == null)
            {
                StopEntity(entity);
                return;
            }

            double3 radialVector = entity.Position - target.Position;
            double3 radialDirection = EveMath.NormalizeSafe(radialVector, EveMath.Perpendicular(entity.Direction));
            double3 orbitNormal = EveMath.NormalizeSafe(entity.OrbitNormal, EveMath.Perpendicular(radialDirection));
            if (math.abs(math.dot(orbitNormal, radialDirection)) > 0.95)
            {
                orbitNormal = EveMath.Perpendicular(radialDirection);
            }

            double3 tangentDirection = EveMath.NormalizeSafe(
                math.cross(orbitNormal, radialDirection) * (entity.OrbitSign >= 0 ? 1.0 : -1.0),
                entity.Direction);
            double currentDistance = math.length(radialVector);
            double desiredDistance = math.max(
                entity.OrbitDistance + entity.Stats.Radius + math.max(0.0, target.Stats.Radius),
                entity.Stats.Radius + math.max(0.0, target.Stats.Radius) + 500.0);
            double radialError = currentDistance - desiredDistance;
            double3 correction = radialDirection
                * math.clamp(-radialError / math.max(desiredDistance, 1.0), -0.75, 0.75);
            double3 desiredDirection = EveMath.NormalizeSafe(tangentDirection + correction, tangentDirection);
            double maxVelocity = entity.Stats.MaxVelocityMs;
            double desiredSpeed = math.clamp(
                math.max(maxVelocity * 0.35, math.abs(radialError) * 0.5),
                0.0,
                maxVelocity);

            entity.OrbitNormal = orbitNormal;
            entity.TargetPoint = target.Position + radialDirection * desiredDistance;
            MovementIntegrator.ApplyDesiredVelocity(entity, desiredDirection, desiredSpeed, deltaSeconds);
        }
    }
}
