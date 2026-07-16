using System;
using Unity.Mathematics;

namespace EveJs.Movement
{
    /// <summary>Turret fit of an NPC (npcHardwareCatalog-style essentials).</summary>
    [Serializable]
    public sealed class NpcTurretConfig
    {
        public TurretWeapon Weapon;
        public double CycleMs = 4000;
        public double MaxRangeMeters = 20_000;
    }

    /// <summary>Missile fit of an NPC.</summary>
    [Serializable]
    public sealed class NpcMissileConfig
    {
        public ShipMovementStats MissileStats = new ShipMovementStats
        {
            MaxVelocityMs = 4_000,
            Radius = 5,
            MassKg = 1_000,
            InertiaModifier = 0.01,
            WarpSpeedAu = 3,
        };
        public DamageVector Payload;
        public double FlightTimeMs = 15_000;
        public double CycleMs = 8_000;
        public double MaxRangeMeters = 40_000;
    }

    /// <summary>Behavior parameters (npcBehaviorLoop.js behaviorProfile essentials).</summary>
    [Serializable]
    public sealed class NpcBehaviorProfile
    {
        /// <summary>Range at which the NPC acquires targets.</summary>
        public double AggroRangeMeters = 100_000;

        /// <summary>Preferred combat orbit range (behaviorProfile.orbitDistanceMeters).</summary>
        public double OrbitDistanceMeters = 5_000;

        public NpcTurretConfig Turret;
        public NpcMissileConfig Missile;
    }

    /// <summary>
    /// A compact NPC combat pilot on top of the simulation command APIs — the
    /// core doctrine of server/src/space/npc/npcBehaviorLoop.js:
    ///
    /// - acquire the nearest valid target within aggro range
    ///   (findNearestCombatTarget),
    /// - close range in FOLLOW when far outside the orbit band and LATCH follow
    ///   until genuinely near the band, then hand over to ORBIT
    ///   (syncNpcMovement — the reacquire/settle thresholds are ported verbatim:
    ///   reacquire = orbit + max(5 km, 50%), settle = orbit + max(1 km, 20%)),
    /// - cycle turrets (TurretMath) and missile launches while in weapon range.
    ///
    /// Deterministic: shot rolls come from an internal xorshift64* seeded per pilot.
    /// </summary>
    public sealed class NpcPilot
    {
        public long EntityId { get; }
        public NpcBehaviorProfile Profile { get; }

        /// <summary>Current combat target (0 = none).</summary>
        public long CurrentTargetId { get; private set; }

        /// <summary>False once the piloted entity has left the simulation.</summary>
        public bool IsActive { get; private set; } = true;

        /// <summary>Optional target filter (sim, self, candidate). Default: ships
        /// with damageable health that are not NPC-controlled themselves.</summary>
        public Func<SpaceSimulation, SpaceEntity, SpaceEntity, bool> TargetFilter;

        public event Action<NpcPilot, SpaceEntity, TurretShotResult> TurretFired;

        private ulong _rngState;
        private double _nextTurretAtMs;
        private double _nextMissileAtMs;

        public NpcPilot(long entityId, NpcBehaviorProfile profile, ulong randomSeed = 0x9E3779B97F4A7C15UL)
        {
            EntityId = entityId;
            Profile = profile ?? new NpcBehaviorProfile();
            _rngState = randomSeed == 0 ? 0x9E3779B97F4A7C15UL : randomSeed;
        }

        /// <summary>xorshift64* in [0, 1).</summary>
        private double NextRandom()
        {
            ulong x = _rngState;
            x ^= x >> 12;
            x ^= x << 25;
            x ^= x >> 27;
            _rngState = x;
            return (x * 0x2545F4914F6CDD1DUL >> 11) * (1.0 / 9007199254740992.0);
        }

        private bool DefaultTargetFilter(SpaceSimulation sim, SpaceEntity self, SpaceEntity candidate)
        {
            return candidate.Kind == EntityKind.Ship
                && candidate.Id != self.Id
                && candidate.Damage.IsDamageable
                && !sim.IsNpcControlled(candidate.Id);
        }

        /// <summary>npcBehaviorLoop.js findNearestCombatTarget.</summary>
        private SpaceEntity FindNearestTarget(SpaceSimulation sim, SpaceEntity self)
        {
            Func<SpaceSimulation, SpaceEntity, SpaceEntity, bool> filter = TargetFilter ?? DefaultTargetFilter;
            SpaceEntity nearest = null;
            double nearestDistance = double.PositiveInfinity;
            for (int i = 0; i < sim.Entities.Count; i++)
            {
                SpaceEntity candidate = sim.Entities[i];
                if (candidate.SolarSystemId != self.SolarSystemId || !filter(sim, self, candidate))
                {
                    continue;
                }
                double candidateDistance = math.distance(candidate.Position, self.Position);
                if (candidateDistance > Profile.AggroRangeMeters || candidateDistance >= nearestDistance)
                {
                    continue;
                }
                nearest = candidate;
                nearestDistance = candidateDistance;
            }
            return nearest;
        }

        private static double GetSurfaceDistance(SpaceEntity self, SpaceEntity target)
        {
            return math.max(
                0.0,
                math.distance(self.Position, target.Position)
                    - math.max(0.0, self.Stats.Radius)
                    - math.max(0.0, target.Stats.Radius));
        }

        public void Update(SpaceSimulation sim)
        {
            SpaceEntity self = sim.GetEntityById(EntityId);
            if (self == null)
            {
                IsActive = false;
                return;
            }
            if (self.IsWarping || self.PendingDock != null)
            {
                return;
            }

            // Resolve / acquire the target.
            SpaceEntity target = CurrentTargetId > 0 ? sim.GetEntityById(CurrentTargetId) : null;
            if (target == null || target.SolarSystemId != self.SolarSystemId || !target.Damage.IsDamageable)
            {
                target = FindNearestTarget(sim, self);
                CurrentTargetId = target?.Id ?? 0;
                if (target == null)
                {
                    if (self.Mode != BallMode.Stop)
                    {
                        sim.Stop(self);
                    }
                    return;
                }
            }

            SyncMovement(sim, self, target);
            CycleWeapons(sim, self, target);
        }

        /// <summary>npcBehaviorLoop.js syncNpcMovement (orbit mode).</summary>
        private void SyncMovement(SpaceSimulation sim, SpaceEntity self, SpaceEntity target)
        {
            double orbitDistance = math.max(0.0, Profile.OrbitDistanceMeters);
            double surfaceDistance = GetSurfaceDistance(self, target);
            bool sameTarget = self.TargetEntityId == target.Id;
            bool followRangeMatchesOrbit = math.abs(self.FollowRange - orbitDistance) <= 1.0;
            bool currentlyFollowingOrbitBand =
                self.Mode == BallMode.Follow && sameTarget && followRangeMatchesOrbit;
            double orbitReacquireDistance = orbitDistance + math.max(5_000.0, orbitDistance * 0.5);
            double orbitSettleDistance = orbitDistance + math.max(1_000.0, orbitDistance * 0.2);

            if (surfaceDistance > orbitReacquireDistance
                || (currentlyFollowingOrbitBand && surfaceDistance > orbitSettleDistance))
            {
                // Close the gap in FOLLOW; keep it latched until genuinely near the
                // band to avoid FOLLOW <-> ORBIT churn (see jolt9 note in the JS).
                if (self.Mode != BallMode.Follow
                    || self.TargetEntityId != target.Id
                    || math.abs(self.FollowRange - orbitDistance) > 1.0)
                {
                    sim.Follow(self, target.Id, orbitDistance);
                }
                return;
            }

            if (self.Mode != BallMode.Orbit
                || self.TargetEntityId != target.Id
                || math.abs(self.OrbitDistance - orbitDistance) > 1.0)
            {
                sim.Orbit(self, target.Id, orbitDistance);
            }
        }

        private void CycleWeapons(SpaceSimulation sim, SpaceEntity self, SpaceEntity target)
        {
            double surfaceDistance = GetSurfaceDistance(self, target);

            NpcTurretConfig turret = Profile.Turret;
            if (turret != null && sim.NowMs >= _nextTurretAtMs && surfaceDistance <= turret.MaxRangeMeters)
            {
                _nextTurretAtMs = sim.NowMs + math.max(100.0, turret.CycleMs);
                TurretShotResult shot = TurretMath.ResolveTurretShot(self, target, turret.Weapon, NextRandom());
                TurretFired?.Invoke(this, target, shot);
                if (shot.Hit)
                {
                    sim.ApplyDamage(target, shot.ShotDamage);
                }
            }

            NpcMissileConfig missile = Profile.Missile;
            if (missile != null && sim.NowMs >= _nextMissileAtMs && surfaceDistance <= missile.MaxRangeMeters)
            {
                _nextMissileAtMs = sim.NowMs + math.max(100.0, missile.CycleMs);
                sim.LaunchMissile(
                    self,
                    target.Id,
                    missile.MissileStats,
                    missile.FlightTimeMs,
                    $"{self.Name}-missile",
                    missile.Payload);
            }
        }
    }
}
