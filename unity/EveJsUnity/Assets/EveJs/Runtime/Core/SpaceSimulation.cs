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

        public IReadOnlyList<SpaceEntity> Entities => _entities;

        public SpaceEntity GetEntityById(long id)
        {
            return _entitiesById.TryGetValue(id, out SpaceEntity entity) ? entity : null;
        }

        public SpaceEntity AddEntity(
            EntityKind kind,
            in ShipMovementStats stats,
            in double3 position,
            string name = "",
            long preferredId = 0)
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

            for (int i = 0; i < _entities.Count; i++)
            {
                SpaceEntity entity = _entities[i];
                AdvanceMovement(entity, deltaSeconds, NowMs);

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
                    AdvanceGotoMovement(entity, deltaSeconds);
                    break;
                case BallMode.Follow:
                    AdvanceFollowMovement(entity, GetEntityById(entity.TargetEntityId), deltaSeconds);
                    break;
                case BallMode.Orbit:
                    AdvanceOrbitMovement(entity, GetEntityById(entity.TargetEntityId), deltaSeconds);
                    break;
                case BallMode.Warp:
                    AdvanceWarpMovement(entity, deltaSeconds, nowMs);
                    break;
            }
        }

        /// <summary>runtime.js advanceGotoMovement.</summary>
        private static void AdvanceGotoMovement(SpaceEntity entity, double deltaSeconds)
        {
            double3 desiredDirection = entity.CommandDirection();
            double desiredSpeed = entity.Stats.MaxVelocityMs
                * math.clamp(entity.SpeedFraction, 0.0, MovementConstants.MaxSubwarpSpeedFraction);
            MovementIntegrator.ApplyDesiredVelocity(entity, desiredDirection, desiredSpeed, deltaSeconds);
        }

        /// <summary>runtime.js advanceFollowMovement (approach / keep-at-range).</summary>
        private static void AdvanceFollowMovement(SpaceEntity entity, SpaceEntity target, double deltaSeconds)
        {
            if (target == null)
            {
                StopInternal(entity);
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

        /// <summary>runtime.js advanceOrbitMovement — orbit as a steering behavior:
        /// fly the tangent of the orbit plane with a clamped radial correction.</summary>
        private static void AdvanceOrbitMovement(SpaceEntity entity, SpaceEntity target, double deltaSeconds)
        {
            if (target == null)
            {
                StopInternal(entity);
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

        /// <summary>runtime.js advanceMovement WARP branch.</summary>
        private void AdvanceWarpMovement(SpaceEntity entity, double deltaSeconds, double nowMs)
        {
            if (entity.PendingWarp != null)
            {
                // Align phase: fly GOTO toward the warp vector until the gate opens.
                AdvanceGotoMovement(entity, deltaSeconds);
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
            // The server rejects subwarp commands while in warp (mode === "WARP").
            return entity != null && entity.Mode != BallMode.Warp;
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
            SpaceEntity target = GetEntityById(targetEntityId);
            if (target == null)
            {
                return false;
            }
            return GotoDirection(entity, EveMath.NormalizeSafe(target.Position - entity.Position, entity.Direction));
        }

        /// <summary>CmdFollowBall — approach / keep at range.</summary>
        public bool Follow(SpaceEntity entity, long targetEntityId, double rangeMeters)
        {
            if (!CanAcceptSubwarpCommand(entity) || GetEntityById(targetEntityId) == null)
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
            SpaceEntity target = GetEntityById(targetEntityId);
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
            if (entity == null || entity.Mode == BallMode.Warp)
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
            SpaceEntity target = GetEntityById(targetEntityId);
            if (entity == null || target == null || entity.Mode == BallMode.Warp)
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
    }
}
