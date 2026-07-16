using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace EveJs.Movement
{
    public enum ShipEffectKind : byte
    {
        Afterburner = 0,
        Microwarpdrive = 1,
        StasisWeb = 2,
        WarpScramble = 3,
    }

    /// <summary>
    /// One active effect on a ship — a propulsion module or an incoming
    /// web/scramble. The movement-relevant subset of the emulator's effect
    /// states (runtime.js propulsion effect state / hostileModuleRuntime.js).
    /// </summary>
    public sealed class ShipEffect
    {
        public ShipEffectKind Kind;

        /// <summary>Who applied it (module owner / attacker). 0 = self/unknown.</summary>
        public long SourceEntityId;

        /// <summary>AB/MWD: boost percentage (dogma speedFactor, e.g. 505 for a 10MN MWD).
        /// Web: negative percentage (e.g. -60).</summary>
        public double SpeedFactorPercent;

        /// <summary>AB/MWD thrust (dogma speedBoostFactor, e.g. 1,500,000).</summary>
        public double SpeedBoostFactor;

        /// <summary>MWD mass penalty in kg (dogma massAddition).</summary>
        public double MassAdditionKg;

        /// <summary>MWD signature bloom percentage (dogma signatureRadiusBonus, e.g. 450).</summary>
        public double SignatureRadiusBonusPercent;

        /// <summary>Warp scramble strength (scram 2, disruptor 1).</summary>
        public double ScrambleStrength;

        /// <summary>Webs are stacking-penalized against each other.</summary>
        public bool StackingPenalized = true;
    }

    /// <summary>
    /// Runtime stat modification, ported from the emulator:
    /// - the EVE stacking penalty (liveFittingState.js getStackedMultiplierFactor,
    ///   denominators e^((i/2.67)^2)),
    /// - propulsion boost (runtime.js applyPropulsionEffectStateToEntity:
    ///   v' = v · (1 + 0.01 · speedFactor · thrust / (mass + massAddition)) with
    ///   MWD signature bloom and mass-driven agility recomputation),
    /// - stasis webs as stacking-penalized max-velocity multipliers,
    /// - warp scramble blocking warp entry and MWDs.
    /// Effective stats are always recomputed from BaseStats, so effects are
    /// fully reversible.
    /// </summary>
    public static class ModifierPipeline
    {
        /// <summary>Stacking penalty denominators: e^((index / 2.67)^2), 8 slots.</summary>
        private static readonly double[] StackingDenominators = BuildStackingDenominators();

        private static double[] BuildStackingDenominators()
        {
            var denominators = new double[8];
            for (int i = 0; i < denominators.Length; i++)
            {
                double x = i / 2.67;
                denominators[i] = Math.Exp(x * x);
            }
            return denominators;
        }

        private static double Round6(double value)
        {
            return Math.Round(value * 1e6, MidpointRounding.AwayFromZero) / 1e6;
        }

        /// <summary>
        /// liveFittingState.js getStackedMultiplierFactor — combine multiplicative
        /// factors with EVE's stacking penalty: debuffs (≤1) strongest-first and
        /// buffs (>1) strongest-first are each diluted by e^((i/2.67)^2).
        /// </summary>
        public static double StackedMultiplierFactor(IReadOnlyList<double> factors)
        {
            if (factors == null || factors.Count == 0)
            {
                return 1.0;
            }

            var valid = new List<double>(factors.Count);
            for (int i = 0; i < factors.Count; i++)
            {
                double factor = factors[i];
                if (double.IsFinite(factor) && factor > 0.0)
                {
                    valid.Add(factor);
                }
            }
            if (valid.Count == 0)
            {
                return 1.0;
            }

            valid.Sort();
            int splitPoint = valid.FindIndex(f => f > 1.0);
            var belowOrEqual = splitPoint == -1 ? valid : valid.GetRange(0, splitPoint);
            var above = splitPoint == -1
                ? new List<double>()
                : valid.GetRange(splitPoint, valid.Count - splitPoint);
            above.Reverse();

            double combined = 1.0;
            for (int i = 0; i < belowOrEqual.Count && i < StackingDenominators.Length; i++)
            {
                combined *= (belowOrEqual[i] - 1.0) / StackingDenominators[i] + 1.0;
            }
            for (int i = 0; i < above.Count && i < StackingDenominators.Length; i++)
            {
                combined *= (above[i] - 1.0) / StackingDenominators[i] + 1.0;
            }
            return combined;
        }

        /// <summary>Total warp scramble strength currently on the entity.</summary>
        public static double GetWarpScrambleStrength(SpaceEntity entity)
        {
            double strength = 0.0;
            for (int i = 0; i < entity.Effects.Count; i++)
            {
                ShipEffect effect = entity.Effects[i];
                if (effect != null && effect.Kind == ShipEffectKind.WarpScramble)
                {
                    strength += math.max(0.0, effect.ScrambleStrength);
                }
            }
            return strength;
        }

        /// <summary>
        /// Recompute entity.Stats from entity.BaseStats and the active effects.
        /// Order matches the emulator: propulsion (skipping MWDs while scrambled),
        /// then stacking-penalized webs on max velocity.
        /// </summary>
        public static void RecomputeEffectiveStats(SpaceEntity entity)
        {
            ShipMovementStats stats = entity.BaseStats;
            bool scrambled = GetWarpScrambleStrength(entity) > 0.0;

            // Propulsion: the emulator applies one active prop effect at a time
            // (last activation wins). Scramblers shut MWDs off but not ABs.
            ShipEffect prop = null;
            for (int i = 0; i < entity.Effects.Count; i++)
            {
                ShipEffect effect = entity.Effects[i];
                if (effect == null)
                {
                    continue;
                }
                if (effect.Kind == ShipEffectKind.Afterburner
                    || (effect.Kind == ShipEffectKind.Microwarpdrive && !scrambled))
                {
                    prop = effect;
                }
            }

            if (prop != null)
            {
                // runtime.js applyPropulsionEffectStateToEntity
                double massAfterAddition = stats.MassKg + prop.MassAdditionKg;
                double speedMultiplier = 1.0
                    + 0.01 * prop.SpeedFactorPercent * prop.SpeedBoostFactor
                    / math.max(massAfterAddition, 1.0);
                stats.MassKg = Round6(massAfterAddition);
                stats.MaxVelocityMs = Round6(stats.MaxVelocityMs * math.max(speedMultiplier, 0.0));
                if (prop.Kind == ShipEffectKind.Microwarpdrive)
                {
                    stats.SignatureRadius = Round6(
                        stats.SignatureRadius * (1.0 + prop.SignatureRadiusBonusPercent / 100.0));
                }
            }

            // Stasis webs: stacking-penalized multiplicative on max velocity.
            List<double> webFactors = null;
            for (int i = 0; i < entity.Effects.Count; i++)
            {
                ShipEffect effect = entity.Effects[i];
                if (effect == null || effect.Kind != ShipEffectKind.StasisWeb)
                {
                    continue;
                }
                double factor = 1.0 + effect.SpeedFactorPercent / 100.0;
                if (double.IsFinite(factor) && factor > 0.0)
                {
                    (webFactors ??= new List<double>()).Add(factor);
                }
            }
            if (webFactors != null)
            {
                stats.MaxVelocityMs = Round6(stats.MaxVelocityMs * StackedMultiplierFactor(webFactors));
            }

            entity.Stats = stats;
        }
    }
}
