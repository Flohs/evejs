using NUnit.Framework;
using Unity.Mathematics;

namespace EveJs.Movement.Tests
{
    /// <summary>Behavioral tests driving the full simulation loop at the server's 100 ms tick.</summary>
    public class SpaceSimulationTests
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

        private static void RunTicks(SpaceSimulation sim, int count)
        {
            for (int i = 0; i < count; i++)
            {
                sim.Tick(TickMs);
            }
        }

        [Test]
        public void GotoDirection_AcceleratesTowardMaxVelocity()
        {
            var sim = new SpaceSimulation();
            SpaceEntity ship = sim.AddEntity(EntityKind.Ship, FrigateStats, double3.zero);

            Assert.IsTrue(sim.GotoDirection(ship, new double3(0, 0, 1)));
            RunTicks(sim, 600); // 60 s >> tau (~3.4 s)

            Assert.AreEqual(365.0, ship.CurrentSpeed, 1.0);
            Assert.Greater(ship.Position.z, 0);
            Assert.AreEqual(0.0, math.abs(ship.Position.x), 1e-6);
        }

        [Test]
        public void Stop_DecaysVelocityExponentially()
        {
            var sim = new SpaceSimulation();
            SpaceEntity ship = sim.AddEntity(EntityKind.Ship, FrigateStats, double3.zero);
            sim.GotoDirection(ship, new double3(1, 0, 0));
            RunTicks(sim, 300);
            Assert.Greater(ship.CurrentSpeed, 300);

            sim.Stop(ship);
            RunTicks(sim, 10); // 1 s = ~0.29 tau
            double expected = 365.0 * math.exp(-1.0 / ship.Stats.AgilitySeconds);
            Assert.AreEqual(expected, ship.CurrentSpeed, expected * 0.05);

            RunTicks(sim, 600);
            Assert.AreEqual(0.0, ship.CurrentSpeed, 0.5);
        }

        [Test]
        public void Orbit_ConvergesToRequestedRange()
        {
            var sim = new SpaceSimulation();
            SpaceEntity ship = sim.AddEntity(EntityKind.Ship, FrigateStats, new double3(50_000, 0, 0));
            SpaceEntity target = sim.AddEntity(
                EntityKind.Ship,
                new ShipMovementStats { MassKg = 10_000_000, InertiaModifier = 1, MaxVelocityMs = 0, Radius = 100 },
                double3.zero);

            Assert.IsTrue(sim.Orbit(ship, target.Id, 5_000));
            RunTicks(sim, 3000); // 5 minutes

            double desired = 5_000 + ship.Stats.Radius + target.Stats.Radius;
            double actual = math.distance(ship.Position, target.Position);
            Assert.AreEqual(desired, actual, desired * 0.25);
            Assert.Greater(ship.CurrentSpeed, ship.Stats.MaxVelocityMs * 0.2);
        }

        [Test]
        public void Follow_ClosesToRequestedRange()
        {
            var sim = new SpaceSimulation();
            SpaceEntity ship = sim.AddEntity(EntityKind.Ship, FrigateStats, new double3(100_000, 0, 0));
            SpaceEntity target = sim.AddEntity(
                EntityKind.Ship,
                new ShipMovementStats { MassKg = 10_000_000, InertiaModifier = 1, MaxVelocityMs = 0, Radius = 100 },
                double3.zero);

            Assert.IsTrue(sim.Follow(ship, target.Id, 10_000));
            RunTicks(sim, 6000);

            double desired = 10_000 + ship.Stats.Radius + target.Stats.Radius;
            double actual = math.distance(ship.Position, target.Position);
            Assert.AreEqual(desired, actual, 2_000);
        }

        [Test]
        public void WarpToPoint_AlignsActivatesAndArrives()
        {
            var sim = new SpaceSimulation();
            SpaceEntity ship = sim.AddEntity(EntityKind.Ship, FrigateStats, double3.zero);
            // Point the ship the wrong way so the align gate has real work to do.
            ship.Direction = new double3(-1, 0, 0);

            double3 destination = new double3(2 * MovementConstants.OneAuInMeters, 0, 0);
            bool warpActivated = false;
            bool warpCompleted = false;
            sim.WarpActivated += (_, _) => warpActivated = true;
            sim.WarpCompleted += (_, _) => warpCompleted = true;

            Assert.IsTrue(sim.WarpToPoint(ship, destination));
            Assert.IsTrue(ship.IsAligningToWarp);

            // Align phase: must not activate on the very first tick from rest
            // (speed gate needs ~75% max velocity).
            sim.Tick(TickMs);

            RunTicks(sim, 1200); // 2 minutes: align + 2 AU at 5 AU/s
            Assert.IsTrue(warpActivated, "warp should have activated after aligning");
            Assert.IsTrue(warpCompleted, "warp should have completed");
            Assert.AreEqual(BallMode.Stop, ship.Mode);
            Assert.AreEqual(0.0, math.distance(ship.Position, destination), 1.0);
        }

        [Test]
        public void WarpBelowMinimumDistance_IsRejected()
        {
            var sim = new SpaceSimulation();
            SpaceEntity ship = sim.AddEntity(EntityKind.Ship, FrigateStats, double3.zero);
            Assert.IsFalse(sim.WarpToPoint(ship, new double3(100_000, 0, 0)));
            Assert.AreEqual(BallMode.Stop, ship.Mode);
        }

        [Test]
        public void SubwarpCommands_AreRejectedWhileInActiveWarp()
        {
            var sim = new SpaceSimulation();
            SpaceEntity ship = sim.AddEntity(EntityKind.Ship, FrigateStats, double3.zero);
            double3 destination = new double3(2 * MovementConstants.OneAuInMeters, 0, 0);
            Assert.IsTrue(sim.WarpToPoint(ship, destination));

            // Force activation by running past align time.
            RunTicks(sim, 80);
            Assert.IsTrue(ship.IsWarping, "expected the warp to be active");

            Assert.IsFalse(sim.GotoDirection(ship, new double3(0, 1, 0)));
            Assert.IsFalse(sim.Orbit(ship, ship.Id, 1000));
            Assert.IsFalse(sim.Stop(ship), "active warp cannot be aborted");
        }

        [Test]
        public void WarpToEntity_LandsAtKindStopDistance()
        {
            var sim = new SpaceSimulation();
            SpaceEntity ship = sim.AddEntity(EntityKind.Ship, FrigateStats, double3.zero);
            SpaceEntity gate = sim.AddEntity(
                EntityKind.Stargate,
                new ShipMovementStats { Radius = 5_000 },
                new double3(1 * MovementConstants.OneAuInMeters, 0, 0));

            Assert.IsTrue(sim.WarpToEntity(ship, gate.Id));
            RunTicks(sim, 1200);

            Assert.AreEqual(BallMode.Stop, ship.Mode);
            double distanceToGate = math.distance(ship.Position, gate.Position);
            // stargate stop distance: max(2500, radius*0.3) + shipRadius*2 = 2588
            Assert.AreEqual(2_588.0, distanceToGate, 1.0);
        }

        [Test]
        public void TickRateIndependence_WarpArrivalMatchesAcrossRates()
        {
            double3 destination = new double3(3 * MovementConstants.OneAuInMeters, 0, 0);

            static SpaceSimulation Make(out SpaceEntity ship)
            {
                var sim = new SpaceSimulation();
                ship = sim.AddEntity(
                    EntityKind.Ship,
                    new ShipMovementStats
                    {
                        MassKg = 1_067_000,
                        InertiaModifier = 3.19,
                        MaxVelocityMs = 365,
                        WarpSpeedAu = 5,
                        Radius = 44,
                    },
                    double3.zero);
                return sim;
            }

            SpaceSimulation simCoarse = Make(out SpaceEntity shipCoarse);
            simCoarse.WarpToPoint(shipCoarse, destination);
            for (int i = 0; i < 600; i++) simCoarse.Tick(200);

            SpaceSimulation simFine = Make(out SpaceEntity shipFine);
            simFine.WarpToPoint(shipFine, destination);
            for (int i = 0; i < 6000; i++) simFine.Tick(20);

            Assert.AreEqual(BallMode.Stop, shipCoarse.Mode);
            Assert.AreEqual(BallMode.Stop, shipFine.Mode);
            // Warp is closed-form; both must land on the same point.
            Assert.AreEqual(0.0, math.distance(shipCoarse.Position, shipFine.Position), 1.0);
        }
    }
}
