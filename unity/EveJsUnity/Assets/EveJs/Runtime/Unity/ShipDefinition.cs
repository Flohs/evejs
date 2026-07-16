using UnityEngine;

namespace EveJs.Movement.Unity
{
    public enum ShipClass
    {
        Shuttle,
        Capsule,
        Frigate,
        Destroyer,
        Cruiser,
        Battlecruiser,
        Battleship,
        Industrial,
        Capital,
        Drone,
        Fighter,
        Other,
    }

    /// <summary>
    /// Designer-facing ship configuration — the Unity equivalent of a type's
    /// movement dogma row (mass, agility, maxVelocity, warpSpeedMultiplier, radius).
    /// Create via "Assets/Create/EVE/Ship Definition" or the Ship Database window
    /// (Tools/EVE/Ship Database).
    /// </summary>
    [CreateAssetMenu(fileName = "NewShip", menuName = "EVE/Ship Definition")]
    public class ShipDefinition : ScriptableObject
    {
        [Header("Identity")]
        [Tooltip("Display name of the hull, e.g. \"Rifter\".")]
        public string displayName = "New Ship";

        [Tooltip("Stable numeric id (like an EVE typeID). Must be unique within a database.")]
        public int typeId;

        public ShipClass shipClass = ShipClass.Frigate;

        [TextArea(2, 4)]
        public string description;

        [Header("Model")]
        [Tooltip("Optional visual prefab. ShipEntity instantiates it as a child when the ship has no model of its own.")]
        public GameObject modelPrefab;

        [Header("Movement (dogma attributes)")]
        [Tooltip("Hull mass in kg (dogma: mass). Together with the inertia modifier this sets tau and align time.")]
        [Min(1f)]
        public double massKg = 1_067_000;

        [Tooltip("Inertia modifier (dogma: agility). Lower = more agile.")]
        [Min(0.0001f)]
        public double inertiaModifier = 3.19;

        [Tooltip("Maximum subwarp velocity in m/s (dogma: maxVelocity).")]
        [Min(0f)]
        public double maxVelocityMs = 365;

        [Tooltip("Warp speed in AU/s (dogma: warpSpeedMultiplier). EVE default is 3.")]
        [Min(0.1f)]
        public double warpSpeedAu = 5;

        [Tooltip("Ball (collision/interaction) radius in meters.")]
        [Min(0.1f)]
        public double radiusMeters = 44;

        [Tooltip("Signature radius in meters (targeting).")]
        [Min(0.1f)]
        public double signatureRadiusMeters = 35;

        [Header("Defense (dogma attributes)")]
        [Tooltip("Shield hitpoints (dogma: shieldCapacity). 0 = no shield layer.")]
        [Min(0f)]
        public double shieldCapacity = 450;

        [Tooltip("Shield recharge time in milliseconds (dogma: shieldRechargeRate).")]
        [Min(0f)]
        public double shieldRechargeRateMs = 625_000;

        [Tooltip("Armor hitpoints (dogma: armorHP).")]
        [Min(0f)]
        public double armorHP = 450;

        [Tooltip("Structure/hull hitpoints (dogma: hp).")]
        [Min(0f)]
        public double hullHP = 400;

        [Tooltip("Shield resonances per damage type (1 = no resist, 0.5 = 50% resist).")]
        public LayerResonances shieldResonances = LayerResonances.NoResists;

        public LayerResonances armorResonances = LayerResonances.NoResists;

        public LayerResonances structureResonances = LayerResonances.NoResists;

        /// <summary>The engine-agnostic stats struct consumed by the simulation.</summary>
        public ShipMovementStats ToMovementStats()
        {
            return new ShipMovementStats
            {
                MassKg = massKg,
                InertiaModifier = inertiaModifier,
                MaxVelocityMs = maxVelocityMs,
                WarpSpeedAu = warpSpeedAu,
                Radius = radiusMeters,
                SignatureRadius = signatureRadiusMeters,
            };
        }

        /// <summary>Health pools and resists consumed by the damage model.</summary>
        public DamageProfile ToDamageProfile()
        {
            return new DamageProfile
            {
                ShieldCapacity = shieldCapacity,
                ArmorHP = armorHP,
                StructureHP = hullHP,
                ShieldRechargeRateMs = shieldRechargeRateMs,
                ShieldResonances = shieldResonances,
                ArmorResonances = armorResonances,
                StructureResonances = structureResonances,
            };
        }

        /// <summary>Derived: velocity response time constant in seconds.</summary>
        public double TauSeconds => ToMovementStats().TauSeconds;

        /// <summary>Derived: time to align to warp in seconds (ln(4) * tau).</summary>
        public double AlignTimeSeconds => ToMovementStats().AlignTimeSeconds;

        /// <summary>Derived: warp dropout speed in m/s.</summary>
        public double WarpDropoutSpeedMs => ToMovementStats().WarpDropoutSpeedMs;
    }
}
