using System;
using Unity.Mathematics;

namespace EveJs.Movement
{
    /// <summary>
    /// Movement/physics constants ported from server/src/space/runtime.js and
    /// server/src/space/movement/. Values marked [retail-client] were tuned in the
    /// emulator to cooperate with the retail EVE client's own local solver; in
    /// Unity we own the client, so those are exposed as mutable settings on
    /// <see cref="SpaceSimulation"/> instead where noted.
    /// </summary>
    public static class MovementConstants
    {
        public const double OneAuInMeters = 149_597_870_700.0;

        /// <summary>Server simulation tick (runtime.js RUNTIME_TICK_INTERVAL_MS).</summary>
        public const double RuntimeTickIntervalMs = 100.0;

        /// <summary>EVE Destiny stamp cadence (1 Hz), kept for reference.</summary>
        public const double DestinyStampIntervalMs = 1000.0;

        /// <summary>Minimum distance for a warp to be allowed (150 km).</summary>
        public const double MinWarpDistanceMeters = 150_000.0;

        /// <summary>Throttle ceiling for subwarp flight.</summary>
        public const double MaxSubwarpSpeedFraction = 1.0;

        /// <summary>Heading is snapped to target once within this angle (4 degrees).</summary>
        public const double TurnAlignmentRadians = 4.0 * (math.PI_DBL / 180.0);

        /// <summary>Warp entry requires alignment within this angle (6 degrees).</summary>
        public const double WarpAlignmentRadians = 6.0 * (math.PI_DBL / 180.0);

        /// <summary>Warp entry requires at least this fraction of max velocity (74.9%).</summary>
        public const double WarpEntrySpeedFraction = 0.749;

        /// <summary>Upper bound for the warp deceleration rate k_decel = min(warpSpeed/3, this).</summary>
        public const double WarpDecelRateMax = 2.0;

        /// <summary>Warp dropout speed cap in m/s: dropout = min(maxVelocity / 2, this).</summary>
        public const double WarpDropoutSpeedMaxMs = 100.0;

        /// <summary>
        /// [retail-client] Distance-based warp completion in the emulator is effectively
        /// disabled (1 m) because the retail client's native solver owns the decel.
        /// Kept faithful here; standalone completion is driven by the profile duration.
        /// </summary>
        public const double WarpCompletionDistanceRatio = 0.0;
        public const double WarpCompletionDistanceMinMeters = 1.0;
        public const double WarpCompletionDistanceMaxMeters = 1.0;

        /// <summary>
        /// [retail-client] Extra grace the emulator appends to the warp duration so the
        /// retail client's DLL solver can finish its decel (5000 ms there). Standalone
        /// simulation does not need it — see SpaceSimulation.WarpDecelGraceMs (default 0).
        /// </summary>
        public const double DefaultWarpNativeDecelGraceMs = 0.0;

        /// <summary>Forced warp activation slack after align time has elapsed (ms).</summary>
        public const double PendingWarpForceSlackMs = 300.0;

        /// <summary>ln(4): align-time constant. alignTime = ln(4) * mass * inertia / 1e6.</summary>
        public static readonly double DestinyAlignLogDenominator = Math.Log(4.0);

        /// <summary>ln(10000): acceleration-time constant used by the agility fallback.</summary>
        public static readonly double DestinyAccelLogDenominator = Math.Log(10_000.0);

        /// <summary>Minimum agility response time in seconds.</summary>
        public const double MinAgilitySeconds = 0.05;

        /// <summary>Random scatter radius applied around warp destinations in EVE (kept for reference).</summary>
        public const double WarpExitVarianceRadiusMeters = 2_500.0;

        /// <summary>Default axes (runtime.js DEFAULT_RIGHT / DEFAULT_UP).</summary>
        public static readonly double3 DefaultRight = new double3(1, 0, 0);
        public static readonly double3 DefaultUp = new double3(0, 1, 0);
    }
}
