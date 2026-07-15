using System.IO;
using EveJs.Movement.Unity;
using UnityEditor;
using UnityEngine;

namespace EveJs.Movement.Editor
{
    /// <summary>
    /// Tools/EVE/Create Sample Content — generates a ShipDatabase populated with
    /// EVE-flavored hulls (values approximating well-known ships) so the editor
    /// window and demo scene have something to work with immediately.
    /// </summary>
    public static class SampleContentMenu
    {
        private const string ContentFolder = "Assets/EveJs/Content";
        private const string ShipsFolder = ContentFolder + "/Ships";
        public const string DatabasePath = ContentFolder + "/ShipDatabase.asset";

        [MenuItem("Tools/EVE/Create Sample Content")]
        public static void CreateSampleContent()
        {
            EnsureFolder("Assets/EveJs");
            EnsureFolder(ContentFolder);
            EnsureFolder(ShipsFolder);

            ShipDatabase database = AssetDatabase.LoadAssetAtPath<ShipDatabase>(DatabasePath);
            if (database == null)
            {
                database = ScriptableObject.CreateInstance<ShipDatabase>();
                AssetDatabase.CreateAsset(database, DatabasePath);
            }

            database.ships.Clear();
            //                              name          typeId  class                      mass          inertia  maxVel  warp  radius  sig
            database.ships.Add(MakeShip("Rifter",         587,   ShipClass.Frigate,          1_067_000,    3.19,    365,    5.0,  44,     35));
            database.ships.Add(MakeShip("Slasher",        585,   ShipClass.Frigate,          1_075_000,    3.1,     400,    5.0,  41,     32));
            database.ships.Add(MakeShip("Thrasher",       16242, ShipClass.Destroyer,        1_600_000,    2.7,     270,    4.5,  70,     60));
            database.ships.Add(MakeShip("Caracal",        621,   ShipClass.Cruiser,          11_690_000,   0.55,    215,    3.0,  120,    135));
            database.ships.Add(MakeShip("Stabber",        622,   ShipClass.Cruiser,          11_400_000,   0.47,    285,    3.0,  115,    115));
            database.ships.Add(MakeShip("Hurricane",      24702, ShipClass.Battlecruiser,    13_680_000,   0.68,    180,    2.7,  205,    250));
            database.ships.Add(MakeShip("Raven",          638,   ShipClass.Battleship,       99_300_000,   0.136,   113,    2.0,  480,    460));
            database.ships.Add(MakeShip("Tempest",        639,   ShipClass.Battleship,       98_300_000,   0.118,   130,    2.0,  470,    400));
            database.ships.Add(MakeShip("Mammoth",        652,   ShipClass.Industrial,       11_250_000,   0.9,     130,    4.5,  205,    260));
            database.ships.Add(MakeShip("Archon",         23757, ShipClass.Capital,          1_378_000_000, 0.055,  85,     1.5,  1_500,  3_465));
            database.ships.Add(MakeShip("Capsule",        670,   ShipClass.Capsule,          32_000,       0.06,    455,    3.0,  25,     25));
            database.ships.Add(MakeShip("Hobgoblin I",    2454,  ShipClass.Drone,            5_000,        1.0,     4_600,  3.0,  16,     25));
            database.ships.Add(MakeShip("Hammerhead I",   2183,  ShipClass.Drone,            10_000,       1.0,     3_600,  3.0,  22,     35));
            database.ships.Add(MakeShip("Ogre I",         2446,  ShipClass.Drone,            25_000,       1.0,     2_600,  3.0,  36,     60));
            database.ships.Add(MakeShip("Einherji I",     23057, ShipClass.Fighter,          60_000,       1.0,     4_200,  3.0,  40,     70));

            EditorUtility.SetDirty(database);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Selection.activeObject = database;
            EditorGUIUtility.PingObject(database);
            Debug.Log($"Sample ship database created at {DatabasePath} with {database.ships.Count} hulls.");
        }

        private static ShipDefinition MakeShip(
            string shipName,
            int typeId,
            ShipClass shipClass,
            double massKg,
            double inertia,
            double maxVelocity,
            double warpSpeedAu,
            double radius,
            double signatureRadius)
        {
            string assetPath = $"{ShipsFolder}/{shipName.Replace(" ", string.Empty)}.asset";
            ShipDefinition ship = AssetDatabase.LoadAssetAtPath<ShipDefinition>(assetPath);
            if (ship == null)
            {
                ship = ScriptableObject.CreateInstance<ShipDefinition>();
                AssetDatabase.CreateAsset(ship, assetPath);
            }

            ship.displayName = shipName;
            ship.typeId = typeId;
            ship.shipClass = shipClass;
            ship.massKg = massKg;
            ship.inertiaModifier = inertia;
            ship.maxVelocityMs = maxVelocity;
            ship.warpSpeedAu = warpSpeedAu;
            ship.radiusMeters = radius;
            ship.signatureRadiusMeters = signatureRadius;
            ship.description = $"Sample {shipClass} generated by Tools/EVE/Create Sample Content. Values approximate EVE dogma.";
            EditorUtility.SetDirty(ship);
            return ship;
        }

        private static void EnsureFolder(string path)
        {
            if (!AssetDatabase.IsValidFolder(path))
            {
                AssetDatabase.CreateFolder(Path.GetDirectoryName(path).Replace('\\', '/'), Path.GetFileName(path));
            }
        }
    }
}
