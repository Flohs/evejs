using Unity.Mathematics;

namespace EveJs.Movement
{
    /// <summary>
    /// A warp request that is waiting for the ship to align
    /// (server/src/space/movement/warp/movementWarpState.js buildPendingWarpRequest).
    /// While pending, the ship flies GOTO-style toward the warp vector; each tick
    /// WarpMath.EvaluatePendingWarp decides whether the warp may activate.
    /// </summary>
    public sealed class PendingWarp
    {
        public double RequestedAtMs;
        public double StopDistance;
        public double TotalDistance;
        public double WarpSpeedAu;
        public double3 RawDestination;
        public double3 TargetPoint;
        public long TargetEntityId;
    }

    public enum WarpProfileType : byte
    {
        /// <summary>Reaches cruise speed (accel + cruise + decel).</summary>
        Long = 0,

        /// <summary>Too short to reach cruise; peak speed is reduced.</summary>
        Short = 1,
    }

    /// <summary>
    /// An active warp flight plan
    /// (movementWarpState.js buildWarpProfile / getWarpProgress). All motion is
    /// evaluated closed-form from elapsed time, so warp is tick-rate independent.
    /// </summary>
    public sealed class WarpState
    {
        public WarpProfileType ProfileType;
        public double StartTimeMs;
        public double DurationMs;
        public double AccelTimeMs;
        public double CruiseTimeMs;
        public double DecelTimeMs;
        public double TotalDistance;
        public double StopDistance;
        public double MaxWarpSpeedMs;
        public double CruiseWarpSpeedMs;
        public double WarpDropoutSpeedMs;
        public double AccelDistance;
        public double CruiseDistance;
        public double DecelDistance;

        /// <summary>k_accel — equals warp speed in AU/s.</summary>
        public double AccelRate;

        /// <summary>k_decel — clamp(k_accel / 3, 0.001, 2).</summary>
        public double DecelRate;

        public double3 Origin;
        public double3 RawDestination;
        public double3 TargetPoint;
        public long TargetEntityId;
    }

    /// <summary>Closed-form warp progress sample (movementWarpState.js getWarpProgress).</summary>
    public readonly struct WarpProgress
    {
        public readonly bool Complete;
        public readonly double Traveled;
        public readonly double Speed;

        public WarpProgress(bool complete, double traveled, double speed)
        {
            Complete = complete;
            Traveled = traveled;
            Speed = speed;
        }
    }

    /// <summary>Alignment gate evaluation for a pending warp
    /// (movementWarpState.js evaluatePendingWarp).</summary>
    public readonly struct PendingWarpReadiness
    {
        public readonly bool Ready;
        public readonly bool Forced;
        public readonly double Degrees;
        public readonly double ActualSpeedFraction;
        public readonly double ElapsedMs;

        public PendingWarpReadiness(bool ready, bool forced, double degrees, double actualSpeedFraction, double elapsedMs)
        {
            Ready = ready;
            Forced = forced;
            Degrees = degrees;
            ActualSpeedFraction = actualSpeedFraction;
            ElapsedMs = elapsedMs;
        }
    }
}
