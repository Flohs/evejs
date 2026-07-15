using NUnit.Framework;
using Unity.Mathematics;

namespace EveJs.Movement.Tests
{
    /// <summary>
    /// Parity tests against golden values produced by running the ORIGINAL
    /// JavaScript implementation (server/src/space/movement/warp/movementWarpState.js
    /// and server/src/space/runtime.js) in Node with the same inputs.
    /// Golden generator: unity/tools/generateGoldens.js (run with node).
    /// </summary>
    public class MovementParityTests
    {
        private const double Au = MovementConstants.OneAuInMeters;

        private static SpaceEntity MakeBattleship()
        {
            return new SpaceEntity
            {
                Id = 1,
                Kind = EntityKind.Ship,
                Stats = new ShipMovementStats
                {
                    MassKg = 99_300_000,
                    InertiaModifier = 0.136,
                    MaxVelocityMs = 113,
                    WarpSpeedAu = 3,
                    Radius = 480,
                },
                Position = new double3(1000, -2000, 3000),
                Direction = new double3(1, 0, 0),
            };
        }

        [Test]
        public void LongWarpProfile_MatchesJsGolden()
        {
            SpaceEntity ship = MakeBattleship();
            double3 destination = new double3(1000 + 20 * Au, -2000, 3000);
            WarpState profile = WarpMath.BuildWarpProfile(ship, destination, 0, 3, 0, decelGraceMs: 0);

            Assert.NotNull(profile);
            Assert.AreEqual(WarpProfileType.Long, profile.ProfileType);
            Assert.AreEqual(2_991_957_414_000.0, profile.TotalDistance, 1e-3);
            Assert.AreEqual(448_793_612_100.0, profile.MaxWarpSpeedMs, 1e-3);
            Assert.AreEqual(8_577.07222303224, profile.AccelTimeMs, 1e-6);
            Assert.AreEqual(5_333.333333333333, profile.CruiseTimeMs, 1e-6);
            Assert.AreEqual(22_795.588319612438, profile.DecelTimeMs, 1e-6);
            Assert.AreEqual(36_705.99387597801, profile.DurationMs, 1e-6);
            Assert.AreEqual(149_597_870_700.0, profile.AccelDistance, 1e-3);
            Assert.AreEqual(2_393_565_931_200.0, profile.CruiseDistance, 1e-2);
            Assert.AreEqual(448_793_612_100.0, profile.DecelDistance, 1e-3);
            Assert.AreEqual(56.5, profile.WarpDropoutSpeedMs, 1e-12);
        }

        [Test]
        public void ShortWarpProfile_MatchesJsGolden()
        {
            var frigate = new SpaceEntity
            {
                Id = 2,
                Kind = EntityKind.Ship,
                Stats = new ShipMovementStats { MaxVelocityMs = 365, WarpSpeedAu = 5, Radius = 44 },
                Position = double3.zero,
                Direction = new double3(0, 0, 1),
            };
            WarpState profile = WarpMath.BuildWarpProfile(
                frigate, new double3(0, 0, 250_000), 0, 5, 0, decelGraceMs: 0);

            Assert.NotNull(profile);
            Assert.AreEqual(WarpProfileType.Short, profile.ProfileType);
            Assert.AreEqual(250_000.0, profile.TotalDistance, 1e-6);
            Assert.AreEqual(312_500.0, profile.MaxWarpSpeedMs, 1e-6);
            Assert.AreEqual(2_208.584367144899, profile.AccelTimeMs, 1e-6);
            Assert.AreEqual(4_828.313737302301, profile.DecelTimeMs, 1e-6);
            Assert.AreEqual(7_036.8981044472, profile.DurationMs, 1e-6);
            Assert.AreEqual(100.0, profile.WarpDropoutSpeedMs, 1e-12);
        }

        [Test]
        public void WarpProgress_MatchesJsGolden()
        {
            SpaceEntity ship = MakeBattleship();
            double3 destination = new double3(1000 + 20 * Au, -2000, 3000);
            WarpState profile = WarpMath.BuildWarpProfile(ship, destination, 0, 3, 0, decelGraceMs: 0);

            WarpProgress s1 = WarpMath.GetWarpProgress(profile, 500);
            Assert.IsFalse(s1.Complete);
            Assert.AreEqual(4.4816890703380645, s1.Traveled, 1e-9);
            Assert.AreEqual(13.445067211014194, s1.Speed, 1e-9);

            WarpProgress s2 = WarpMath.GetWarpProgress(profile, 2000);
            Assert.IsFalse(s2.Complete);
            Assert.AreEqual(403.4287934927351, s2.Traveled, 1e-8);
            Assert.AreEqual(1210.2863804782053, s2.Speed, 1e-8);

            WarpProgress s3 = WarpMath.GetWarpProgress(profile, 5000);
            Assert.IsFalse(s3.Complete);
            Assert.AreEqual(3_269_017.3724721107, s3.Traveled, 1e-4);
            Assert.AreEqual(9_807_052.117416332, s3.Speed, 1e-4);

            WarpProgress s4 = WarpMath.GetWarpProgress(profile, 60_000);
            Assert.IsTrue(s4.Complete);
            Assert.AreEqual(profile.TotalDistance, s4.Traveled, 1e-3);
            Assert.AreEqual(0.0, s4.Speed, 1e-12);
        }

        [Test]
        public void Integrator_MatchesJsGolden()
        {
            VelocityIntegration result = MovementIntegrator.IntegrateVelocityTowardTarget(
                new double3(100, 20, -40),
                new double3(0, 0, 250),
                10.573,
                0.1);

            Assert.AreEqual(99.05865331771787, result.NextVelocity.x, 1e-12);
            Assert.AreEqual(19.811730663543575, result.NextVelocity.y, 1e-12);
            Assert.AreEqual(-37.270094621381816, result.NextVelocity.z, 1e-12);
            Assert.AreEqual(9.952858471768954, result.PositionDelta.x, 1e-12);
            Assert.AreEqual(1.9905716943537908, result.PositionDelta.y, 1e-12);
            Assert.AreEqual(-3.8632895681299644, result.PositionDelta.z, 1e-12);
            Assert.AreEqual(0.9905865331771787, result.Decay, 1e-15);
        }

        [Test]
        public void PendingWarpGate_MatchesJsGolden()
        {
            var ship = new SpaceEntity
            {
                Id = 3,
                Stats = new ShipMovementStats
                {
                    // JS golden used alignTime 3.4 s; mass * inertia chosen to match:
                    // ln(4) * m * i / 1e6 = 3.4  =>  m * i = 2_452_622.58...
                    MassKg = 2_452_622.5773094552,
                    InertiaModifier = 1.0,
                    MaxVelocityMs = 365,
                    WarpSpeedAu = 5,
                },
                Position = double3.zero,
                Direction = new double3(1, 0, 0),
                Velocity = new double3(300, 6, 0),
            };
            var pending = new PendingWarp
            {
                RequestedAtMs = 0,
                TargetPoint = new double3(5 * Au, 0, 0),
            };

            PendingWarpReadiness aligned = WarpMath.EvaluatePendingWarp(ship, pending, 1000);
            Assert.IsTrue(aligned.Ready);
            Assert.AreEqual(1.1457628381751443, aligned.Degrees, 1e-9);
            Assert.AreEqual(0.8220821753457526, aligned.ActualSpeedFraction, 1e-12);

            ship.Velocity = new double3(0, 0, 300);
            PendingWarpReadiness misaligned = WarpMath.EvaluatePendingWarp(ship, pending, 1000);
            Assert.IsFalse(misaligned.Ready);
            Assert.AreEqual(90.0, misaligned.Degrees, 1e-9);

            PendingWarpReadiness forced = WarpMath.EvaluatePendingWarp(ship, pending, 3701);
            Assert.IsTrue(forced.Ready);
            Assert.IsTrue(forced.Forced);
        }

        [Test]
        public void AlignTimeFormula_MatchesJsGolden()
        {
            // Rifter: 1,067,000 kg, inertia 3.19 => ln(4) * m * i / 1e6
            double alignTime = MovementIntegrator.CalculateAlignTimeSeconds(1_067_000, 3.19);
            Assert.AreEqual(4.718571705774606, alignTime, 1e-12);
        }

        [Test]
        public void WarpStopDistances_MatchJsGolden()
        {
            var ship = new SpaceEntity { Stats = new ShipMovementStats { Radius = 44 } };
            Assert.AreEqual(7_000_088.0, WarpMath.GetWarpStopDistanceForTarget(ship, EntityKind.Planet, 6_000_000), 1e-9);
            Assert.AreEqual(305_000_088.0, WarpMath.GetWarpStopDistanceForTarget(ship, EntityKind.Sun, 300_000_000), 1e-9);
            Assert.AreEqual(25_088.0, WarpMath.GetWarpStopDistanceForTarget(ship, EntityKind.Station, 25_000), 1e-9);
            Assert.AreEqual(2_588.0, WarpMath.GetWarpStopDistanceForTarget(ship, EntityKind.Stargate, 5_000), 1e-9);
            Assert.AreEqual(2_588.0, WarpMath.GetWarpStopDistanceForTarget(ship, EntityKind.AsteroidBelt, 100), 1e-9);
            Assert.AreEqual(20_088.0, WarpMath.GetWarpStopDistanceForTarget(ship, EntityKind.Ship, 300, 20_000), 1e-9);
        }
    }
}
