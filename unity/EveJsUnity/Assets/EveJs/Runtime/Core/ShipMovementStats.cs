using System;
using Unity.Mathematics;

namespace EveJs.Movement
{
    /// <summary>
    /// The dogma-derived attributes that fully determine how a hull moves.
    /// Mirrors what server/src/space/runtime.js buildShipEntityCore reads from
    /// the type database (mass, agility, maxVelocity, warpSpeedMultiplier, radius).
    /// </summary>
    [Serializable]
    public struct ShipMovementStats
    {
        /// <summary>Hull mass in kg (dogma "mass").</summary>
        public double MassKg;

        /// <summary>Inertia modifier (dogma "agility"). Dimensionless.</summary>
        public double InertiaModifier;

        /// <summary>Maximum subwarp velocity in m/s (dogma "maxVelocity").</summary>
        public double MaxVelocityMs;

        /// <summary>Warp speed in AU/s (dogma "warpSpeedMultiplier"). EVE default is 3.</summary>
        public double WarpSpeedAu;

        /// <summary>Ball (collision/interaction) radius in meters.</summary>
        public double Radius;

        /// <summary>Signature radius in meters (targeting; not used by movement itself).</summary>
        public double SignatureRadius;

        /// <summary>
        /// Velocity response time constant tau in seconds:
        /// tau = mass * inertiaModifier / 1e6 (runtime.js deriveOfficialTauSeconds).
        /// </summary>
        public double TauSeconds
        {
            get
            {
                double tau = MassKg * InertiaModifier / 1_000_000.0;
                return tau > 0.0 ? tau : 0.0;
            }
        }

        /// <summary>
        /// Align time in seconds: ln(4) * mass * inertia / 1e6
        /// (runtime.js calculateAlignTimeSecondsFromMassInertia). Falls back to 3 s
        /// when mass/inertia are not set, matching buildShipEntityCore.
        /// </summary>
        public double AlignTimeSeconds
        {
            get
            {
                if (MassKg > 0.0 && InertiaModifier > 0.0)
                {
                    return MovementConstants.DestinyAlignLogDenominator * MassKg * InertiaModifier / 1_000_000.0;
                }
                return 3.0;
            }
        }

        /// <summary>
        /// Agility response seconds used by the integrator
        /// (runtime.js deriveAgilitySeconds, official-tau branch).
        /// </summary>
        public double AgilitySeconds
        {
            get
            {
                double tau = TauSeconds;
                if (tau > 0.0)
                {
                    return math.max(tau, MovementConstants.MinAgilitySeconds);
                }
                return 1.0;
            }
        }

        /// <summary>Top warp speed in m/s (warp AU/s * 1 AU).</summary>
        public double TopWarpSpeedMs => math.max(WarpSpeedAu * MovementConstants.OneAuInMeters, 10_000.0);

        /// <summary>Speed below which the ship drops out of warp, in m/s
        /// (movementWarpState.js getWarpDropoutSpeedMs).</summary>
        public double WarpDropoutSpeedMs =>
            math.max(math.min(MaxVelocityMs / 2.0, MovementConstants.WarpDropoutSpeedMaxMs), 1.0);

        public static ShipMovementStats Default => new ShipMovementStats
        {
            MassKg = 1_000_000.0,
            InertiaModifier = 1.0,
            MaxVelocityMs = 200.0,
            WarpSpeedAu = 3.0,
            Radius = 40.0,
            SignatureRadius = 40.0,
        };
    }
}
