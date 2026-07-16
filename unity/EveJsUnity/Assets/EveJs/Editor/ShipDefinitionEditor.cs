using EveJs.Movement;
using EveJs.Movement.Unity;
using UnityEditor;
using UnityEngine;

namespace EveJs.Movement.Editor
{
    /// <summary>
    /// Inspector for ShipDefinition: the raw dogma fields plus live derived stats
    /// (tau, align time, warp phases) so a designer immediately sees how a hull
    /// will feel — including warp-time previews computed with the exact warp model.
    /// </summary>
    [CustomEditor(typeof(ShipDefinition))]
    [CanEditMultipleObjects]
    public class ShipDefinitionEditor : UnityEditor.Editor
    {
        private static readonly double[] PreviewDistancesAu = { 0.1, 1, 5, 20, 50 };

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            if (targets.Length != 1)
            {
                return;
            }

            var definition = (ShipDefinition)target;
            ShipMovementStats stats = definition.ToMovementStats();

            EditorGUILayout.Space(10);
            EditorGUILayout.LabelField("Derived Handling", EditorStyles.boldLabel);
            using (new EditorGUI.IndentLevelScope())
            {
                EditorGUILayout.LabelField("Velocity response (tau)", $"{stats.TauSeconds:0.00} s");
                EditorGUILayout.LabelField("Align time (ln 4 · tau)", $"{stats.AlignTimeSeconds:0.00} s");
                EditorGUILayout.LabelField("Top speed", $"{stats.MaxVelocityMs:0} m/s");
                EditorGUILayout.LabelField("Warp dropout speed", $"{stats.WarpDropoutSpeedMs:0.#} m/s");
                EditorGUILayout.LabelField(
                    "95% top speed after",
                    $"{stats.AgilitySeconds * 3.0:0.0} s  (3 · tau)");
            }

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Derived Defense", EditorStyles.boldLabel);
            using (new EditorGUI.IndentLevelScope())
            {
                double totalHP = definition.shieldCapacity + definition.armorHP + definition.hullHP;
                EditorGUILayout.LabelField("Total raw HP", $"{totalHP:0}");
                if (definition.shieldCapacity > 0 && definition.shieldRechargeRateMs > 0)
                {
                    // Peak passive regen at 25% shield: 2.5 * capacity / rechargeSeconds.
                    double peakRegen = 2.5 * definition.shieldCapacity / (definition.shieldRechargeRateMs / 1000.0);
                    EditorGUILayout.LabelField("Peak shield regen", $"{peakRegen:0.##} HP/s (at 25%)");
                }
            }

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Warp Time Preview", EditorStyles.boldLabel);
            using (new EditorGUI.IndentLevelScope())
            {
                foreach (double distanceAu in PreviewDistancesAu)
                {
                    WarpReferenceProfile profile = WarpReferenceProfile.Build(
                        distanceAu * MovementConstants.OneAuInMeters,
                        stats.WarpSpeedAu,
                        stats.MaxVelocityMs);
                    string phase = profile.ProfileType == WarpProfileType.Short ? " (short)" : string.Empty;
                    EditorGUILayout.LabelField(
                        $"{distanceAu:0.#} AU",
                        $"{profile.TotalTimeMs / 1000.0:0.0} s{phase}");
                }
            }

            EditorGUILayout.Space(4);
            EditorGUILayout.HelpBox(
                "tau = mass · inertia / 1e6. Align-to-warp requires 6° alignment at ≥ 74.9% top speed. "
                + "Warp: accel e^(k·t) with k = warp AU/s, decel k/3 (max 2), dropout at min(maxVelocity/2, 100) m/s.",
                MessageType.Info);
        }
    }
}
