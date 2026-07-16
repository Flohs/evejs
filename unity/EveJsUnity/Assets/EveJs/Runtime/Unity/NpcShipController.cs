using UnityEngine;

namespace EveJs.Movement.Unity
{
    /// <summary>
    /// Attach next to a ShipEntity to make it an NPC combatant: registers an
    /// <see cref="NpcPilot"/> that acquires targets in aggro range, closes in
    /// FOLLOW, orbits at the configured band and cycles its turret/missiles
    /// (the npcBehaviorLoop.js doctrine, running inside the simulation tick).
    /// </summary>
    [RequireComponent(typeof(ShipEntity))]
    public class NpcShipController : MonoBehaviour
    {
        [Header("Behavior")]
        [Min(0f)] public double aggroRangeMeters = 100_000;
        [Min(0f)] public double orbitDistanceMeters = 5_000;

        [Header("Turret (cycle 0 disables)")]
        [Min(0f)] public double turretCycleMs = 4_000;
        [Min(0f)] public double turretMaxRangeMeters = 15_000;
        public double turretThermalDamage = 24;
        public double turretKineticDamage = 32;
        [Min(0f)] public double turretTrackingSpeed = 0.0715;
        [Min(1f)] public double turretSignatureResolution = 125;
        [Min(0f)] public double turretOptimalRange = 1_200;
        [Min(0f)] public double turretFalloff = 6_000;

        [Header("Missiles (cycle 0 disables)")]
        [Min(0f)] public double missileCycleMs = 0;
        [Min(0f)] public double missileMaxRangeMeters = 40_000;
        public double missilePayloadEm = 60;
        [Min(0f)] public double missileFlightTimeMs = 15_000;

        [Min(1)] public uint randomSeed = 1;

        public NpcPilot Pilot { get; private set; }

        private ShipEntity _ship;

        private void Awake()
        {
            _ship = GetComponent<ShipEntity>();
        }

        private void Update()
        {
            // ShipEntity registers in its Start; attach the pilot once the sim
            // entity exists.
            if (Pilot != null || _ship == null || _ship.Entity == null || SpaceWorld.Instance == null)
            {
                return;
            }

            var profile = new NpcBehaviorProfile
            {
                AggroRangeMeters = aggroRangeMeters,
                OrbitDistanceMeters = orbitDistanceMeters,
            };
            if (turretCycleMs > 0)
            {
                profile.Turret = new NpcTurretConfig
                {
                    Weapon = new TurretWeapon
                    {
                        RawShotDamage = new DamageVector(0, turretThermalDamage, turretKineticDamage, 0),
                        TrackingSpeed = turretTrackingSpeed,
                        OptimalSigRadius = turretSignatureResolution,
                        OptimalRange = turretOptimalRange,
                        Falloff = turretFalloff,
                    },
                    CycleMs = turretCycleMs,
                    MaxRangeMeters = turretMaxRangeMeters,
                };
            }
            if (missileCycleMs > 0)
            {
                profile.Missile = new NpcMissileConfig
                {
                    Payload = new DamageVector(missilePayloadEm, 0, 0, 0),
                    FlightTimeMs = missileFlightTimeMs,
                    CycleMs = missileCycleMs,
                    MaxRangeMeters = missileMaxRangeMeters,
                };
            }

            Pilot = new NpcPilot(_ship.Entity.Id, profile, randomSeed);
            SpaceWorld.Instance.Simulation.AddPilot(Pilot);
        }

        private void OnDisable()
        {
            if (Pilot != null && SpaceWorld.Instance != null)
            {
                SpaceWorld.Instance.Simulation.RemovePilot(Pilot);
            }
            Pilot = null;
        }
    }
}
