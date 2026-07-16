using System;
using Unity.Mathematics;

namespace EveJs.Movement
{
    /// <summary>EM/Thermal/Kinetic/Explosive damage amounts (combat/damage.js damage vector).</summary>
    [Serializable]
    public struct DamageVector
    {
        public double Em;
        public double Thermal;
        public double Kinetic;
        public double Explosive;

        public DamageVector(double em, double thermal, double kinetic, double explosive)
        {
            Em = math.max(0.0, em);
            Thermal = math.max(0.0, thermal);
            Kinetic = math.max(0.0, kinetic);
            Explosive = math.max(0.0, explosive);
        }

        public double Sum => math.max(0.0, Em) + math.max(0.0, Thermal) + math.max(0.0, Kinetic) + math.max(0.0, Explosive);
    }

    /// <summary>Per-damage-type resonances for one layer (1 = no resist, 0.5 = 50% resist).</summary>
    [Serializable]
    public struct LayerResonances
    {
        public double Em;
        public double Thermal;
        public double Kinetic;
        public double Explosive;

        public static LayerResonances NoResists => new LayerResonances { Em = 1, Thermal = 1, Kinetic = 1, Explosive = 1 };
    }

    /// <summary>
    /// Health capacities and resists — the damage-relevant dogma of a hull
    /// (shieldCapacity, armorHP, structure hp, *DamageResonance attributes).
    /// All-zero capacities = not damageable (scenery).
    /// </summary>
    [Serializable]
    public struct DamageProfile
    {
        public double ShieldCapacity;
        public double ArmorHP;
        public double StructureHP;

        /// <summary>Shield recharge time in milliseconds (dogma shieldRechargeRate).</summary>
        public double ShieldRechargeRateMs;

        public LayerResonances ShieldResonances;
        public LayerResonances ArmorResonances;
        public LayerResonances StructureResonances;

        public bool IsDamageable => ShieldCapacity > 0 || ArmorHP > 0 || StructureHP > 0;

        public static DamageProfile None => default;

        public static DamageProfile Simple(double shield, double armor, double structure, double shieldRechargeMs = 0)
        {
            return new DamageProfile
            {
                ShieldCapacity = math.max(0.0, shield),
                ArmorHP = math.max(0.0, armor),
                StructureHP = math.max(0.0, structure),
                ShieldRechargeRateMs = math.max(0.0, shieldRechargeMs),
                ShieldResonances = LayerResonances.NoResists,
                ArmorResonances = LayerResonances.NoResists,
                StructureResonances = LayerResonances.NoResists,
            };
        }
    }

    /// <summary>
    /// Current health condition, stored exactly like the server's conditionState:
    /// shieldCharge is a FILL ratio; armorDamage/damage are DAMAGE ratios.
    /// </summary>
    [Serializable]
    public struct ConditionState
    {
        /// <summary>0..1 shield fill (1 = full shields).</summary>
        public double ShieldCharge;

        /// <summary>0..1 armor damage taken (0 = undamaged).</summary>
        public double ArmorDamage;

        /// <summary>0..1 structure damage taken (0 = undamaged; 1 = destroyed).</summary>
        public double Damage;

        public static ConditionState Pristine => new ConditionState { ShieldCharge = 1, ArmorDamage = 0, Damage = 0 };
    }

    /// <summary>Result of applying a damage vector (combat/damage.js applyDamageToEntity).</summary>
    public readonly struct DamageResult
    {
        public readonly bool Success;
        public readonly double ShieldAfter;
        public readonly double ArmorAfter;
        public readonly double StructureAfter;
        public readonly bool Destroyed;

        public DamageResult(bool success, double shieldAfter, double armorAfter, double structureAfter, bool destroyed)
        {
            Success = success;
            ShieldAfter = shieldAfter;
            ArmorAfter = armorAfter;
            StructureAfter = structureAfter;
            Destroyed = destroyed;
        }
    }

    /// <summary>
    /// The EVE damage and passive-recharge model, ported from
    /// server/src/space/combat/damage.js and runtime.js.
    /// Damage flows shield → armor → structure; each layer applies its resonances
    /// to the remaining raw damage and consumes it proportionally across types.
    /// </summary>
    public static class DamageModel
    {
        private static double Round6(double value)
        {
            return Math.Round(value * 1e6, MidpointRounding.AwayFromZero) / 1e6;
        }

        private static double LayerHP(double capacity, double fillRatio)
        {
            return capacity > 0 ? capacity * math.clamp(fillRatio, 0.0, 1.0) : 0.0;
        }

        public static double CurrentShieldHP(SpaceEntity entity)
            => LayerHP(entity.Damage.ShieldCapacity, entity.Condition.ShieldCharge);

        public static double CurrentArmorHP(SpaceEntity entity)
            => LayerHP(entity.Damage.ArmorHP, 1.0 - entity.Condition.ArmorDamage);

        public static double CurrentStructureHP(SpaceEntity entity)
            => LayerHP(entity.Damage.StructureHP, 1.0 - entity.Condition.Damage);

        private static double EffectiveDamage(in DamageVector raw, in LayerResonances resonances)
        {
            return raw.Em * math.max(0.0, resonances.Em)
                + raw.Thermal * math.max(0.0, resonances.Thermal)
                + raw.Kinetic * math.max(0.0, resonances.Kinetic)
                + raw.Explosive * math.max(0.0, resonances.Explosive);
        }

        /// <summary>combat/damage.js applyDamageToEntity — mutates entity.Condition.</summary>
        public static DamageResult ApplyDamage(SpaceEntity entity, in DamageVector rawDamage)
        {
            if (entity == null || !entity.Damage.IsDamageable)
            {
                return new DamageResult(false, 0, 0, 0, false);
            }

            DamageProfile profile = entity.Damage;
            double shieldHP = CurrentShieldHP(entity);
            double armorHP = CurrentArmorHP(entity);
            double structureHP = CurrentStructureHP(entity);

            var remaining = new DamageVector(rawDamage.Em, rawDamage.Thermal, rawDamage.Kinetic, rawDamage.Explosive);

            shieldHP = ConsumeLayer(profile.ShieldCapacity, shieldHP, profile.ShieldResonances, ref remaining);
            armorHP = ConsumeLayer(profile.ArmorHP, armorHP, profile.ArmorResonances, ref remaining);
            structureHP = ConsumeLayer(profile.StructureHP, structureHP, profile.StructureResonances, ref remaining);

            // Condition ratios are rounded to 6 decimals, exactly like the server.
            entity.Condition = new ConditionState
            {
                ShieldCharge = profile.ShieldCapacity > 0
                    ? Round6(math.clamp(shieldHP / profile.ShieldCapacity, 0.0, 1.0))
                    : 0.0,
                ArmorDamage = profile.ArmorHP > 0
                    ? Round6(1.0 - math.clamp(armorHP / profile.ArmorHP, 0.0, 1.0))
                    : 0.0,
                Damage = profile.StructureHP > 0
                    ? Round6(1.0 - math.clamp(structureHP / profile.StructureHP, 0.0, 1.0))
                    : 1.0,
            };

            bool destroyed = profile.StructureHP > 0 && structureHP <= 1e-9 && rawDamage.Sum > 0;
            return new DamageResult(true, shieldHP, armorHP, structureHP, destroyed);
        }

        private static double ConsumeLayer(
            double maxHP,
            double currentHP,
            in LayerResonances resonances,
            ref DamageVector remaining)
        {
            if (maxHP <= 0 || currentHP <= 0 || remaining.Sum <= 0)
            {
                return currentHP;
            }

            double effectiveRemaining = EffectiveDamage(remaining, resonances);
            if (effectiveRemaining <= 0)
            {
                return currentHP;
            }

            if (effectiveRemaining <= currentHP + 1e-9)
            {
                double applied = effectiveRemaining;
                remaining = default;
                return math.max(0.0, currentHP - applied);
            }

            double consumedFraction = currentHP / effectiveRemaining;
            remaining = new DamageVector(
                remaining.Em - remaining.Em * consumedFraction,
                remaining.Thermal - remaining.Thermal * consumedFraction,
                remaining.Kinetic - remaining.Kinetic * consumedFraction,
                remaining.Explosive - remaining.Explosive * consumedFraction);
            return 0.0;
        }

        // ------------------------------------------------------------------
        // Passive recharge (runtime.js advancePassiveRechargeRatio /
        // settlePassiveRechargeRatio) — CCP's published capacitor/shield curve.
        // ------------------------------------------------------------------

        /// <summary>Units below full at which the asymptotic curve snaps to 1
        /// (runtime.js PASSIVE_RECHARGE_FULL_SNAP_UNITS).</summary>
        public const double PassiveRechargeFullSnapUnits = 1.0;

        /// <summary>
        /// Closed-form progression of the recharge curve:
        /// C1/Cmax = (1 + (sqrt(C0/Cmax) - 1) * e^(-5*dt/T))^2.
        /// Peak recharge rate occurs at exactly 25% fill.
        /// </summary>
        public static double AdvancePassiveRechargeRatio(double currentRatio, double deltaSeconds, double rechargeSeconds)
        {
            double clampedRatio = math.clamp(currentRatio, 0.0, 1.0);
            double elapsedSeconds = math.max(0.0, deltaSeconds);
            double totalRechargeSeconds = math.max(0.0, rechargeSeconds);
            if (clampedRatio <= 0.0 || clampedRatio >= 1.0 || elapsedSeconds <= 0.0 || totalRechargeSeconds <= 0.0)
            {
                return clampedRatio;
            }

            double nextRoot = 1.0 + (math.sqrt(clampedRatio) - 1.0) * math.exp(-5.0 * elapsedSeconds / totalRechargeSeconds);
            return math.clamp(nextRoot * nextRoot, 0.0, 1.0);
        }

        /// <summary>Snap the last client-visible unit so pools do not linger at 6749/6750.</summary>
        public static double SettlePassiveRechargeRatio(double nextRatio, double capacity)
        {
            double clampedRatio = math.clamp(nextRatio, 0.0, 1.0);
            double maxCapacity = math.max(0.0, capacity);
            if (clampedRatio >= 1.0 || maxCapacity <= 0.0)
            {
                return clampedRatio >= 1.0 ? 1.0 : clampedRatio;
            }

            double remainingUnits = maxCapacity * (1.0 - clampedRatio);
            return remainingUnits <= PassiveRechargeFullSnapUnits ? 1.0 : clampedRatio;
        }

        /// <summary>
        /// One tick of server-authoritative passive shield recharge for a ship
        /// (runtime.js scene tick, shield branch). Returns true when the ratio changed.
        /// </summary>
        public static bool TickPassiveShieldRecharge(SpaceEntity entity, double deltaSeconds)
        {
            if (entity == null
                || entity.Kind != EntityKind.Ship
                || entity.Damage.ShieldCapacity <= 0
                || entity.Damage.ShieldRechargeRateMs <= 0)
            {
                return false;
            }

            double shieldRatio = math.clamp(entity.Condition.ShieldCharge, 0.0, 1.0);
            if (shieldRatio >= 1.0)
            {
                return false;
            }

            double shieldCapacity = entity.Damage.ShieldCapacity;
            double rechargeSeconds = entity.Damage.ShieldRechargeRateMs / 1000.0;
            // A fully stripped shield still recovers: seed at one unit of capacity.
            double seededShieldRatio = shieldRatio > 0.0
                ? shieldRatio
                : math.min(1.0, 1.0 / math.max(1.0, shieldCapacity));
            double rechargedRatio = AdvancePassiveRechargeRatio(seededShieldRatio, deltaSeconds, rechargeSeconds);
            double newShieldRatio = SettlePassiveRechargeRatio(rechargedRatio, shieldCapacity);
            if (math.abs(newShieldRatio - shieldRatio) <= 1e-9)
            {
                return false;
            }

            ConditionState condition = entity.Condition;
            condition.ShieldCharge = newShieldRatio;
            entity.Condition = condition;
            return true;
        }
    }
}
