using Unity.Mathematics;

namespace EveJs.Movement
{
    /// <summary>
    /// Port of runtime.js buildOfficialWarpReferenceProfile — the analytic
    /// warp-time calculator matching CCP's published warp model. Used for editor
    /// previews ("how long is a 20 AU warp in this hull?") and parity tests.
    /// </summary>
    public struct WarpReferenceProfile
    {
        public WarpProfileType ProfileType;
        public double WarpDistanceMeters;
        public double WarpSpeedAu;
        public double KAccel;
        public double KDecel;
        public double WarpDropoutSpeedMs;
        public double MaxWarpSpeedMs;
        public double AccelDistance;
        public double CruiseDistance;
        public double DecelDistance;
        public double AccelTimeMs;
        public double CruiseTimeMs;
        public double DecelTimeMs;
        public double TotalTimeMs;

        public static WarpReferenceProfile Build(
            double warpDistanceMeters,
            double warpSpeedAu,
            double maxSubwarpSpeedMs)
        {
            double totalDistance = math.max(warpDistanceMeters, 0.0);
            double resolvedWarpSpeedAu = math.max(warpSpeedAu, 0.001);
            double resolvedSubwarpSpeedMs = math.max(
                math.min(maxSubwarpSpeedMs / 2.0, MovementConstants.WarpDropoutSpeedMaxMs),
                1.0);
            double kAccel = resolvedWarpSpeedAu;
            double kDecel = math.min(resolvedWarpSpeedAu / 3.0, 2.0);

            double maxWarpSpeedMs = resolvedWarpSpeedAu * MovementConstants.OneAuInMeters;
            double accelDistance = maxWarpSpeedMs / kAccel;
            double decelDistance = maxWarpSpeedMs / kDecel;
            double minimumDistance = accelDistance + decelDistance;
            double cruiseDistance = math.max(totalDistance - minimumDistance, 0.0);
            double cruiseTimeSeconds = 0.0;
            WarpProfileType profileType = WarpProfileType.Long;

            if (minimumDistance > totalDistance)
            {
                profileType = WarpProfileType.Short;
                maxWarpSpeedMs = totalDistance * kAccel * kDecel / math.max(kAccel + kDecel, 0.001);
                accelDistance = maxWarpSpeedMs / kAccel;
                decelDistance = maxWarpSpeedMs / kDecel;
                cruiseDistance = 0.0;
            }
            else
            {
                cruiseTimeSeconds = cruiseDistance / maxWarpSpeedMs;
            }

            double accelTimeSeconds = math.log(math.max(maxWarpSpeedMs / kAccel, 1.0)) / kAccel;
            double decelTimeSeconds = math.log(math.max(maxWarpSpeedMs / resolvedSubwarpSpeedMs, 1.0)) / kDecel;

            return new WarpReferenceProfile
            {
                ProfileType = profileType,
                WarpDistanceMeters = totalDistance,
                WarpSpeedAu = resolvedWarpSpeedAu,
                KAccel = kAccel,
                KDecel = kDecel,
                WarpDropoutSpeedMs = resolvedSubwarpSpeedMs,
                MaxWarpSpeedMs = maxWarpSpeedMs,
                AccelDistance = accelDistance,
                CruiseDistance = cruiseDistance,
                DecelDistance = decelDistance,
                AccelTimeMs = accelTimeSeconds * 1000.0,
                CruiseTimeMs = cruiseTimeSeconds * 1000.0,
                DecelTimeMs = decelTimeSeconds * 1000.0,
                TotalTimeMs = (accelTimeSeconds + cruiseTimeSeconds + decelTimeSeconds) * 1000.0,
            };
        }
    }
}
