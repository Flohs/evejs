using NUnit.Framework;
using Unity.Mathematics;

namespace EveJs.Movement.Tests
{
    /// <summary>Behavioral tests for the NPC combat pilot (npcBehaviorLoop.js doctrine).</summary>
    public class NpcPilotTests
    {
        private const double TickMs = MovementConstants.RuntimeTickIntervalMs;

        private static ShipMovementStats FrigateStats => new ShipMovementStats
        {
            MassKg = 1_067_000,
            InertiaModifier = 3.19,
            MaxVelocityMs = 365,
            WarpSpeedAu = 5,
            Radius = 44,
            SignatureRadius = 35,
        };

        private static DamageProfile TargetDamage => new DamageProfile
        {
            ShieldCapacity = 500,
            ArmorHP = 400,
            StructureHP = 350,
            ShieldRechargeRateMs = 0, // no regen so damage assertions are simple
            ShieldResonances = LayerResonances.NoResists,
            ArmorResonances = LayerResonances.NoResists,
            StructureResonances = LayerResonances.NoResists,
        };

        private static NpcBehaviorProfile TurretNpcProfile => new NpcBehaviorProfile
        {
            AggroRangeMeters = 150_000,
            OrbitDistanceMeters = 5_000,
            Turret = new NpcTurretConfig
            {
                Weapon = new TurretWeapon
                {
                    RawShotDamage = new DamageVector(0, 24, 32, 0),
                    TrackingSpeed = 0.0715,
                    OptimalSigRadius = 125,
                    OptimalRange = 1_200,
                    Falloff = 6_000,
                },
                CycleMs = 2_000,
                MaxRangeMeters = 15_000,
            },
        };

        private static void RunTicks(SpaceSimulation sim, int count)
        {
            for (int i = 0; i < count; i++)
            {
                sim.Tick(TickMs);
            }
        }

        [Test]
        public void Npc_ClosesInFollow_LatchesToOrbitBand_AndDamagesTarget()
        {
            var sim = new SpaceSimulation();
            SpaceEntity player = sim.AddEntity(EntityKind.Ship, FrigateStats, double3.zero, "player");
            player.Damage = TargetDamage;
            SpaceEntity npcShip = sim.AddEntity(
                EntityKind.Ship, FrigateStats, new double3(60_000, 0, 0), "npc");
            var pilot = new NpcPilot(npcShip.Id, TurretNpcProfile, randomSeed: 12345);
            sim.AddPilot(pilot);

            int shots = 0;
            pilot.TurretFired += (_, _, _) => shots++;

            // First decision: far outside the orbit band -> FOLLOW to close range.
            sim.Tick(TickMs);
            Assert.AreEqual(player.Id, pilot.CurrentTargetId);
            Assert.AreEqual(BallMode.Follow, npcShip.Mode);
            Assert.AreEqual(5_000.0, npcShip.FollowRange, 1.0);

            RunTicks(sim, 3000); // 5 minutes: approach + settle + shoot

            Assert.AreEqual(BallMode.Orbit, npcShip.Mode, "npc should hand over to orbit near the band");
            double surface = math.distance(npcShip.Position, player.Position)
                - npcShip.Stats.Radius - player.Stats.Radius;
            double reacquire = 5_000 + math.max(5_000, 5_000 * 0.5);
            Assert.IsTrue(surface <= reacquire, $"npc should stay near the orbit band (was {surface:0} m)");
            Assert.Greater(shots, 10, "turret should have cycled");
            Assert.IsTrue(
                player.Condition.ShieldCharge < 1.0 || player.Condition.ArmorDamage > 0.0,
                "target should have taken damage");
        }

        [Test]
        public void Npc_WithMissiles_KillsTargetThroughPayload_AndGoesIdle()
        {
            var sim = new SpaceSimulation();
            SpaceEntity player = sim.AddEntity(EntityKind.Ship, FrigateStats, new double3(10_000, 0, 0), "player");
            player.Damage = DamageProfile.Simple(100, 100, 100);
            SpaceEntity npcShip = sim.AddEntity(EntityKind.Ship, FrigateStats, double3.zero, "npc");
            var profile = new NpcBehaviorProfile
            {
                AggroRangeMeters = 50_000,
                OrbitDistanceMeters = 8_000,
                Missile = new NpcMissileConfig
                {
                    Payload = new DamageVector(60, 0, 0, 0),
                    FlightTimeMs = 20_000,
                    CycleMs = 3_000,
                    MaxRangeMeters = 40_000,
                },
            };
            var pilot = new NpcPilot(npcShip.Id, profile, randomSeed: 99);
            sim.AddPilot(pilot);

            bool destroyed = false;
            sim.EntityDestroyed += (entity, _) => destroyed |= entity == player;

            RunTicks(sim, 1200); // 2 minutes; 5 payload hits of 60 kill 300 HP

            Assert.IsTrue(destroyed, "missile payloads should destroy the target");
            Assert.IsNull(sim.GetEntityById(player.Id));

            // With no targets left the pilot stops its ship.
            RunTicks(sim, 5);
            Assert.AreEqual(0, pilot.CurrentTargetId);
            Assert.AreEqual(BallMode.Stop, npcShip.Mode);
        }

        [Test]
        public void Npc_IgnoresOtherNpcs_AndOutOfRangeTargets()
        {
            var sim = new SpaceSimulation();
            SpaceEntity farPlayer = sim.AddEntity(
                EntityKind.Ship, FrigateStats, new double3(500_000, 0, 0), "far player");
            farPlayer.Damage = TargetDamage;

            SpaceEntity npcA = sim.AddEntity(EntityKind.Ship, FrigateStats, double3.zero, "npc A");
            npcA.Damage = TargetDamage;
            SpaceEntity npcB = sim.AddEntity(EntityKind.Ship, FrigateStats, new double3(3_000, 0, 0), "npc B");
            npcB.Damage = TargetDamage;
            var pilotA = new NpcPilot(npcA.Id, TurretNpcProfile, 7);
            var pilotB = new NpcPilot(npcB.Id, TurretNpcProfile, 8);
            sim.AddPilot(pilotA);
            sim.AddPilot(pilotB);

            RunTicks(sim, 50);

            Assert.AreEqual(0, pilotA.CurrentTargetId, "far player is outside aggro; npc B is NPC-controlled");
            Assert.AreEqual(0, pilotB.CurrentTargetId);
            Assert.AreEqual(1.0, npcA.Condition.ShieldCharge, 1e-9);
            Assert.AreEqual(1.0, npcB.Condition.ShieldCharge, 1e-9);
        }

        [Test]
        public void Npc_PilotDeactivates_WhenShipDestroyed()
        {
            var sim = new SpaceSimulation();
            SpaceEntity player = sim.AddEntity(EntityKind.Ship, FrigateStats, new double3(6_000, 0, 0), "player");
            player.Damage = TargetDamage;
            SpaceEntity npcShip = sim.AddEntity(EntityKind.Ship, FrigateStats, double3.zero, "npc");
            npcShip.Damage = DamageProfile.Simple(10, 10, 10);
            var pilot = new NpcPilot(npcShip.Id, TurretNpcProfile, 3);
            sim.AddPilot(pilot);

            sim.Tick(TickMs);
            Assert.IsTrue(pilot.IsActive);

            sim.ApplyDamage(npcShip, new DamageVector(1_000, 0, 0, 0));
            RunTicks(sim, 2);
            Assert.IsFalse(pilot.IsActive);
            Assert.AreEqual(0, sim.Pilots.Count, "dead pilots are pruned from the simulation");
        }
    }
}
