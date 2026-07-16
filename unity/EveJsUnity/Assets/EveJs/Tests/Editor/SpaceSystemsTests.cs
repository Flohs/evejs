using NUnit.Framework;
using Unity.Mathematics;

namespace EveJs.Movement.Tests
{
    /// <summary>Behavioral tests for docking, stargate jumps, missiles, damage and
    /// shield recharge running through the full simulation loop.</summary>
    public class SpaceSystemsTests
    {
        private const double TickMs = MovementConstants.RuntimeTickIntervalMs;

        private static ShipMovementStats FrigateStats => new ShipMovementStats
        {
            MassKg = 1_067_000,
            InertiaModifier = 3.19,
            MaxVelocityMs = 365,
            WarpSpeedAu = 5,
            Radius = 44,
        };

        private static void RunTicks(SpaceSimulation sim, int count)
        {
            for (int i = 0; i < count; i++)
            {
                sim.Tick(TickMs);
            }
        }

        // ------------------------------------------------------------------
        // Docking
        // ------------------------------------------------------------------

        [Test]
        public void Docking_CompletesAfterAcceptDelay_AndRemovesShip()
        {
            var sim = new SpaceSimulation();
            SpaceEntity station = sim.AddEntity(
                EntityKind.Station,
                new ShipMovementStats { Radius = 25_000 },
                double3.zero,
                "station");
            SpaceEntity ship = sim.AddEntity(
                EntityKind.Ship, FrigateStats, new double3(26_000, 0, 0), "ship");

            long dockedStationId = 0;
            sim.DockCompleted += (entity, stationId) => dockedStationId = stationId;

            Assert.IsTrue(SpaceSimulation.CanShipDockAtStation(ship, station));
            Assert.IsTrue(sim.RequestDock(ship, station.Id));
            Assert.AreEqual(BallMode.Stop, ship.Mode);
            Assert.NotNull(ship.PendingDock);

            // Movement commands are refused while docking.
            Assert.IsFalse(sim.GotoDirection(ship, new double3(0, 0, 1)));
            Assert.IsFalse(sim.WarpToPoint(ship, new double3(MovementConstants.OneAuInMeters, 0, 0)));

            RunTicks(sim, 39); // 3.9 s — not yet
            Assert.AreEqual(0, dockedStationId);
            RunTicks(sim, 2);  // past 4.0 s
            Assert.AreEqual(station.Id, dockedStationId);
            Assert.IsNull(sim.GetEntityById(ship.Id), "docked ship must leave space");
        }

        [Test]
        public void Docking_RejectedWhenTooFar()
        {
            var sim = new SpaceSimulation();
            SpaceEntity station = sim.AddEntity(
                EntityKind.Station, new ShipMovementStats { Radius = 25_000 }, double3.zero, "station");
            SpaceEntity ship = sim.AddEntity(
                EntityKind.Ship, FrigateStats, new double3(40_000, 0, 0), "ship");

            Assert.IsFalse(SpaceSimulation.CanShipDockAtStation(ship, station));
            Assert.IsFalse(sim.RequestDock(ship, station.Id));
            Assert.IsNull(ship.PendingDock);
        }

        [Test]
        public void Undock_PlacesShipOnUndockVectorMovingOut()
        {
            var sim = new SpaceSimulation();
            SpaceEntity station = sim.AddEntity(
                EntityKind.Station, new ShipMovementStats { Radius = 25_000 }, double3.zero, "station");
            station.Station = new StationGeometry { UndockDirection = new double3(0, 0, 1) };

            SpaceEntity ship = sim.UndockShip(station.Id, FrigateStats, "undocked");
            Assert.NotNull(ship);
            Assert.AreEqual(BallMode.Goto, ship.Mode);
            Assert.AreEqual(25_000 + 8_000, ship.Position.z, 1e-6);
            Assert.AreEqual(1.0, ship.SpeedFraction, 1e-12);

            RunTicks(sim, 100); // 10 s
            Assert.Greater(ship.Position.z, 33_000 + 1_000, "ship should burn away from the station");
            Assert.Greater(ship.CurrentSpeed, 300);
        }

        // ------------------------------------------------------------------
        // Stargate jumps / multi-system
        // ------------------------------------------------------------------

        private static (SpaceSimulation sim, SpaceEntity ship, SpaceEntity gateA, SpaceEntity gateB) MakeGatePair()
        {
            var sim = new SpaceSimulation();
            SpaceEntity gateA = sim.AddEntity(
                EntityKind.Stargate, new ShipMovementStats { Radius = 5_000 }, double3.zero, "gate A", solarSystemId: 1);
            SpaceEntity gateB = sim.AddEntity(
                EntityKind.Stargate,
                new ShipMovementStats { Radius = 5_000 },
                new double3(3 * MovementConstants.OneAuInMeters, 0, 0),
                "gate B",
                solarSystemId: 2);
            gateA.Stargate = new StargateLink { DestinationGateId = gateB.Id, DestinationSolarSystemId = 2 };
            gateB.Stargate = new StargateLink { DestinationGateId = gateA.Id, DestinationSolarSystemId = 1 };
            SpaceEntity ship = sim.AddEntity(
                EntityKind.Ship, FrigateStats, new double3(6_000, 0, 0), "ship", solarSystemId: 1);
            return (sim, ship, gateA, gateB);
        }

        [Test]
        public void StargateJump_TransfersShipToDestinationSystem()
        {
            (SpaceSimulation sim, SpaceEntity ship, SpaceEntity gateA, SpaceEntity gateB) = MakeGatePair();

            SpaceEntity jumpedThrough = null;
            sim.StargateJumped += (entity, gate) => jumpedThrough = gate;

            Assert.IsTrue(sim.JumpStargate(ship, gateA.Id));
            Assert.AreEqual(gateA, jumpedThrough);
            Assert.AreEqual(2, ship.SolarSystemId);
            Assert.AreEqual(BallMode.Stop, ship.Mode);
            double arrivalDistance = math.distance(ship.Position, gateB.Position);
            Assert.AreEqual(5_000 + 44 + 2_500, arrivalDistance, 1.0);
        }

        [Test]
        public void StargateJump_RejectedWhenOutOfRange()
        {
            (SpaceSimulation sim, SpaceEntity ship, SpaceEntity gateA, _) = MakeGatePair();
            ship.Position = new double3(20_000, 0, 0); // surface distance 20000-44-5000 > 2500
            Assert.IsFalse(sim.JumpStargate(ship, gateA.Id));
            Assert.AreEqual(1, ship.SolarSystemId);
        }

        [Test]
        public void CrossSystemInteractions_AreRejected()
        {
            (SpaceSimulation sim, SpaceEntity ship, SpaceEntity gateA, SpaceEntity gateB) = MakeGatePair();
            SpaceEntity otherShip = sim.AddEntity(
                EntityKind.Ship, FrigateStats, gateB.Position, "other", solarSystemId: 2);

            Assert.IsFalse(sim.Orbit(ship, otherShip.Id, 1_000));
            Assert.IsFalse(sim.Follow(ship, otherShip.Id, 1_000));
            Assert.IsFalse(sim.AlignToEntity(ship, otherShip.Id));
            Assert.IsFalse(sim.WarpToEntity(ship, otherShip.Id));
            Assert.IsTrue(sim.Orbit(ship, gateA.Id, 1_000), "same-system target must work");
        }

        // ------------------------------------------------------------------
        // Missiles through the simulation
        // ------------------------------------------------------------------

        [Test]
        public void Missile_HitsMovingTarget_FiresImpactAndIsRemoved()
        {
            var sim = new SpaceSimulation();
            SpaceEntity shooter = sim.AddEntity(EntityKind.Ship, FrigateStats, double3.zero, "shooter");
            SpaceEntity target = sim.AddEntity(
                EntityKind.Ship,
                new ShipMovementStats
                {
                    MassKg = 11_400_000,
                    InertiaModifier = 0.47,
                    MaxVelocityMs = 285,
                    Radius = 115,
                },
                new double3(30_000, 0, 0),
                "target");
            sim.GotoDirection(target, new double3(0, 0, 1)); // target burns away sideways

            var missileStats = new ShipMovementStats { MaxVelocityMs = 4_000, Radius = 5 };
            SpaceEntity missile = sim.LaunchMissile(shooter, target.Id, missileStats, flightTimeMs: 20_000);
            Assert.NotNull(missile);
            Assert.AreEqual(BallMode.Follow, missile.Mode);

            SpaceEntity impactedTarget = null;
            sim.MissileImpacted += (m, t) => impactedTarget = t;

            RunTicks(sim, 150); // 15 s — flight is ~7.5 s at 4 km/s over 30 km
            Assert.AreEqual(target, impactedTarget, "missile should hit the moving target");
            Assert.IsNull(sim.GetEntityById(missile.Id), "missile must be removed after impact");
        }

        [Test]
        public void Missile_ExpiresWhenOutOfFlightTime()
        {
            var sim = new SpaceSimulation();
            SpaceEntity shooter = sim.AddEntity(EntityKind.Ship, FrigateStats, double3.zero, "shooter");
            SpaceEntity target = sim.AddEntity(
                EntityKind.Ship, FrigateStats, new double3(500_000, 0, 0), "far target");

            var missileStats = new ShipMovementStats { MaxVelocityMs = 4_000, Radius = 5 };
            SpaceEntity missile = sim.LaunchMissile(shooter, target.Id, missileStats, flightTimeMs: 5_000);

            bool expired = false;
            bool impacted = false;
            sim.MissileExpired += _ => expired = true;
            sim.MissileImpacted += (_, _) => impacted = true;

            RunTicks(sim, 100); // 10 s > 5 s flight time; 500 km >> 20 km reachable
            Assert.IsTrue(expired);
            Assert.IsFalse(impacted);
            Assert.IsNull(sim.GetEntityById(missile.Id));
        }

        // ------------------------------------------------------------------
        // Damage + shield recharge through the simulation
        // ------------------------------------------------------------------

        private static DamageProfile TestDamageProfile => new DamageProfile
        {
            ShieldCapacity = 500,
            ArmorHP = 400,
            StructureHP = 350,
            ShieldRechargeRateMs = 10_000,
            ShieldResonances = LayerResonances.NoResists,
            ArmorResonances = LayerResonances.NoResists,
            StructureResonances = LayerResonances.NoResists,
        };

        [Test]
        public void ShieldRecharge_TickComposition_MatchesClosedForm()
        {
            var sim = new SpaceSimulation();
            SpaceEntity ship = sim.AddEntity(EntityKind.Ship, FrigateStats, double3.zero, "ship");
            ship.Damage = TestDamageProfile;
            ship.Condition = new ConditionState { ShieldCharge = 0.5, ArmorDamage = 0, Damage = 0 };

            RunTicks(sim, 100); // 10 s in 0.1 s steps

            // The recharge curve is exactly composable, so 100 small steps must
            // equal one closed-form 10 s step.
            double expected = DamageModel.AdvancePassiveRechargeRatio(0.5, 10.0, 10.0);
            Assert.AreEqual(expected, ship.Condition.ShieldCharge, 1e-9);
            Assert.Greater(ship.Condition.ShieldCharge, 0.5);
        }

        [Test]
        public void ApplyDamage_DestructionFiresEventAndRemovesEntity()
        {
            var sim = new SpaceSimulation();
            SpaceEntity ship = sim.AddEntity(EntityKind.Ship, FrigateStats, double3.zero, "victim");
            ship.Damage = TestDamageProfile;

            SpaceEntity destroyed = null;
            sim.EntityDestroyed += (entity, _) => destroyed = entity;

            DamageResult partial = sim.ApplyDamage(ship, new DamageVector(300, 0, 0, 0));
            Assert.IsTrue(partial.Success);
            Assert.IsFalse(partial.Destroyed);
            Assert.IsNull(destroyed);
            Assert.NotNull(sim.GetEntityById(ship.Id));

            DamageResult fatal = sim.ApplyDamage(ship, new DamageVector(5_000, 0, 0, 0));
            Assert.IsTrue(fatal.Destroyed);
            Assert.AreEqual(ship, destroyed);
            Assert.IsNull(sim.GetEntityById(ship.Id));
        }
    }
}
