using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace EveJs.Movement
{
    /// <summary>
    /// The space simulation world — the Unity-side equivalent of the movement
    /// portion of server/src/space/runtime.js SolarSystemScene.tick().
    ///
    /// Engine-agnostic and deterministic: time is an explicit millisecond clock
    /// advanced by <see cref="Tick"/>, never wall time. Positions are double3
    /// meters in solar-system space. Intended cadence is 100 ms per tick (like the
    /// server), with rendering interpolated between ticks.
    /// </summary>
    public sealed class SpaceSimulation
    {
        private readonly Dictionary<long, SpaceEntity> _entitiesById = new Dictionary<long, SpaceEntity>();
        private readonly List<SpaceEntity> _entities = new List<SpaceEntity>();
        private long _nextEntityId = 1;

        /// <summary>Simulation clock in milliseconds. Starts at 0.</summary>
        public double NowMs { get; private set; }

        /// <summary>
        /// Extra grace appended to warp durations. The JS emulator used 5000 ms to
        /// wait for the retail client's native solver; standalone simulation wants 0.
        /// </summary>
        public double WarpDecelGraceMs { get; set; } = MovementConstants.DefaultWarpNativeDecelGraceMs;

        public event Action<SpaceEntity> EntityAdded;
        public event Action<SpaceEntity> EntityRemoved;
        public event Action<SpaceEntity, WarpState> WarpActivated;
        public event Action<SpaceEntity, WarpState> WarpCompleted;

        /// <summary>Ship finished the 4 s dock sequence and left space (entity is removed).</summary>
        public event Action<SpaceEntity, long> DockCompleted;

        /// <summary>Ship jumped through a stargate into another solar system.</summary>
        public event Action<SpaceEntity, SpaceEntity> StargateJumped;

        /// <summary>Missile geometry impact resolved (missile, target-or-null). Missile is removed after.</summary>
        public event Action<SpaceEntity, SpaceEntity> MissileImpacted;

        /// <summary>Missile flew past its flight time without hitting. Removed after.</summary>
        public event Action<SpaceEntity> MissileExpired;

        /// <summary>Structure reached zero through ApplyDamage. Entity is removed after.</summary>
        public event Action<SpaceEntity, DamageResult> EntityDestroyed;

        public IReadOnlyList<SpaceEntity> Entities => _entities;

        private readonly List<SpaceEntity> _pendingRemovals = new List<SpaceEntity>();
        private readonly List<NpcPilot> _pilots = new List<NpcPilot>();

        public IReadOnlyList<NpcPilot> Pilots => _pilots;

        /// <summary>Attach an NPC pilot; it is updated at the start of every tick
        /// and removed automatically when its ship no longer exists.</summary>
        public void AddPilot(NpcPilot pilot)
        {
            if (pilot != null && !_pilots.Contains(pilot))
            {
                _pilots.Add(pilot);
            }
        }

        public bool RemovePilot(NpcPilot pilot)
        {
            return _pilots.Remove(pilot);
        }

        /// <summary>True when the entity is flown by a registered NPC pilot.</summary>
        public bool IsNpcControlled(long entityId)
        {
            for (int i = 0; i < _pilots.Count; i++)
            {
                if (_pilots[i].EntityId == entityId)
                {
                    return true;
                }
            }
            return false;
        }

        public SpaceEntity GetEntityById(long id)
        {
            return _entitiesById.TryGetValue(id, out SpaceEntity entity) ? entity : null;
        }

        public SpaceEntity AddEntity(
            EntityKind kind,
            in ShipMovementStats stats,
            in double3 position,
            string name = "",
            long preferredId = 0,
            long solarSystemId = 0)
        {
            long id = preferredId > 0 ? preferredId : _nextEntityId;
            if (_entitiesById.ContainsKey(id))
            {
                throw new InvalidOperationException($"Entity id {id} already exists.");
            }
            _nextEntityId = math.max(_nextEntityId, id + 1);

            var entity = new SpaceEntity
            {
                Id = id,
                Name = name ?? string.Empty,
                Kind = kind,
                Stats = stats,
                Position = position,
                Direction = MovementConstants.DefaultRight,
                TargetPoint = position,
                OrbitNormal = EveMath.Perpendicular(MovementConstants.DefaultRight),
                SolarSystemId = solarSystemId,
                BaseStats = stats,
            };
            _entitiesById.Add(id, entity);
            _entities.Add(entity);
            EntityAdded?.Invoke(entity);
            return entity;
        }

        public bool RemoveEntity(long id)
        {
            if (!_entitiesById.TryGetValue(id, out SpaceEntity entity))
            {
                return false;
            }
            _entitiesById.Remove(id);
            _entities.Remove(entity);
            EntityRemoved?.Invoke(entity);
            return true;
        }

        /// <summary>
        /// Advance the world by <paramref name="deltaMs"/> (typically 100).
        /// Mirrors the movement portion of the server tick: advance every entity,
        /// then evaluate pending warps for activation.
        /// </summary>
        public void Tick(double deltaMs)
        {
            deltaMs = math.max(deltaMs, 0.0);
            NowMs += deltaMs;
            double deltaSeconds = deltaMs / 1000.0;

            for (int i = _pilots.Count - 1; i >= 0; i--)
            {
                NpcPilot pilot = _pilots[i];
                pilot.Update(this);
                if (!pilot.IsActive)
                {
                    _pilots.RemoveAt(i);
                }
            }

            for (int i = 0; i < _entities.Count; i++)
            {
                SpaceEntity entity = _entities[i];

                DamageModel.TickPassiveShieldRecharge(entity, deltaSeconds);

                // Docking suspends movement; complete after the 4 s accept delay
                // (runtime.js: `if (entity.pendingDock) { ... continue; }`).
                if (entity.PendingDock != null)
                {
                    if (NowMs >= entity.PendingDock.CompleteAtMs)
                    {
                        long stationId = entity.PendingDock.StationId;
                        entity.PendingDock = null;
                        _pendingRemovals.Add(entity);
                        DockCompleted?.Invoke(entity, stationId);
                    }
                    continue;
                }

                AdvanceMovement(entity, deltaSeconds, NowMs);

                if (entity.Kind == EntityKind.Missile)
                {
                    ResolveMissileLifecycle(entity);
                    continue;
                }

                if (entity.PendingWarp != null)
                {
                    PendingWarpReadiness readiness = WarpMath.EvaluatePendingWarp(entity, entity.PendingWarp, NowMs);
                    if (readiness.Ready)
                    {
                        WarpState warpState = WarpMath.ActivatePendingWarp(
                            entity, entity.PendingWarp, NowMs, WarpDecelGraceMs);
                        if (warpState != null)
                        {
                            WarpActivated?.Invoke(entity, warpState);
                        }
                        else
                        {
                            // Degenerate (e.g. drifted below the 150 km minimum): abort.
                            entity.PendingWarp = null;
                            StopInternal(entity);
                        }
                    }
                }
            }

            FlushPendingRemovals();
        }

        private void ResolveMissileLifecycle(SpaceEntity missile)
        {
            if (missile.PendingGeometryImpact && NowMs >= missile.PendingGeometryImpactAtMs)
            {
                SpaceEntity target = GetEntityById(missile.TargetEntityId);
                _pendingRemovals.Add(missile);
                MissileImpacted?.Invoke(missile, target);
                if (target != null && missile.MissilePayload.Sum > 0.0)
                {
                    ApplyDamage(target, missile.MissilePayload);
                }
                return;
            }

            if (!missile.PendingGeometryImpact && missile.ExpiresAtMs > 0 && NowMs >= missile.ExpiresAtMs)
            {
                _pendingRemovals.Add(missile);
                MissileExpired?.Invoke(missile);
            }
        }

        private void FlushPendingRemovals()
        {
            if (_pendingRemovals.Count == 0)
            {
                return;
            }
            for (int i = 0; i < _pendingRemovals.Count; i++)
            {
                RemoveEntity(_pendingRemovals[i].Id);
            }
            _pendingRemovals.Clear();
        }

        // ------------------------------------------------------------------
        // Per-mode advancement (runtime.js advanceMovement and friends)
        // ------------------------------------------------------------------

        private void AdvanceMovement(SpaceEntity entity, double deltaSeconds, double nowMs)
        {
            switch (entity.Mode)
            {
                case BallMode.Stop:
                    MovementIntegrator.ApplyDesiredVelocity(entity, entity.Direction, 0.0, deltaSeconds);
                    break;
                case BallMode.Goto:
                    MovementSteering.AdvanceGoto(entity, deltaSeconds);
                    break;
                case BallMode.Follow:
                    if (entity.Kind == EntityKind.Missile)
                    {
                        MissileMath.AdvanceMissileMovement(
                            entity, GetSameSystemEntity(entity, entity.TargetEntityId), deltaSeconds, nowMs);
                        break;
                    }
                    MovementSteering.AdvanceFollow(entity, GetSameSystemEntity(entity, entity.TargetEntityId), deltaSeconds);
                    break;
                case BallMode.Orbit:
                    MovementSteering.AdvanceOrbit(entity, GetSameSystemEntity(entity, entity.TargetEntityId), deltaSeconds);
                    break;
                case BallMode.Warp:
                    AdvanceWarpMovement(entity, deltaSeconds, nowMs);
                    break;
            }
        }

        /// <summary>runtime.js advanceMovement WARP branch.</summary>
        private void AdvanceWarpMovement(SpaceEntity entity, double deltaSeconds, double nowMs)
        {
            if (entity.PendingWarp != null)
            {
                // Align phase: fly GOTO toward the warp vector until the gate opens.
                MovementSteering.AdvanceGoto(entity, deltaSeconds);
                return;
            }

            WarpState warpState = entity.WarpState;
            if (warpState == null)
            {
                StopInternal(entity);
                return;
            }

            WarpProgress progress = WarpMath.GetWarpProgress(warpState, nowMs);
            double3 direction = EveMath.NormalizeSafe(
                warpState.TargetPoint - warpState.Origin,
                entity.Direction);
            entity.Direction = direction;
            entity.Position = progress.Complete
                ? warpState.TargetPoint
                : warpState.Origin + direction * progress.Traveled;
            entity.Velocity = progress.Complete ? double3.zero : direction * progress.Speed;

            if (progress.Complete)
            {
                entity.Mode = BallMode.Stop;
                entity.SpeedFraction = 0.0;
                entity.TargetPoint = entity.Position;
                entity.WarpState = null;
                WarpCompleted?.Invoke(entity, warpState);
            }
        }

        private static void StopInternal(SpaceEntity entity)
        {
            entity.Mode = BallMode.Stop;
            entity.SpeedFraction = 0.0;
            entity.Velocity = double3.zero;
            entity.TargetPoint = entity.Position;
        }

        // ------------------------------------------------------------------
        // Pilot commands (movementSubwarpCommands.js / movementWarpCommands.js,
        // stripped of the retail-client stamp/authority bookkeeping)
        // ------------------------------------------------------------------

        private static bool CanAcceptSubwarpCommand(SpaceEntity entity)
        {
            // The server rejects subwarp commands while in warp or while docking.
            return entity != null && entity.Mode != BallMode.Warp && entity.PendingDock == null;
        }

        /// <summary>Target lookup that enforces same-solar-system interaction.</summary>
        private SpaceEntity GetSameSystemEntity(SpaceEntity entity, long targetEntityId)
        {
            SpaceEntity target = GetEntityById(targetEntityId);
            return target != null && target.SolarSystemId == entity.SolarSystemId ? target : null;
        }

        /// <summary>CmdGotoDirection — fly along a heading ("approach direction").</summary>
        public bool GotoDirection(SpaceEntity entity, in double3 direction)
        {
            if (!CanAcceptSubwarpCommand(entity))
            {
                return false;
            }
            double3 commandDirection = EveMath.NormalizeSafe(direction, entity.Direction);
            entity.Mode = BallMode.Goto;
            entity.TargetEntityId = 0;
            // The server anchors "go direction" as a point 1e16 m down the heading.
            entity.TargetPoint = entity.Position + commandDirection * 1.0e16;
            if (entity.SpeedFraction <= 0.0)
            {
                entity.SpeedFraction = 1.0;
            }
            return true;
        }

        /// <summary>CmdGotoPoint — approach a fixed point in space.</summary>
        public bool GotoPoint(SpaceEntity entity, in double3 point)
        {
            if (!CanAcceptSubwarpCommand(entity))
            {
                return false;
            }
            entity.Mode = BallMode.Goto;
            entity.TargetEntityId = 0;
            entity.TargetPoint = point;
            if (entity.SpeedFraction <= 0.0)
            {
                entity.SpeedFraction = 1.0;
            }
            return true;
        }

        /// <summary>CmdAlignTo — point at (and burn toward) a target entity's position.</summary>
        public bool AlignToEntity(SpaceEntity entity, long targetEntityId)
        {
            SpaceEntity target = entity != null ? GetSameSystemEntity(entity, targetEntityId) : null;
            if (target == null)
            {
                return false;
            }
            return GotoDirection(entity, EveMath.NormalizeSafe(target.Position - entity.Position, entity.Direction));
        }

        /// <summary>CmdFollowBall — approach / keep at range.</summary>
        public bool Follow(SpaceEntity entity, long targetEntityId, double rangeMeters)
        {
            if (!CanAcceptSubwarpCommand(entity) || GetSameSystemEntity(entity, targetEntityId) == null)
            {
                return false;
            }
            entity.Mode = BallMode.Follow;
            entity.TargetEntityId = targetEntityId;
            entity.FollowRange = math.max(0.0, rangeMeters);
            if (entity.SpeedFraction <= 0.0)
            {
                entity.SpeedFraction = 1.0;
            }
            return true;
        }

        /// <summary>CmdOrbit — orbit a target at a given range.</summary>
        public bool Orbit(SpaceEntity entity, long targetEntityId, double rangeMeters)
        {
            SpaceEntity target = entity != null ? GetSameSystemEntity(entity, targetEntityId) : null;
            if (!CanAcceptSubwarpCommand(entity) || target == null)
            {
                return false;
            }
            entity.Mode = BallMode.Orbit;
            entity.TargetEntityId = targetEntityId;
            entity.OrbitDistance = math.max(0.0, rangeMeters);
            double3 radialDirection = EveMath.NormalizeSafe(
                entity.Position - target.Position,
                EveMath.Perpendicular(entity.Direction));
            entity.OrbitNormal = EveMath.Perpendicular(radialDirection);
            if (entity.SpeedFraction <= 0.0)
            {
                entity.SpeedFraction = 1.0;
            }
            return true;
        }

        /// <summary>CmdSetSpeedFraction — set the throttle. From a standstill this
        /// starts the ship along its current heading, like the server does.</summary>
        public bool SetSpeedFraction(SpaceEntity entity, double fraction)
        {
            if (!CanAcceptSubwarpCommand(entity))
            {
                return false;
            }
            entity.SpeedFraction = math.clamp(fraction, 0.0, MovementConstants.MaxSubwarpSpeedFraction);
            if (entity.Mode == BallMode.Stop && entity.SpeedFraction > 0.0)
            {
                entity.Mode = BallMode.Goto;
                entity.TargetEntityId = 0;
                entity.TargetPoint = entity.Position + EveMath.NormalizeSafe(entity.Direction) * 1.0e16;
            }
            return true;
        }

        /// <summary>CmdStop — cut the throttle; velocity decays through the integrator.</summary>
        public bool Stop(SpaceEntity entity)
        {
            if (entity == null)
            {
                return false;
            }
            if (entity.Mode == BallMode.Warp)
            {
                // Warp can only be aborted during the align phase, like in EVE.
                if (entity.PendingWarp == null)
                {
                    return false;
                }
                entity.PendingWarp = null;
            }
            entity.Mode = BallMode.Stop;
            entity.SpeedFraction = 0.0;
            entity.TargetEntityId = 0;
            entity.TargetPoint = entity.Position;
            return true;
        }

        /// <summary>
        /// CmdWarpToStuff (point form) — stage a warp to a point, stopping
        /// <paramref name="stopDistance"/> meters short. The ship first aligns
        /// (GOTO flight toward the warp vector); the warp activates via the gate in
        /// <see cref="Tick"/>. Returns false when below the 150 km minimum.
        /// </summary>
        public bool WarpToPoint(SpaceEntity entity, in double3 destination, double stopDistance = 0.0, double warpSpeedAu = 0.0)
        {
            if (entity == null || entity.Mode == BallMode.Warp || entity.PendingDock != null || entity.IsWarpScrambled)
            {
                return false;
            }

            PendingWarp pendingWarp = WarpMath.BuildPendingWarpRequest(
                entity, destination, stopDistance, warpSpeedAu, NowMs);
            if (pendingWarp == null)
            {
                return false;
            }

            // movementWarpCommands.js: enter WARP mode in the align phase.
            entity.PendingWarp = pendingWarp;
            entity.WarpState = null;
            entity.Mode = BallMode.Warp;
            entity.SpeedFraction = 1.0;
            entity.Direction = EveMath.NormalizeSafe(pendingWarp.TargetPoint - entity.Position, entity.Direction);
            entity.TargetPoint = pendingWarp.TargetPoint;
            entity.TargetEntityId = pendingWarp.TargetEntityId;
            return true;
        }

        /// <summary>
        /// CmdWarpToStuff (entity form) — warp to a target entity, landing at the
        /// kind-appropriate stop distance plus <paramref name="withinRangeMeters"/>.
        /// </summary>
        public bool WarpToEntity(SpaceEntity entity, long targetEntityId, double withinRangeMeters = 0.0)
        {
            SpaceEntity target = entity != null ? GetSameSystemEntity(entity, targetEntityId) : null;
            if (entity == null || target == null || entity.Mode == BallMode.Warp
                || entity.PendingDock != null || entity.IsWarpScrambled)
            {
                return false;
            }

            double stopDistance = WarpMath.GetWarpStopDistanceForTarget(
                entity, target.Kind, target.Stats.Radius, withinRangeMeters);
            PendingWarp pendingWarp = WarpMath.BuildPendingWarpRequest(
                entity, target.Position, stopDistance, 0.0, NowMs, targetEntityId);
            if (pendingWarp == null)
            {
                return false;
            }

            entity.PendingWarp = pendingWarp;
            entity.WarpState = null;
            entity.Mode = BallMode.Warp;
            entity.SpeedFraction = 1.0;
            entity.Direction = EveMath.NormalizeSafe(pendingWarp.TargetPoint - entity.Position, entity.Direction);
            entity.TargetPoint = pendingWarp.TargetPoint;
            entity.TargetEntityId = targetEntityId;
            return true;
        }

        // ------------------------------------------------------------------
        // Damage (combat/damage.js applyDamageToEntity + destruction handling)
        // ------------------------------------------------------------------

        /// <summary>Apply a damage vector. On structure zero the entity is destroyed:
        /// EntityDestroyed fires and the entity is removed from space.</summary>
        public DamageResult ApplyDamage(SpaceEntity entity, in DamageVector damage)
        {
            DamageResult result = DamageModel.ApplyDamage(entity, damage);
            if (result.Success && result.Destroyed)
            {
                EntityDestroyed?.Invoke(entity, result);
                RemoveEntity(entity.Id);
            }
            return result;
        }

        // ------------------------------------------------------------------
        // Missiles (runtime.js missile launch/advance/teardown, sans FX)
        // ------------------------------------------------------------------

        /// <summary>
        /// Launch a missile from <paramref name="source"/> at a locked target.
        /// Missiles are FOLLOW balls flying at Stats.MaxVelocityMs with a flight
        /// time budget; they impact via the swept-sphere test or expire.
        /// </summary>
        public SpaceEntity LaunchMissile(
            SpaceEntity source,
            long targetEntityId,
            in ShipMovementStats missileStats,
            double flightTimeMs,
            string name = "missile",
            in DamageVector payload = default)
        {
            SpaceEntity target = source != null ? GetSameSystemEntity(source, targetEntityId) : null;
            if (target == null)
            {
                return null;
            }

            SpaceEntity missile = AddEntity(
                EntityKind.Missile,
                missileStats,
                source.Position,
                name,
                solarSystemId: source.SolarSystemId);
            missile.Mode = BallMode.Follow;
            missile.TargetEntityId = targetEntityId;
            missile.Direction = EveMath.NormalizeSafe(target.Position - source.Position, source.Direction);
            missile.LaunchedAtMs = NowMs;
            missile.ExpiresAtMs = NowMs + math.max(0.0, flightTimeMs);
            missile.MissilePayload = payload;
            return missile;
        }

        // ------------------------------------------------------------------
        // Effects (ModifierPipeline: prop mods, webs, scramblers)
        // ------------------------------------------------------------------

        /// <summary>Apply an effect and recompute effective stats. A warp scramble
        /// aborts an align-phase warp (active warp is not interrupted, like EVE).</summary>
        public void ApplyEffect(SpaceEntity entity, ShipEffect effect)
        {
            if (entity == null || effect == null)
            {
                return;
            }
            entity.Effects.Add(effect);
            ModifierPipeline.RecomputeEffectiveStats(entity);
            if (entity.IsWarpScrambled && entity.PendingWarp != null)
            {
                entity.PendingWarp = null;
                StopInternal(entity);
            }
        }

        public bool RemoveEffect(SpaceEntity entity, ShipEffect effect)
        {
            if (entity == null || effect == null || !entity.Effects.Remove(effect))
            {
                return false;
            }
            ModifierPipeline.RecomputeEffectiveStats(entity);
            return true;
        }

        /// <summary>Remove all effects applied by a given source (e.g. attacker died).</summary>
        public int RemoveEffectsFromSource(SpaceEntity entity, long sourceEntityId)
        {
            if (entity == null)
            {
                return 0;
            }
            int removed = entity.Effects.RemoveAll(e => e != null && e.SourceEntityId == sourceEntityId);
            if (removed > 0)
            {
                ModifierPipeline.RecomputeEffectiveStats(entity);
            }
            return removed;
        }

        // ------------------------------------------------------------------
        // Docking (runtime.js acceptDocking / dock tick / buildUndockMovement)
        // ------------------------------------------------------------------

        /// <summary>runtime.js getShipDockingDistanceToStation.</summary>
        public static double GetShipDockingDistanceToStation(SpaceEntity ship, SpaceEntity station)
        {
            if (ship == null || station == null)
            {
                return double.PositiveInfinity;
            }
            double interactionRadius = station.Stats.Radius > 0
                ? station.Stats.Radius
                : DockingConstants.DefaultStationInteractionRadius;
            return math.max(
                0.0,
                math.distance(ship.Position, station.Position) - ship.Stats.Radius - interactionRadius);
        }

        public static bool CanShipDockAtStation(SpaceEntity ship, SpaceEntity station)
        {
            return GetShipDockingDistanceToStation(ship, station) <= DockingConstants.StationDockingRadius;
        }

        /// <summary>
        /// runtime.js acceptDocking — stop the ship and start the 4 s dock sequence.
        /// On completion DockCompleted fires and the ship leaves space.
        /// </summary>
        public bool RequestDock(SpaceEntity ship, long stationId)
        {
            SpaceEntity station = ship != null ? GetSameSystemEntity(ship, stationId) : null;
            if (ship == null
                || station == null
                || (station.Kind != EntityKind.Station && station.Kind != EntityKind.Other)
                || ship.Mode == BallMode.Warp
                || ship.PendingDock != null)
            {
                return false;
            }
            if (!CanShipDockAtStation(ship, station))
            {
                return false;
            }

            ship.Mode = BallMode.Stop;
            ship.SpeedFraction = 0.0;
            ship.Velocity = double3.zero;
            ship.TargetPoint = ship.Position;
            ship.TargetEntityId = 0;
            ship.PendingDock = new PendingDock
            {
                StationId = station.Id,
                AcceptedAtMs = NowMs,
                CompleteAtMs = NowMs + DockingConstants.DockAcceptDelayMs,
            };
            return true;
        }

        /// <summary>Where a ship undocking from this station appears.</summary>
        public static double3 GetStationUndockPosition(SpaceEntity station)
        {
            StationGeometry geometry = station.Station;
            if (geometry != null && geometry.HasExplicitUndockPosition)
            {
                return geometry.UndockPosition;
            }
            double3 direction = geometry != null
                ? EveMath.NormalizeSafe(geometry.UndockDirection, MovementConstants.DefaultRight)
                : MovementConstants.DefaultRight;
            return station.Position
                + direction * (station.Stats.Radius + DockingConstants.DefaultStationUndockDistance);
        }

        /// <summary>
        /// Spawn a ship undocking from a station: placed at the undock point,
        /// flying along the undock direction (runtime.js buildUndockMovement).
        /// </summary>
        public SpaceEntity UndockShip(
            long stationId,
            in ShipMovementStats stats,
            string name = "",
            double speedFraction = 1.0)
        {
            SpaceEntity station = GetEntityById(stationId);
            if (station == null)
            {
                return null;
            }

            double3 undockDirection = station.Station != null
                ? EveMath.NormalizeSafe(station.Station.UndockDirection, MovementConstants.DefaultRight)
                : MovementConstants.DefaultRight;
            SpaceEntity ship = AddEntity(
                EntityKind.Ship,
                stats,
                GetStationUndockPosition(station),
                name,
                solarSystemId: station.SolarSystemId);
            ApplyUndockMovement(ship, undockDirection, speedFraction);
            return ship;
        }

        /// <summary>runtime.js buildUndockMovement — GOTO along the undock vector from rest.</summary>
        public static void ApplyUndockMovement(SpaceEntity entity, in double3 direction, double speedFraction = 1.0)
        {
            entity.Direction = EveMath.NormalizeSafe(direction, entity.Direction);
            entity.TargetPoint = entity.Position + entity.Direction * 1.0e16;
            entity.SpeedFraction = math.clamp(speedFraction, 0.0, MovementConstants.MaxSubwarpSpeedFraction);
            entity.Mode = BallMode.Goto;
            entity.Velocity = double3.zero;
        }

        // ------------------------------------------------------------------
        // Stargate jumps (CmdStargateJump essentials)
        // ------------------------------------------------------------------

        /// <summary>
        /// Jump through a stargate: requires same system, Stargate kind, surface
        /// distance within 2500 m. The ship transfers to the destination system
        /// next to the destination gate; StargateJumped fires.
        /// </summary>
        public bool JumpStargate(SpaceEntity ship, long gateId)
        {
            SpaceEntity gate = ship != null ? GetSameSystemEntity(ship, gateId) : null;
            if (ship == null
                || gate == null
                || gate.Kind != EntityKind.Stargate
                || gate.Stargate == null
                || ship.Mode == BallMode.Warp
                || ship.PendingDock != null)
            {
                return false;
            }

            double surfaceDistance = math.max(
                0.0,
                math.distance(ship.Position, gate.Position) - ship.Stats.Radius - gate.Stats.Radius);
            if (surfaceDistance > DockingConstants.MaxStargateJumpDistance)
            {
                return false;
            }

            StargateLink link = gate.Stargate;
            SpaceEntity destinationGate = link.DestinationGateId > 0
                ? GetEntityById(link.DestinationGateId)
                : null;
            double3 arrivalAnchor = destinationGate != null ? destinationGate.Position : link.DestinationPosition;
            double arrivalRadius = destinationGate != null ? destinationGate.Stats.Radius : 0.0;
            long destinationSystemId = destinationGate != null
                ? destinationGate.SolarSystemId
                : link.DestinationSolarSystemId;

            // Deterministic arrival offset just outside the gate model.
            double3 offsetDirection = EveMath.Perpendicular(MovementConstants.DefaultUp);
            double offsetDistance = arrivalRadius + ship.Stats.Radius + DockingConstants.MaxStargateJumpDistance;

            ship.SolarSystemId = destinationSystemId;
            ship.Position = arrivalAnchor + offsetDirection * offsetDistance;
            ship.Velocity = double3.zero;
            ship.Mode = BallMode.Stop;
            ship.SpeedFraction = 0.0;
            ship.TargetPoint = ship.Position;
            ship.TargetEntityId = 0;
            ship.PendingWarp = null;
            ship.WarpState = null;

            StargateJumped?.Invoke(ship, gate);
            return true;
        }
    }
}
