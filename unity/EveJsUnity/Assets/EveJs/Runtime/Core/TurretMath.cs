using System;
using Unity.Mathematics;

namespace EveJs.Movement
{
    /// <summary>A turret's shot-relevant dogma (combat/laserTurrets.js weaponSnapshot).</summary>
    [Serializable]
    public struct TurretWeapon
    {
        /// <summary>Raw per-shot damage before the quality roll.</summary>
        public DamageVector RawShotDamage;

        /// <summary>Tracking speed in rad/s (dogma: trackingSpeed).</summary>
        public double TrackingSpeed;

        /// <summary>Signature resolution in meters (dogma: optimalSigRadius).</summary>
        public double OptimalSigRadius;

        /// <summary>Optimal range in meters.</summary>
        public double OptimalRange;

        /// <summary>Falloff in meters.</summary>
        public double Falloff;
    }

    /// <summary>Outcome of one turret shot (laserTurrets.js resolveTurretShot).</summary>
    public readonly struct TurretShotResult
    {
        public readonly bool Hit;
        public readonly bool Wrecking;
        public readonly double Quality;
        public readonly double ChanceToHit;
        public readonly double Roll;
        public readonly double SurfaceDistance;
        public readonly double AngularVelocity;
        public readonly double TargetSignatureRadius;
        public readonly double TrackingTerm;
        public readonly double RangeTerm;
        public readonly DamageVector ShotDamage;

        public TurretShotResult(
            bool hit, bool wrecking, double quality, double chanceToHit, double roll,
            double surfaceDistance, double angularVelocity, double targetSignatureRadius,
            double trackingTerm, double rangeTerm, in DamageVector shotDamage)
        {
            Hit = hit;
            Wrecking = wrecking;
            Quality = quality;
            ChanceToHit = chanceToHit;
            Roll = roll;
            SurfaceDistance = surfaceDistance;
            AngularVelocity = angularVelocity;
            TargetSignatureRadius = targetSignatureRadius;
            TrackingTerm = trackingTerm;
            RangeTerm = rangeTerm;
            ShotDamage = shotDamage;
        }
    }

    /// <summary>
    /// EVE turret hit math, ported from server/src/space/combat/laserTurrets.js.
    /// Chance to hit = 0.5 ^ (trackingTerm² + rangeTerm²) with
    ///   trackingTerm = (angularVelocity · sigResolution) / (trackingSpeed · targetSig)
    ///   rangeTerm    = max(0, distance − optimal) / falloff
    /// A roll under 1% is a wrecking shot (3× damage); otherwise damage scales by
    /// quality = 0.49 + roll.
    /// </summary>
    public static class TurretMath
    {
        private static double Round6(double value)
        {
            return Math.Round(value * 1e6, MidpointRounding.AwayFromZero) / 1e6;
        }

        /// <summary>Surface-to-surface distance (both radii subtracted).</summary>
        public static double GetSurfaceDistance(SpaceEntity source, SpaceEntity target)
        {
            return math.max(
                0.0,
                math.distance(target.Position, source.Position)
                    - math.max(0.0, source.Stats.Radius)
                    - math.max(0.0, target.Stats.Radius));
        }

        /// <summary>Angular (transversal) velocity of the target as seen from the
        /// source, in rad/s (laserTurrets.js getAngularVelocity).</summary>
        public static double GetAngularVelocity(SpaceEntity source, SpaceEntity target)
        {
            double3 relativePosition = target.Position - source.Position;
            double centerDistance = math.max(math.length(relativePosition), 1.0);
            double3 relativeVelocity = target.Velocity - source.Velocity;
            double3 radialUnit = relativePosition / centerDistance;
            double radialSpeed = math.dot(relativeVelocity, radialUnit);
            double3 tangentialVelocity = relativeVelocity - radialUnit * radialSpeed;
            return math.length(tangentialVelocity) / centerDistance;
        }

        public static double GetTargetSignatureRadius(SpaceEntity entity)
        {
            double signatureRadius = math.max(0.0, entity.Stats.SignatureRadius);
            if (signatureRadius > 0.0)
            {
                return signatureRadius;
            }
            return math.max(1.0, entity.Stats.Radius);
        }

        private static DamageVector ScaleDamage(in DamageVector vector, double scale)
        {
            return new DamageVector(
                Round6(vector.Em * scale),
                Round6(vector.Thermal * scale),
                Round6(vector.Kinetic * scale),
                Round6(vector.Explosive * scale));
        }

        /// <summary>laserTurrets.js resolveTurretShot. Pass a random value in [0,1)
        /// (injectable for determinism and parity testing).</summary>
        public static TurretShotResult ResolveTurretShot(
            SpaceEntity attacker,
            SpaceEntity target,
            in TurretWeapon weapon,
            double randomValue)
        {
            DamageVector rawDamage = weapon.RawShotDamage;
            double surfaceDistance = GetSurfaceDistance(attacker, target);
            double angularVelocity = GetAngularVelocity(attacker, target);
            double targetSignatureRadius = GetTargetSignatureRadius(target);
            double trackingSpeed = math.max(0.0, weapon.TrackingSpeed);
            double optimalSigRadius = math.max(1.0, weapon.OptimalSigRadius > 0 ? weapon.OptimalSigRadius : 40_000.0);
            double optimalRange = math.max(0.0, weapon.OptimalRange);
            double falloff = math.max(0.0, weapon.Falloff);

            double trackingTerm = trackingSpeed > 0.0
                ? angularVelocity * optimalSigRadius / (trackingSpeed * math.max(targetSignatureRadius, 1.0))
                : double.PositiveInfinity;
            double rangeTerm = 0.0;
            if (surfaceDistance > optimalRange)
            {
                rangeTerm = falloff > 0.0
                    ? (surfaceDistance - optimalRange) / falloff
                    : double.PositiveInfinity;
            }

            double hitChance = double.IsFinite(trackingTerm) && double.IsFinite(rangeTerm)
                ? math.clamp(Math.Pow(0.5, trackingTerm * trackingTerm + rangeTerm * rangeTerm), 0.0, 1.0)
                : 0.0;
            double roll = math.clamp(randomValue, 0.0, 0.999999999);

            double roundedTracking = double.IsFinite(trackingTerm) ? Round6(trackingTerm) : trackingTerm;
            double roundedRange = double.IsFinite(rangeTerm) ? Round6(rangeTerm) : rangeTerm;

            if (rawDamage.Sum <= 0.0 || roll > hitChance)
            {
                return new TurretShotResult(
                    hit: false,
                    wrecking: false,
                    quality: 0.0,
                    chanceToHit: Round6(hitChance),
                    roll: Round6(roll),
                    surfaceDistance: Round6(surfaceDistance),
                    angularVelocity: Round6(angularVelocity),
                    targetSignatureRadius: Round6(targetSignatureRadius),
                    trackingTerm: roundedTracking,
                    rangeTerm: roundedRange,
                    shotDamage: default);
            }

            bool wrecking = roll < 0.01;
            double quality = wrecking ? 3.0 : Round6(0.49 + roll);

            return new TurretShotResult(
                hit: true,
                wrecking: wrecking,
                quality: quality,
                chanceToHit: Round6(hitChance),
                roll: Round6(roll),
                surfaceDistance: Round6(surfaceDistance),
                angularVelocity: Round6(angularVelocity),
                targetSignatureRadius: Round6(targetSignatureRadius),
                trackingTerm: roundedTracking,
                rangeTerm: roundedRange,
                shotDamage: ScaleDamage(rawDamage, quality));
        }
    }
}
