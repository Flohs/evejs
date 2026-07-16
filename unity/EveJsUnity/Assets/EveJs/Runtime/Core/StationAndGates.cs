using Unity.Mathematics;

namespace EveJs.Movement
{
    /// <summary>A dock request being serviced (runtime.js acceptDocking → entity.pendingDock).</summary>
    public sealed class PendingDock
    {
        public long StationId;
        public double AcceptedAtMs;
        public double CompleteAtMs;
    }

    /// <summary>
    /// Station-side docking geometry, the movement-relevant subset of what
    /// runtime.js reads from station rows (undockPosition / undockDirection).
    /// </summary>
    public sealed class StationGeometry
    {
        /// <summary>Where undocking ships appear. When default (zero), the simulation
        /// derives it: station position + undockDirection * (radius + 8000 m).</summary>
        public double3 UndockPosition;

        /// <summary>Direction undocking ships are expelled along (unit vector).</summary>
        public double3 UndockDirection = new double3(1, 0, 0);

        public bool HasExplicitUndockPosition;
    }

    /// <summary>Where a stargate leads (stargate slim item jumps row).</summary>
    public sealed class StargateLink
    {
        public long DestinationSolarSystemId;

        /// <summary>Entity id of the destination gate (preferred; gives exact arrival geometry).</summary>
        public long DestinationGateId;

        /// <summary>Fallback arrival point when no destination gate entity exists.</summary>
        public double3 DestinationPosition;
    }

    /// <summary>Docking-related constants from runtime.js.</summary>
    public static class DockingConstants
    {
        /// <summary>STATION_DOCK_ACCEPT_DELAY_MS.</summary>
        public const double DockAcceptDelayMs = 4000.0;

        /// <summary>DEFAULT_STATION_DOCKING_RADIUS — max surface distance to accept docking.</summary>
        public const double StationDockingRadius = 2500.0;

        /// <summary>DEFAULT_STATION_INTERACTION_RADIUS fallback when a station has no radius.</summary>
        public const double DefaultStationInteractionRadius = 1000.0;

        /// <summary>DEFAULT_STATION_UNDOCK_DISTANCE.</summary>
        public const double DefaultStationUndockDistance = 8000.0;

        /// <summary>MAX_STARGATE_JUMP_DISTANCE_METERS.</summary>
        public const double MaxStargateJumpDistance = 2500.0;
    }
}
