using NUnit.Framework;
using Unity.Mathematics;

namespace EveJs.Movement.Tests
{
    /// <summary>
    /// Parity tests against goldens produced by EXTRACTING and executing the real
    /// function bodies from server/src/space/runtime.js and combat/damage.js
    /// (generator: unity/tools/generateGoldens2.js — brace-matches the named
    /// functions out of the repo source and runs them in Node).
    /// </summary>
    public class ReferenceParityTests2
    {
        private static SpaceEntity MakeFrigate()
        {
            return new SpaceEntity
            {
                Id = 1,
                Kind = EntityKind.Ship,
                Stats = new ShipMovementStats
                {
                    MassKg = 1_067_000,
                    InertiaModifier = 3.19,
                    MaxVelocityMs = 365,
                    WarpSpeedAu = 5,
                    Radius = 44,
                },
                Position = double3.zero,
                Velocity = double3.zero,
                Direction = new double3(1, 0, 0),
            };
        }

        private const double FrigateTau = 3.40373; // 1_067_000 * 3.19 / 1e6

        [Test]
        public void TurnModel_MatchesExtractedJs()
        {
            TurnStep bigTurn = MovementIntegrator.RotateDirectionToward(
                new double3(1, 0, 0), new double3(0, 0, 1), 0.1, FrigateTau, 0.8);
            Assert.IsFalse(bigTurn.Snapped);
            Assert.AreEqual(90.0, bigTurn.Degrees, 1e-9);
            Assert.AreEqual(0.9781476007338057, bigTurn.Direction.x, 1e-12);
            Assert.AreEqual(0.0, bigTurn.Direction.y, 1e-12);
            Assert.AreEqual(0.20791169081775931, bigTurn.Direction.z, 1e-12);

            double3 smallTarget = math.normalize(new double3(1, 0.03, 0));
            TurnStep smallSnap = MovementIntegrator.RotateDirectionToward(
                new double3(1, 0, 0), smallTarget, 0.1, FrigateTau, 0.8);
            Assert.IsTrue(smallSnap.Snapped);
            Assert.AreEqual(0.9995503035223668, smallSnap.Direction.x, 1e-12);
            Assert.AreEqual(0.029986509105671005, smallSnap.Direction.y, 1e-12);

            TurnStep restSnap = MovementIntegrator.RotateDirectionToward(
                new double3(1, 0, 0), new double3(0, 0, 1), 0.1, FrigateTau, 0.05);
            Assert.IsTrue(restSnap.Snapped);
            Assert.AreEqual(1.0, restSnap.Direction.z, 1e-12);
        }

        [Test]
        public void GotoTrajectory_MatchesExtractedJs()
        {
            SpaceEntity entity = MakeFrigate();
            entity.Mode = BallMode.Goto;
            entity.SpeedFraction = 1;
            entity.TargetPoint = new double3(100_000, 20_000, -50_000);

            for (int tick = 1; tick <= 50; tick++)
            {
                MovementSteering.AdvanceGoto(entity, 0.1);
                if (tick == 1)
                {
                    Assert.AreEqual(0.46748769851964056, entity.Position.x, 1e-10);
                    Assert.AreEqual(0.09349753970392793, entity.Position.y, 1e-10);
                    Assert.AreEqual(-0.23374384925982028, entity.Position.z, 1e-10);
                    Assert.AreEqual(9.304195803534867, entity.Velocity.x, 1e-10);
                }
                else if (tick == 10)
                {
                    Assert.AreEqual(42.90512162030848, entity.Position.x, 1e-9);
                    Assert.AreEqual(81.8100904562184, entity.Velocity.x, 1e-9);
                    Assert.AreEqual(16.36201809124369, entity.Velocity.y, 1e-9);
                    Assert.AreEqual(-40.9050452281092, entity.Velocity.z, 1e-9);
                }
                else if (tick == 50)
                {
                    Assert.AreEqual(764.7434307843426, entity.Position.x, 1e-8);
                    Assert.AreEqual(152.94868615686863, entity.Position.y, 1e-8);
                    Assert.AreEqual(-382.3717153921713, entity.Position.z, 1e-8);
                    Assert.AreEqual(247.39902203168901, entity.Velocity.x, 1e-9);
                }
            }
        }

        [Test]
        public void OrbitTrajectory_MatchesExtractedJs()
        {
            SpaceEntity entity = MakeFrigate();
            entity.Position = new double3(20_000, 3_000, 0);
            entity.Velocity = new double3(0, 0, 120);
            entity.Direction = new double3(0, 0, 1);
            entity.Mode = BallMode.Orbit;
            entity.OrbitDistance = 5_000;
            entity.OrbitNormal = new double3(0, 1, 0);
            var target = new SpaceEntity
            {
                Id = 2,
                Kind = EntityKind.Ship,
                Stats = new ShipMovementStats { Radius = 100 },
                Position = double3.zero,
            };

            for (int tick = 1; tick <= 100; tick++)
            {
                MovementSteering.AdvanceOrbit(entity, target, 0.1);
                if (tick == 1)
                {
                    Assert.AreEqual(19999.684946263606, entity.Position.x, 1e-8);
                    Assert.AreEqual(2999.952741939541, entity.Position.y, 1e-8);
                    Assert.AreEqual(11.400665339953399, entity.Position.z, 1e-8);
                    Assert.AreEqual(-6.2703717367182605, entity.Velocity.x, 1e-10);
                    Assert.AreEqual(108.0717138727357, entity.Velocity.z, 1e-9);
                }
                else if (tick == 25)
                {
                    Assert.AreEqual(19842.542531422303, entity.Position.x, 1e-7);
                    Assert.AreEqual(-112.3409822360765, entity.Velocity.x, 1e-9);
                    Assert.AreEqual(-94.58900589933106, entity.Velocity.z, 1e-9);
                }
                else if (tick == 100)
                {
                    Assert.AreEqual(18501.018109724315, entity.Position.x, 1e-6);
                    Assert.AreEqual(2779.9043157543065, entity.Position.y, 1e-6);
                    Assert.AreEqual(-1567.638893111458, entity.Position.z, 1e-6);
                    Assert.AreEqual(-217.954861900217, entity.Velocity.x, 1e-8);
                    Assert.AreEqual(-260.0145718278599, entity.Velocity.z, 1e-8);
                    Assert.AreEqual(1.0, entity.OrbitNormal.y, 1e-12);
                }
            }
        }

        [Test]
        public void FollowTrajectory_MatchesExtractedJs()
        {
            SpaceEntity entity = MakeFrigate();
            entity.Position = new double3(60_000, 0, 0);
            entity.Mode = BallMode.Follow;
            entity.FollowRange = 7_500;
            var target = new SpaceEntity
            {
                Id = 2,
                Kind = EntityKind.Ship,
                Stats = new ShipMovementStats { Radius = 100 },
                Position = double3.zero,
                Velocity = new double3(0, 0, 80),
            };

            for (int tick = 1; tick <= 100; tick++)
            {
                target.Position = new double3(0, 0, 80 * 0.1 * tick);
                MovementSteering.AdvanceFollow(entity, target, 0.1);
                if (tick == 1)
                {
                    Assert.AreEqual(59999.46903604618, entity.Position.x, 1e-8);
                    Assert.AreEqual(-10.567534945997124, entity.Velocity.x, 1e-10);
                }
                else if (tick == 50)
                {
                    Assert.AreEqual(59131.422409041996, entity.Position.x, 1e-7);
                    Assert.AreEqual(-280.9883042972665, entity.Velocity.x, 1e-9);
                    Assert.AreEqual(1.1834353107932876, entity.Velocity.z, 1e-10);
                }
                else if (tick == 100)
                {
                    Assert.AreEqual(57526.599466465224, entity.Position.x, 1e-7);
                    Assert.AreEqual(13.422443728981296, entity.Position.z, 1e-8);
                    Assert.AreEqual(-345.64607041329197, entity.Velocity.x, 1e-9);
                    Assert.AreEqual(3.3824786775600035, entity.Velocity.z, 1e-10);
                }
            }
        }

        [Test]
        public void MissileSweptImpact_MatchesExtractedJs()
        {
            MissileSweptImpact hit = MissileMath.ResolveSweptImpact(
                double3.zero,
                new double3(6000, 0, 0),
                new double3(500, 40, 0),
                new double3(520, 40, 0),
                60,
                0.1);
            Assert.IsTrue(hit.ImpactOccurred);
            Assert.AreEqual(MissileCollisionReason.RelativeSweep, hit.CollisionReason);
            Assert.AreEqual(0.078496, hit.ImpactTimeSeconds, 1e-12);
            Assert.AreEqual(78.496, hit.ImpactTimeMs, 1e-12);
            Assert.AreEqual(0.086207, hit.ClosestTimeSeconds, 1e-12);
            Assert.AreEqual(441.597448, hit.StartSurfaceDistance, 1e-12);
            Assert.AreEqual(0.0, hit.ClosestSurfaceDistance, 1e-12);
            Assert.AreEqual(471.0, hit.MissileImpactPosition.x, 1e-12);
            Assert.AreEqual(515.7, hit.TargetImpactPosition.x, 1e-12);

            MissileSweptImpact miss = MissileMath.ResolveSweptImpact(
                double3.zero,
                new double3(6000, 0, 0),
                new double3(500, 400, 0),
                new double3(500, 400, 0),
                60,
                0.1);
            Assert.IsFalse(miss.ImpactOccurred);
            Assert.AreEqual(0.083333, miss.ClosestTimeSeconds, 1e-12);
            Assert.AreEqual(580.312424, miss.StartSurfaceDistance, 1e-12);
            Assert.AreEqual(340.0, miss.ClosestSurfaceDistance, 1e-12);

            MissileSweptImpact inside = MissileMath.ResolveSweptImpact(
                double3.zero,
                new double3(6000, 0, 0),
                new double3(10, 0, 0),
                new double3(10, 0, 0),
                60,
                0.1);
            Assert.IsTrue(inside.ImpactOccurred);
            Assert.AreEqual(MissileCollisionReason.AlreadyInsideRadius, inside.CollisionReason);
            Assert.AreEqual(0.0, inside.ImpactTimeSeconds, 1e-12);
        }

        [Test]
        public void MissileFlight_MatchesExtractedJs()
        {
            var missile = new SpaceEntity
            {
                Id = 10,
                Kind = EntityKind.Missile,
                Stats = new ShipMovementStats { MaxVelocityMs = 6000, Radius = 5 },
                Position = double3.zero,
                Direction = new double3(1, 0, 0),
                LaunchedAtMs = 100,
                ExpiresAtMs = 10_000,
            };
            var target = new SpaceEntity
            {
                Id = 11,
                Kind = EntityKind.Ship,
                Stats = new ShipMovementStats { Radius = 60 },
                Position = new double3(2000, 0, 0),
                Velocity = new double3(0, 0, 150),
            };

            for (int tick = 1; tick <= 5; tick++)
            {
                double nowMs = tick * 100;
                target.Position = new double3(2000, 0, 150 * 0.1 * (tick - 1));
                MissileMath.AdvanceMissileMovement(missile, target, 0.1, nowMs);

                if (tick == 1)
                {
                    // Launched exactly at step end: no distance covered yet.
                    Assert.AreEqual(0.0, missile.Position.x, 1e-12);
                    Assert.AreEqual(6000.0, missile.Velocity.x, 1e-12);
                    Assert.IsFalse(missile.PendingGeometryImpact);
                }
                else if (tick == 2)
                {
                    Assert.AreEqual(599.9831257118807, missile.Position.x, 1e-9);
                    Assert.AreEqual(4.499873442839106, missile.Position.z, 1e-10);
                    Assert.AreEqual(5999.831257118807, missile.Velocity.x, 1e-9);
                    Assert.AreEqual(44.99873442839105, missile.Velocity.z, 1e-9);
                }
                else if (tick == 4)
                {
                    Assert.AreEqual(1799.4741990929988, missile.Position.x, 1e-9);
                    Assert.AreEqual(37.58827976572199, missile.Position.z, 1e-9);
                    Assert.IsFalse(missile.PendingGeometryImpact);
                }
                else if (tick == 5)
                {
                    Assert.IsTrue(missile.PendingGeometryImpact);
                    Assert.AreEqual(1940.2, missile.Position.x, 1e-12);
                    Assert.AreEqual(53.3, missile.Position.z, 1e-12);
                    Assert.AreEqual(423.599, missile.PendingGeometryImpactAtMs, 1e-9);
                    Assert.AreEqual(0.0, missile.Velocity.x, 1e-12);
                }
            }
        }

        [Test]
        public void PassiveRecharge_MatchesExtractedJs()
        {
            Assert.AreEqual(0.27497993000827586, DamageModel.AdvancePassiveRechargeRatio(0.25, 10, 1000), 1e-15);
            Assert.AreEqual(0.35474404416467203, DamageModel.AdvancePassiveRechargeRatio(0.01, 100, 625), 1e-15);
            Assert.AreEqual(1.0, DamageModel.SettlePassiveRechargeRatio(0.99992, 6750), 1e-15);
            Assert.AreEqual(0.99, DamageModel.SettlePassiveRechargeRatio(0.99, 6750), 1e-15);
            Assert.AreEqual(0.0, DamageModel.AdvancePassiveRechargeRatio(0, 10, 1000), 1e-15);
        }

        private static SpaceEntity MakeDamageTarget()
        {
            return new SpaceEntity
            {
                Id = 20,
                Kind = EntityKind.Ship,
                Damage = new DamageProfile
                {
                    ShieldCapacity = 500,
                    ArmorHP = 400,
                    StructureHP = 350,
                    ShieldResonances = new LayerResonances { Em = 1.0, Thermal = 0.8, Kinetic = 0.6, Explosive = 0.5 },
                    ArmorResonances = new LayerResonances { Em = 0.5, Thermal = 0.65, Kinetic = 0.75, Explosive = 0.9 },
                    StructureResonances = LayerResonances.NoResists,
                },
                Condition = ConditionState.Pristine,
            };
        }

        [Test]
        public void DamageApplication_MatchesExtractedJs()
        {
            SpaceEntity shieldOnly = MakeDamageTarget();
            DamageResult r1 = DamageModel.ApplyDamage(shieldOnly, new DamageVector(100, 50, 50, 0));
            Assert.IsTrue(r1.Success);
            Assert.AreEqual(330.0, r1.ShieldAfter, 1e-9);
            Assert.AreEqual(400.0, r1.ArmorAfter, 1e-9);
            Assert.AreEqual(0.66, shieldOnly.Condition.ShieldCharge, 1e-12);
            Assert.IsFalse(r1.Destroyed);

            SpaceEntity breakthrough = MakeDamageTarget();
            DamageResult r2 = DamageModel.ApplyDamage(breakthrough, new DamageVector(400, 300, 200, 100));
            Assert.AreEqual(0.0, r2.ShieldAfter, 1e-9);
            Assert.AreEqual(156.975309, r2.ArmorAfter, 1e-5);
            Assert.AreEqual(0.0, breakthrough.Condition.ShieldCharge, 1e-12);
            Assert.AreEqual(0.607562, breakthrough.Condition.ArmorDamage, 1e-12);
            Assert.AreEqual(0.0, breakthrough.Condition.Damage, 1e-12);
            Assert.IsFalse(r2.Destroyed);

            SpaceEntity overkill = MakeDamageTarget();
            DamageResult r3 = DamageModel.ApplyDamage(overkill, new DamageVector(2000, 2000, 2000, 2000));
            Assert.AreEqual(0.0, r3.StructureAfter, 1e-9);
            Assert.AreEqual(1.0, overkill.Condition.Damage, 1e-12);
            Assert.AreEqual(1.0, overkill.Condition.ArmorDamage, 1e-12);
            Assert.IsTrue(r3.Destroyed);
        }

        [Test]
        public void UndockMovement_MatchesExtractedJs()
        {
            SpaceEntity entity = MakeFrigate();
            entity.Position = new double3(5000, 100, -300);
            SpaceSimulation.ApplyUndockMovement(entity, new double3(0, 0, -1), 1);

            Assert.AreEqual(BallMode.Goto, entity.Mode);
            Assert.AreEqual(1.0, entity.SpeedFraction, 1e-12);
            Assert.AreEqual(-1.0, entity.Direction.z, 1e-12);
            Assert.AreEqual(5000.0, entity.TargetPoint.x, 1e-9);
            Assert.AreEqual(100.0, entity.TargetPoint.y, 1e-9);
            Assert.AreEqual(-10000000000000300.0, entity.TargetPoint.z, 1.0);
            Assert.AreEqual(0.0, math.length(entity.Velocity), 1e-12);
        }
    }
}
