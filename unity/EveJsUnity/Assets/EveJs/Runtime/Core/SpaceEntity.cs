using System.Collections.Generic;
using Unity.Mathematics;

namespace EveJs.Movement
{
    /// <summary>
    /// One simulated object in space — the equivalent of a Destiny "ball" plus the
    /// movement-relevant fields of the runtime entity in server/src/space/runtime.js.
    /// All positions/velocities are in meters / meters-per-second, double precision,
    /// in solar-system space (NOT Unity world space — see FloatingOrigin).
    /// </summary>
    public sealed class SpaceEntity
    {
        public long Id;
        public string Name = string.Empty;
        public EntityKind Kind = EntityKind.Ship;

        /// <summary>EFFECTIVE stats used by the simulation (base + active effects).
        /// Recomputed by ModifierPipeline whenever effects change.</summary>
        public ShipMovementStats Stats = ShipMovementStats.Default;

        /// <summary>Unmodified hull stats. Effects never mutate these.</summary>
        public ShipMovementStats BaseStats = ShipMovementStats.Default;

        /// <summary>Active propulsion/web/scramble effects (see ModifierPipeline).</summary>
        public readonly List<ShipEffect> Effects = new List<ShipEffect>();

        /// <summary>Total warp scramble strength currently applied.</summary>
        public double WarpScrambleStrength => ModifierPipeline.GetWarpScrambleStrength(this);

        public bool IsWarpScrambled => WarpScrambleStrength > 0.0;

        /// <summary>Solar system this entity lives in. Entities only interact
        /// (target, orbit, follow, dock, warp-to) within the same system.</summary>
        public long SolarSystemId;

        public double3 Position;
        public double3 Velocity;

        /// <summary>Current heading (unit vector).</summary>
        public double3 Direction = new double3(1, 0, 0);

        public BallMode Mode = BallMode.Stop;

        /// <summary>Throttle, 0..1. Desired subwarp speed = maxVelocity * speedFraction.</summary>
        public double SpeedFraction;

        /// <summary>GOTO destination / warp target point. For "go direction" this is a
        /// point 1e16 m away along the commanded heading, exactly like the server.</summary>
        public double3 TargetPoint;

        /// <summary>FOLLOW / ORBIT / warp-to-entity target. 0 = none.</summary>
        public long TargetEntityId;

        /// <summary>FOLLOW: desired surface-to-surface range in meters.</summary>
        public double FollowRange;

        /// <summary>ORBIT: desired orbit range in meters (surface-to-surface, radii added on top).</summary>
        public double OrbitDistance;

        /// <summary>ORBIT: current orbital plane normal; re-seeded when degenerate.</summary>
        public double3 OrbitNormal;

        /// <summary>ORBIT: +1 or -1, flips the orbit direction.</summary>
        public int OrbitSign = 1;

        public PendingWarp PendingWarp;
        public WarpState WarpState;

        /// <summary>Set while a dock request is being serviced (runtime.js entity.pendingDock).
        /// Movement is suspended until it completes.</summary>
        public PendingDock PendingDock;

        /// <summary>Station-side geometry (only meaningful for Station/Structure kinds).</summary>
        public StationGeometry Station;

        /// <summary>Stargate destination (only meaningful for Stargate kind).</summary>
        public StargateLink Stargate;

        /// <summary>Health pools and resonances. Default = indestructible (all zero capacities).</summary>
        public DamageProfile Damage = DamageProfile.None;

        /// <summary>Current health condition ratios (runtime.js conditionState).</summary>
        public ConditionState Condition = ConditionState.Pristine;

        // --- Missile lifecycle (Kind == Missile, Mode == Follow) ---
        public double LaunchedAtMs;
        public double ExpiresAtMs;
        public bool PendingGeometryImpact;
        public double PendingGeometryImpactAtMs;
        public double3 PendingGeometryImpactPosition;

        /// <summary>Damage applied to the target when this missile's impact resolves.</summary>
        public DamageVector MissilePayload;

        /// <summary>Convenience: |velocity| in m/s.</summary>
        public double CurrentSpeed => math.length(Velocity);

        /// <summary>runtime.js getActualSpeedFraction.</summary>
        public double ActualSpeedFraction
        {
            get
            {
                double maxVelocity = math.max(Stats.MaxVelocityMs, 0.001);
                return math.clamp(CurrentSpeed / maxVelocity, 0.0, 1.0);
            }
        }

        public bool IsWarping => Mode == BallMode.Warp && WarpState != null;
        public bool IsAligningToWarp => Mode == BallMode.Warp && PendingWarp != null;

        /// <summary>
        /// runtime.js getCurrentAlignmentDirection: the heading used for turn/align
        /// checks — the velocity direction when moving meaningfully, else the nose.
        /// </summary>
        public double3 CurrentAlignmentDirection(in double3 fallbackDirection)
        {
            double3 resolvedFallback = EveMath.NormalizeSafe(
                fallbackDirection,
                EveMath.NormalizeSafe(Direction, MovementConstants.DefaultRight));
            double currentSpeed = CurrentSpeed;
            double maxVelocity = math.max(Stats.MaxVelocityMs, 0.0);
            double minimumAlignmentSpeed = math.max(0.5, maxVelocity * 0.01);
            if (currentSpeed > minimumAlignmentSpeed)
            {
                return EveMath.NormalizeSafe(Velocity, resolvedFallback);
            }
            return EveMath.NormalizeSafe(Direction, resolvedFallback);
        }

        /// <summary>runtime.js getCommandDirection: direction toward the current target point.</summary>
        public double3 CommandDirection()
        {
            double3 toTarget = TargetPoint - Position;
            return EveMath.NormalizeSafe(toTarget, EveMath.NormalizeSafe(Direction, MovementConstants.DefaultRight));
        }
    }
}
