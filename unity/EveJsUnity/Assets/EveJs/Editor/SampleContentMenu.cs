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
            //                              name          typeId  class                      mass          inertia  maxVel  warp  radius  sig    shield  rechargeMs  armor   hull
            database.ships.Add(MakeShip("Rifter",         587,   ShipClass.Frigate,          1_067_000,    3.19,    365,    5.0,  44,     35,    450,    625_000,    450,    400));
            database.ships.Add(MakeShip("Slasher",        585,   ShipClass.Frigate,          1_075_000,    3.1,     400,    5.0,  41,     32,    391,    625_000,    351,    350));
            database.ships.Add(MakeShip("Thrasher",       16242, ShipClass.Destroyer,        1_600_000,    2.7,     270,    4.5,  70,     60,    700,    720_000,    800,    700));
            database.ships.Add(MakeShip("Caracal",        621,   ShipClass.Cruiser,          11_690_000,   0.55,    215,    3.0,  120,    135,   2_350,  1_400_000,  900,    1_000));
            database.ships.Add(MakeShip("Stabber",        622,   ShipClass.Cruiser,          11_400_000,   0.47,    285,    3.0,  115,    115,   1_700,  1_250_000,  1_200,  1_400));
            database.ships.Add(MakeShip("Hurricane",      24702, ShipClass.Battlecruiser,    13_680_000,   0.68,    180,    2.7,  205,    250,   4_000,  1_700_000,  4_500,  4_600));
            database.ships.Add(MakeShip("Raven",          638,   ShipClass.Battleship,       99_300_000,   0.136,   113,    2.0,  480,    460,   8_000,  2_400_000,  5_000,  6_600));
            database.ships.Add(MakeShip("Tempest",        639,   ShipClass.Battleship,       98_300_000,   0.118,   130,    2.0,  470,    400,   6_800,  2_200_000,  6_000,  6_300));
            database.ships.Add(MakeShip("Mammoth",        652,   ShipClass.Industrial,       11_250_000,   0.9,     130,    4.5,  205,    260,   2_000,  1_600_000,  2_000,  3_200));
            database.ships.Add(MakeShip("Archon",         23757, ShipClass.Capital,          1_378_000_000, 0.055,  85,     1.5,  1_500,  3_465, 12_000, 4_700_000,  50_000, 40_000));
            database.ships.Add(MakeShip("Capsule",        670,   ShipClass.Capsule,          32_000,       0.06,    455,    3.0,  25,     25,    0,      0,          0,      300));
            database.ships.Add(MakeShip("Hobgoblin I",    2454,  ShipClass.Drone,            5_000,        1.0,     4_600,  3.0,  16,     25,    200,    250_000,    200,    150));
            database.ships.Add(MakeShip("Hammerhead I",   2183,  ShipClass.Drone,            10_000,       1.0,     3_600,  3.0,  22,     35,    350,    250_000,    350,    250));
            database.ships.Add(MakeShip("Ogre I",         2446,  ShipClass.Drone,            25_000,       1.0,     2_600,  3.0,  36,     60,    700,    250_000,    700,    500));
            database.ships.Add(MakeShip("Einherji I",     23057, ShipClass.Fighter,          60_000,       1.0,     4_200,  3.0,  40,     70,    800,    300_000,    500,    400));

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
            double signatureRadius,
            double shieldCapacity,
            double shieldRechargeMs,
            double armorHP,
            double hullHP)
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
            ship.shieldCapacity = shieldCapacity;
            ship.shieldRechargeRateMs = shieldRechargeMs;
            ship.armorHP = armorHP;
            ship.hullHP = hullHP;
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
