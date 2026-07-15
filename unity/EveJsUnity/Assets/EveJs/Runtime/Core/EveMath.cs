using System;
using Unity.Mathematics;

namespace EveJs.Movement
{
    /// <summary>Result of comparing two headings (runtime.js getTurnMetrics).</summary>
    public readonly struct TurnMetrics
    {
        public readonly double Alignment;     // dot product, clamped [-1, 1]
        public readonly double Radians;       // angle between the headings
        public readonly double TurnFraction;  // sqrt((alignment + 1) / 2)

        public TurnMetrics(double alignment, double radians, double turnFraction)
        {
            Alignment = alignment;
            Radians = radians;
            TurnFraction = turnFraction;
        }

        public double Degrees => Radians * (180.0 / math.PI_DBL);
    }

    /// <summary>
    /// Vector helpers ported from server/src/space/runtime.js. All of these follow
    /// the JS fallback semantics exactly: a degenerate input yields the provided
    /// fallback rather than NaN.
    /// </summary>
    public static class EveMath
    {
        public static bool IsFinite(in double3 v)
        {
            return math.all(math.isfinite(v));
        }

        /// <summary>runtime.js normalizeVector: returns the (unmodified) fallback when
        /// the source has zero or non-finite length.</summary>
        public static double3 NormalizeSafe(in double3 source, in double3 fallback)
        {
            if (!IsFinite(source))
            {
                return fallback;
            }

            double length = math.length(source);
            if (!double.IsFinite(length) || length <= 0.0)
            {
                return fallback;
            }

            return source / length;
        }

        public static double3 NormalizeSafe(in double3 source)
        {
            return NormalizeSafe(source, MovementConstants.DefaultRight);
        }

        /// <summary>runtime.js buildPerpendicular: any unit vector orthogonal to the input.</summary>
        public static double3 Perpendicular(in double3 vector)
        {
            double3 direction = NormalizeSafe(vector, MovementConstants.DefaultRight);
            double3 firstPass = math.cross(direction, MovementConstants.DefaultUp);
            if (math.length(firstPass) > 0.0)
            {
                return NormalizeSafe(firstPass, MovementConstants.DefaultRight);
            }

            return NormalizeSafe(
                math.cross(direction, MovementConstants.DefaultRight),
                MovementConstants.DefaultUp);
        }

        /// <summary>runtime.js getTurnMetrics.</summary>
        public static TurnMetrics GetTurnMetrics(in double3 currentDirection, in double3 targetDirection)
        {
            double3 current = NormalizeSafe(currentDirection, targetDirection);
            double3 target = NormalizeSafe(targetDirection, current);
            double alignment = math.clamp(math.dot(current, target), -1.0, 1.0);
            double radians = math.acos(alignment);
            double turnFraction = math.sqrt(math.max(0.0, (alignment + 1.0) * 0.5));
            return new TurnMetrics(
                alignment,
                double.IsFinite(radians) ? radians : 0.0,
                double.IsFinite(turnFraction) ? turnFraction : 1.0);
        }

        /// <summary>runtime.js slerpDirection: spherical interpolation between unit headings.</summary>
        public static double3 SlerpDirection(in double3 current, in double3 target, double fraction, double radians)
        {
            double clampedFraction = math.clamp(fraction, 0.0, 1.0);
            if (clampedFraction <= 0.0)
            {
                return current;
            }
            if (clampedFraction >= 1.0)
            {
                return target;
            }

            double totalRadians = math.max(radians, 0.0);
            double sinTotal = math.sin(totalRadians);
            if (!double.IsFinite(sinTotal) || math.abs(sinTotal) < 0.000001)
            {
                return NormalizeSafe(
                    current * (1.0 - clampedFraction) + target * clampedFraction,
                    target);
            }

            double leftWeight = math.sin((1.0 - clampedFraction) * totalRadians) / sinTotal;
            double rightWeight = math.sin(clampedFraction * totalRadians) / sinTotal;
            return NormalizeSafe(current * leftWeight + target * rightWeight, target);
        }

        public static bool IsNearlySameDirection(in double3 left, in double3 right, double minDot = 0.99999)
        {
            return math.dot(
                NormalizeSafe(left, MovementConstants.DefaultRight),
                NormalizeSafe(right, MovementConstants.DefaultRight)) >= minDot;
        }
    }
}
