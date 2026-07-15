using Unity.Mathematics;

namespace EveJs.Movement
{
    /// <summary>
    /// The EVE warp model, ported from
    /// server/src/space/movement/warp/movementWarpState.js.
    ///
    /// A warp is a three-phase, closed-form flight plan along a straight line:
    ///   accel:  v(t) = k_a * e^(k_a * t), capped at cruise speed, k_a = warpSpeed AU/s
    ///   cruise: v = warpSpeed * 1 AU/s
    ///   decel:  v(t) = v_max * e^(-k_d * t), k_d = clamp(k_a / 3, 0.001, 2),
    ///           down to the dropout speed min(maxVelocity / 2, 100 m/s)
    /// Warps too short to reach cruise get a reduced peak speed
    /// (v_peak = d * k_a * k_d / (k_a + k_d)).
    /// </summary>
    public static class WarpMath
    {
        /// <summary>k_accel (movementWarpState.js getWarpAccelRate).</summary>
        public static double GetWarpAccelRate(double warpSpeedAu)
        {
            return math.max(warpSpeedAu, 0.001);
        }

        /// <summary>k_decel (movementWarpState.js getWarpDecelRate).</summary>
        public static double GetWarpDecelRate(double warpSpeedAu)
        {
            return math.clamp(GetWarpAccelRate(warpSpeedAu) / 3.0, 0.001, MovementConstants.WarpDecelRateMax);
        }

        /// <summary>movementWarpState.js getWarpCompletionDistance.</summary>
        public static double GetWarpCompletionDistance(WarpState warpState)
        {
            double stopDistance = math.max(warpState?.StopDistance ?? 0.0, 0.0);
            return math.clamp(
                stopDistance * MovementConstants.WarpCompletionDistanceRatio,
                MovementConstants.WarpCompletionDistanceMinMeters,
                MovementConstants.WarpCompletionDistanceMaxMeters);
        }

        /// <summary>
        /// movementWarpState.js buildWarpProfile — plan a warp from the entity's
        /// current position to <paramref name="rawDestination"/>, stopping
        /// <paramref name="stopDistance"/> meters short. Returns null when the
        /// travel distance is below the 150 km warp minimum.
        /// </summary>
        public static WarpState BuildWarpProfile(
            SpaceEntity entity,
            in double3 rawDestination,
            double stopDistance,
            double warpSpeedAu,
            double nowMs,
            long targetEntityId = 0,
            double decelGraceMs = MovementConstants.DefaultWarpNativeDecelGraceMs)
        {
            stopDistance = math.max(0.0, stopDistance);
            double3 travelVector = rawDestination - entity.Position;
            double3 direction = EveMath.NormalizeSafe(travelVector, entity.Direction);
            double3 targetPoint = rawDestination - direction * stopDistance;
            double totalDistance = math.distance(entity.Position, targetPoint);
            if (totalDistance < MovementConstants.MinWarpDistanceMeters)
            {
                return null;
            }

            double resolvedWarpSpeedAu = warpSpeedAu > 0.0 ? warpSpeedAu : entity.Stats.WarpSpeedAu;
            double cruiseWarpSpeedMs = math.max(resolvedWarpSpeedAu * MovementConstants.OneAuInMeters, 10_000.0);
            double accelRate = GetWarpAccelRate(resolvedWarpSpeedAu);
            double decelRate = GetWarpDecelRate(resolvedWarpSpeedAu);
            double warpDropoutSpeedMs = entity.Stats.WarpDropoutSpeedMs;

            WarpProfileType profileType = WarpProfileType.Long;
            double accelDistance;
            double cruiseDistance = 0.0;
            double decelDistance;
            double accelTimeMs;
            double cruiseTimeMs = 0.0;
            double decelTimeMs;
            double maxWarpSpeedMs = cruiseWarpSpeedMs;
            double accelDistanceAtCruise = math.max(cruiseWarpSpeedMs / accelRate, 0.0);
            double decelDistanceAtCruise = math.max(cruiseWarpSpeedMs / decelRate, 0.0);
            double shortWarpDistanceThreshold = accelDistanceAtCruise + decelDistanceAtCruise;

            if (totalDistance < shortWarpDistanceThreshold)
            {
                profileType = WarpProfileType.Short;
                maxWarpSpeedMs = totalDistance * accelRate * decelRate / math.max(accelRate + decelRate, 0.001);
                accelDistance = math.max(maxWarpSpeedMs / accelRate, 0.0);
                decelDistance = math.max(maxWarpSpeedMs / decelRate, 0.0);
                accelTimeMs = math.log(math.max(maxWarpSpeedMs / accelRate, 1.0)) / accelRate * 1000.0;
                decelTimeMs = math.log(math.max(maxWarpSpeedMs / warpDropoutSpeedMs, 1.0)) / decelRate * 1000.0;
            }
            else
            {
                accelDistance = accelDistanceAtCruise;
                decelDistance = decelDistanceAtCruise;
                accelTimeMs = math.log(math.max(cruiseWarpSpeedMs / accelRate, 1.0)) / accelRate * 1000.0;
                decelTimeMs = math.log(math.max(cruiseWarpSpeedMs / warpDropoutSpeedMs, 1.0)) / decelRate * 1000.0;
                cruiseDistance = math.max(totalDistance - accelDistance - decelDistance, 0.0);
                cruiseTimeMs = cruiseDistance / cruiseWarpSpeedMs * 1000.0;
            }

            return new WarpState
            {
                ProfileType = profileType,
                StartTimeMs = nowMs,
                DurationMs = accelTimeMs + cruiseTimeMs + decelTimeMs + math.max(decelGraceMs, 0.0),
                AccelTimeMs = accelTimeMs,
                CruiseTimeMs = cruiseTimeMs,
                DecelTimeMs = decelTimeMs,
                TotalDistance = totalDistance,
                StopDistance = stopDistance,
                MaxWarpSpeedMs = maxWarpSpeedMs,
                CruiseWarpSpeedMs = cruiseWarpSpeedMs,
                WarpDropoutSpeedMs = warpDropoutSpeedMs,
                AccelDistance = accelDistance,
                CruiseDistance = cruiseDistance,
                DecelDistance = decelDistance,
                AccelRate = accelRate,
                DecelRate = decelRate,
                Origin = entity.Position,
                RawDestination = rawDestination,
                TargetPoint = targetPoint,
                TargetEntityId = targetEntityId,
            };
        }

        /// <summary>
        /// movementWarpState.js buildPendingWarpRequest — validate and stage a warp
        /// that will activate once the ship is aligned. Null when below 150 km.
        /// </summary>
        public static PendingWarp BuildPendingWarpRequest(
            SpaceEntity entity,
            in double3 rawDestination,
            double stopDistance,
            double warpSpeedAu,
            double nowMs,
            long targetEntityId = 0)
        {
            stopDistance = math.max(0.0, stopDistance);
            double3 travelVector = rawDestination - entity.Position;
            double3 direction = EveMath.NormalizeSafe(travelVector, entity.Direction);
            double3 targetPoint = rawDestination - direction * stopDistance;
            double totalDistance = math.distance(entity.Position, targetPoint);
            if (totalDistance < MovementConstants.MinWarpDistanceMeters)
            {
                return null;
            }

            return new PendingWarp
            {
                RequestedAtMs = nowMs,
                StopDistance = stopDistance,
                TotalDistance = totalDistance,
                WarpSpeedAu = warpSpeedAu > 0.0 ? warpSpeedAu : entity.Stats.WarpSpeedAu,
                RawDestination = rawDestination,
                TargetPoint = targetPoint,
                TargetEntityId = targetEntityId,
            };
        }

        /// <summary>
        /// movementWarpState.js evaluatePendingWarp — the "align to warp" gate:
        /// ready when within 6 degrees of the warp vector AND at >= 74.9% max speed,
        /// or forced once alignTime + 300 ms have elapsed since the request.
        /// </summary>
        public static PendingWarpReadiness EvaluatePendingWarp(SpaceEntity entity, PendingWarp pendingWarp, double nowMs)
        {
            double3 desiredDirection = EveMath.NormalizeSafe(
                pendingWarp.TargetPoint - entity.Position,
                entity.Direction);
            double3 alignmentDirection = entity.CurrentAlignmentDirection(desiredDirection);
            TurnMetrics turnMetrics = EveMath.GetTurnMetrics(alignmentDirection, desiredDirection);
            double degrees = turnMetrics.Degrees;
            double actualSpeedFraction = entity.ActualSpeedFraction;
            double alignTimeMs = math.max(1000.0, entity.Stats.AlignTimeSeconds * 1000.0);
            double elapsedMs = math.max(0.0, nowMs - pendingWarp.RequestedAtMs);
            bool forced = elapsedMs >= alignTimeMs + MovementConstants.PendingWarpForceSlackMs;
            bool ready =
                (double.IsFinite(degrees)
                    && degrees <= MovementConstants.WarpAlignmentRadians * (180.0 / math.PI_DBL)
                    && actualSpeedFraction >= MovementConstants.WarpEntrySpeedFraction)
                || forced;
            return new PendingWarpReadiness(ready, forced, degrees, actualSpeedFraction, elapsedMs);
        }

        /// <summary>
        /// movementWarpState.js getPilotWarpActivationVelocity — carry the align
        /// speed into the warp vector at activation (zeroed when nearly at rest).
        /// </summary>
        public static double3 GetWarpActivationVelocity(SpaceEntity entity, WarpState warpState)
        {
            if (warpState == null)
            {
                return double3.zero;
            }

            double3 direction = EveMath.NormalizeSafe(warpState.TargetPoint - entity.Position, entity.Direction);
            double activationSpeed = math.length(entity.Velocity);
            if (activationSpeed <= 0.5)
            {
                return double3.zero;
            }
            return direction * activationSpeed;
        }

        /// <summary>
        /// movementWarpState.js activatePendingWarp — promote a pending warp into an
        /// active warp state and point the entity down the warp vector.
        /// </summary>
        public static WarpState ActivatePendingWarp(
            SpaceEntity entity,
            PendingWarp pendingWarp,
            double nowMs,
            double decelGraceMs = MovementConstants.DefaultWarpNativeDecelGraceMs)
        {
            WarpState warpState = BuildWarpProfile(
                entity,
                pendingWarp.RawDestination,
                pendingWarp.StopDistance,
                pendingWarp.WarpSpeedAu,
                nowMs,
                pendingWarp.TargetEntityId,
                decelGraceMs);
            if (warpState == null)
            {
                return null;
            }

            entity.Mode = BallMode.Warp;
            entity.SpeedFraction = 1.0;
            entity.Direction = EveMath.NormalizeSafe(warpState.TargetPoint - entity.Position, entity.Direction);
            entity.TargetPoint = warpState.TargetPoint;
            entity.TargetEntityId = warpState.TargetEntityId;
            entity.WarpState = warpState;
            entity.PendingWarp = null;
            entity.Velocity = GetWarpActivationVelocity(entity, warpState);
            return warpState;
        }

        /// <summary>
        /// movementWarpState.js getWarpProgress — closed-form position/speed along
        /// the warp at a given time. Distances in meters, speed in m/s.
        /// </summary>
        public static WarpProgress GetWarpProgress(WarpState warpState, double nowMs)
        {
            double elapsedMs = math.max(0.0, nowMs - warpState.StartTimeMs);
            double accelMs = warpState.AccelTimeMs;
            double cruiseMs = warpState.CruiseTimeMs;
            double decelMs = warpState.DecelTimeMs;
            double accelRate = math.max(warpState.AccelRate, 0.001);
            double decelRate = math.max(warpState.DecelRate, 0.001);
            double maxWarpSpeedMs = math.max(warpState.MaxWarpSpeedMs, 0.0);
            double warpDropoutSpeedMs = math.max(
                math.min(warpState.WarpDropoutSpeedMs, maxWarpSpeedMs > 0.0 ? maxWarpSpeedMs : 1.0),
                1.0);
            double accelDistance = math.max(warpState.AccelDistance, 0.0);
            double cruiseDistance = math.max(warpState.CruiseDistance, 0.0);
            double decelDistance = math.max(warpState.DecelDistance, 0.0);
            double cruiseWarpSpeedMs = math.max(warpState.CruiseWarpSpeedMs, 0.0);
            double decelSeconds = math.max(decelMs / 1000.0, 0.0);
            double decelStartMs = accelMs + cruiseMs;

            if (elapsedMs >= warpState.DurationMs)
            {
                return new WarpProgress(true, warpState.TotalDistance, 0.0);
            }

            if (elapsedMs < accelMs)
            {
                double seconds = elapsedMs / 1000.0;
                double speed = math.min(maxWarpSpeedMs, accelRate * math.exp(accelRate * seconds));
                return new WarpProgress(
                    false,
                    math.min(accelDistance, math.max(speed / accelRate, 0.0)),
                    speed);
            }

            if (elapsedMs < accelMs + cruiseMs)
            {
                double seconds = (elapsedMs - accelMs) / 1000.0;
                return new WarpProgress(
                    false,
                    accelDistance + cruiseWarpSpeedMs * seconds,
                    cruiseWarpSpeedMs);
            }

            double decelElapsedSeconds = math.min((elapsedMs - decelStartMs) / 1000.0, decelSeconds);
            double decelSpeed = math.max(warpDropoutSpeedMs, maxWarpSpeedMs * math.exp(-decelRate * decelElapsedSeconds));
            double traveled = accelDistance
                + cruiseDistance
                + math.min(decelDistance, math.max((maxWarpSpeedMs - decelSpeed) / decelRate, 0.0));

            double remainingDistance = math.max(warpState.TotalDistance - traveled, 0.0);
            if (remainingDistance <= GetWarpCompletionDistance(warpState))
            {
                return new WarpProgress(true, warpState.TotalDistance, 0.0);
            }
            return new WarpProgress(false, traveled, decelSpeed);
        }

        /// <summary>
        /// movementWarpState.js getWarpStopDistanceForTarget — how far short of a
        /// target a warp lands, by target kind.
        /// </summary>
        public static double GetWarpStopDistanceForTarget(
            SpaceEntity ship,
            EntityKind targetKind,
            double targetRadius,
            double minimumRange = 0.0)
        {
            targetRadius = math.max(0.0, targetRadius);
            double desiredRange = math.max(0.0, minimumRange);
            double shipRadiusPad = ship.Stats.Radius * 2.0;

            switch (targetKind)
            {
                case EntityKind.Planet:
                case EntityKind.Moon:
                    return math.max(targetRadius + 1_000_000.0, desiredRange) + shipRadiusPad;
                case EntityKind.Sun:
                    return math.max(targetRadius + 5_000_000.0, desiredRange) + shipRadiusPad;
                case EntityKind.Station:
                    return targetRadius + desiredRange + shipRadiusPad;
                case EntityKind.Stargate:
                    return math.max(math.max(2_500.0, targetRadius * 0.3), desiredRange) + shipRadiusPad;
                case EntityKind.AsteroidBelt:
                    return math.max(2_500.0, desiredRange) + shipRadiusPad;
                default:
                    return math.max(math.max(1_000.0, targetRadius), desiredRange) + shipRadiusPad;
            }
        }
    }
}
