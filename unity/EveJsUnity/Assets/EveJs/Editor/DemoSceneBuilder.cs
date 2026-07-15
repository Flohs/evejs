using EveJs.Movement.Unity;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EveJs.Movement.Editor
{
    /// <summary>
    /// Tools/EVE/Create Demo Scene — builds a ready-to-play scene:
    /// SpaceWorld (simulation host), camera with FloatingOrigin + chase behavior,
    /// a light, and a DemoFleetController wired to the sample ship database.
    /// Press Play, then use keys 1-4 to command the fleet.
    /// </summary>
    public static class DemoSceneBuilder
    {
        private const string ScenesFolder = "Assets/EveJs/Scenes";
        private const string ScenePath = ScenesFolder + "/EveMovementDemo.unity";

        [MenuItem("Tools/EVE/Create Demo Scene")]
        public static void CreateDemoScene()
        {
            ShipDatabase database = AssetDatabase.LoadAssetAtPath<ShipDatabase>(SampleContentMenu.DatabasePath);
            if (database == null)
            {
                SampleContentMenu.CreateSampleContent();
                database = AssetDatabase.LoadAssetAtPath<ShipDatabase>(SampleContentMenu.DatabasePath);
            }

            if (!AssetDatabase.IsValidFolder(ScenesFolder))
            {
                AssetDatabase.CreateFolder("Assets/EveJs", "Scenes");
            }

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Simulation host
            var worldGo = new GameObject("SpaceWorld");
            worldGo.AddComponent<SpaceWorld>();

            // Fleet demo (spawns a modest fleet by default; crank the counts for load tests)
            var fleetGo = new GameObject("DemoFleetController");
            DemoFleetController fleet = fleetGo.AddComponent<DemoFleetController>();
            fleet.database = database;
            fleet.shipCount = 40;
            fleet.droneCount = 100;

            // Camera with floating origin + chase behavior
            var cameraGo = new GameObject("Main Camera");
            cameraGo.tag = "MainCamera";
            Camera camera = cameraGo.AddComponent<Camera>();
            camera.farClipPlane = 1_000_000f;
            camera.backgroundColor = new Color(0.01f, 0.01f, 0.03f);
            camera.clearFlags = CameraClearFlags.SolidColor;
            cameraGo.AddComponent<AudioListener>();
            cameraGo.AddComponent<FloatingOrigin>();
            cameraGo.AddComponent<SimpleShipCamera>();
            cameraGo.transform.position = new Vector3(0, 100, -400);

            // Light
            var lightGo = new GameObject("Sun Light");
            Light light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.1f;
            lightGo.transform.rotation = Quaternion.Euler(35f, 140f, 0f);

            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log($"Demo scene saved to {ScenePath}. Press Play, then use keys 1 (orbit), 2 (approach), 3 (warp 5 AU), 4 (stop).");
        }
    }
}
