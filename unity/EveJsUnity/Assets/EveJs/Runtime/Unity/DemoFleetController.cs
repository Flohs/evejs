using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using MathRandom = Unity.Mathematics.Random;

namespace EveJs.Movement.Unity
{
    /// <summary>
    /// Spawns a demo fleet and drives it with movement commands — handy both as a
    /// usage example and as a performance test (e.g. 400 ships + 1000 drones).
    ///
    /// Keys at runtime:
    ///   1  everyone orbits the focus ship
    ///   2  everyone approaches the focus ship
    ///   3  everyone warps to a point ~5 AU out
    ///   4  everyone stops
    ///   5  every ship fires a missile at the focus ship
    ///   6  spawn a hostile NPC squad 30 km out (they engage the focus ship)
    ///   7  toggle MWD on the focus ship
    /// </summary>
    public class DemoFleetController : MonoBehaviour
    {
        [Tooltip("Ship database to draw hulls from (uses non-drone hulls for ships, Drone-class for drones).")]
        public ShipDatabase database;

        [Min(0)] public int shipCount = 400;
        [Min(0)] public int droneCount = 1000;

        [Tooltip("Radius of the initial spawn cloud in meters.")]
        public float spawnRadius = 150_000f;

        [Tooltip("Optional focus ship (gets the camera + floating origin). Spawned from the first hull if unset.")]
        public ShipEntity focusShip;

        [Tooltip("Prefab used for spawned entities. If unset, a primitive placeholder is created.")]
        public ShipEntity shipPrefab;

        private readonly List<ShipEntity> _spawned = new List<ShipEntity>();
        private MathRandom _random = new MathRandom(0xEEE5EED);

        private void Start()
        {
            if (SpaceWorld.Instance == null)
            {
                Debug.LogError("DemoFleetController needs a SpaceWorld in the scene.");
                enabled = false;
                return;
            }

            var shipDefs = new List<ShipDefinition>();
            var droneDefs = new List<ShipDefinition>();
            if (database != null)
            {
                foreach (ShipDefinition def in database.ships)
                {
                    if (def == null) continue;
                    if (def.shipClass == ShipClass.Drone || def.shipClass == ShipClass.Fighter)
                    {
                        droneDefs.Add(def);
                    }
                    else
                    {
                        shipDefs.Add(def);
                    }
                }
            }

            if (focusShip == null && shipDefs.Count > 0)
            {
                focusShip = Spawn(shipDefs[0], Vector3.zero);
                if (FloatingOrigin.Instance != null)
                {
                    FloatingOrigin.Instance.Focus = focusShip;
                }
            }

            for (int i = 0; i < shipCount && shipDefs.Count > 0; i++)
            {
                Spawn(shipDefs[i % shipDefs.Count], RandomPointInSphere());
            }
            for (int i = 0; i < droneCount && droneDefs.Count > 0; i++)
            {
                Spawn(droneDefs[i % droneDefs.Count], RandomPointInSphere());
            }

            Debug.Log($"DemoFleetController spawned {_spawned.Count} entities.");
        }

        private Vector3 RandomPointInSphere()
        {
            float3 point = _random.NextFloat3Direction() * _random.NextFloat(1_000f, spawnRadius);
            return new Vector3(point.x, point.y, point.z);
        }

        private ShipEntity Spawn(ShipDefinition definition, Vector3 worldPosition)
        {
            ShipEntity ship;
            if (shipPrefab != null)
            {
                ship = Instantiate(shipPrefab, worldPosition, Quaternion.identity);
            }
            else
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                go.transform.position = worldPosition;
                go.transform.localScale = Vector3.one * math.max(10f, (float)definition.radiusMeters);
                ship = go.AddComponent<ShipEntity>();
            }
            ship.name = $"{definition.displayName} #{_spawned.Count}";
            ship.definition = definition;
            _spawned.Add(ship);
            return ship;
        }

        private void Update()
        {
            if (focusShip == null)
            {
                return;
            }

            if (Input.GetKeyDown(KeyCode.Alpha1))
            {
                foreach (ShipEntity ship in _spawned)
                {
                    if (ship != focusShip)
                    {
                        ship.Orbit(focusShip, _random.NextDouble(2_500, 30_000));
                    }
                }
                Debug.Log("Fleet: orbit focus");
            }
            else if (Input.GetKeyDown(KeyCode.Alpha2))
            {
                foreach (ShipEntity ship in _spawned)
                {
                    if (ship != focusShip)
                    {
                        ship.Approach(focusShip);
                    }
                }
                Debug.Log("Fleet: approach focus");
            }
            else if (Input.GetKeyDown(KeyCode.Alpha3))
            {
                double3 destination = new double3(5 * MovementConstants.OneAuInMeters, 0, 0);
                foreach (ShipEntity ship in _spawned)
                {
                    ship.WarpToPoint(destination);
                }
                Debug.Log("Fleet: warp 5 AU");
            }
            else if (Input.GetKeyDown(KeyCode.Alpha4))
            {
                foreach (ShipEntity ship in _spawned)
                {
                    ship.Stop();
                }
                Debug.Log("Fleet: stop");
            }
            else if (Input.GetKeyDown(KeyCode.Alpha5))
            {
                var missileStats = new ShipMovementStats
                {
                    MassKg = 1_000,
                    InertiaModifier = 0.01,
                    MaxVelocityMs = 4_000,
                    Radius = 5,
                };
                int launched = 0;
                foreach (ShipEntity ship in _spawned)
                {
                    if (ship != focusShip && ship.FireMissileAt(focusShip, missileStats, 15_000) != null)
                    {
                        launched++;
                    }
                }
                Debug.Log($"Fleet: {launched} missiles fired at focus");
            }
            else if (Input.GetKeyDown(KeyCode.Alpha6))
            {
                ShipDefinition hull = database != null ? database.GetByName("Rifter") : null;
                for (int i = 0; i < 5; i++)
                {
                    Vector3 spawnAt = focusShip.transform.position
                        + Quaternion.Euler(0, i * 72f, 0) * Vector3.forward * 30_000f;
                    ShipEntity npc = Spawn(hull != null ? hull : focusShip.definition, spawnAt);
                    npc.name = $"NPC {npc.name}";
                    npc.gameObject.AddComponent<NpcShipController>();
                }
                Debug.Log("Spawned 5 hostile NPCs 30 km out");
            }
            else if (Input.GetKeyDown(KeyCode.Alpha7))
            {
                if (_focusMwd == null)
                {
                    _focusMwd = new ShipEffect
                    {
                        Kind = ShipEffectKind.Microwarpdrive,
                        SpeedFactorPercent = 505,
                        SpeedBoostFactor = 1_500_000,
                        MassAdditionKg = 500_000,
                        SignatureRadiusBonusPercent = 450,
                    };
                    SpaceWorld.Instance.Simulation.ApplyEffect(focusShip.Entity, _focusMwd);
                    Debug.Log($"MWD ON: {focusShip.Entity.Stats.MaxVelocityMs:0} m/s");
                }
                else
                {
                    SpaceWorld.Instance.Simulation.RemoveEffect(focusShip.Entity, _focusMwd);
                    _focusMwd = null;
                    Debug.Log($"MWD OFF: {focusShip.Entity.Stats.MaxVelocityMs:0} m/s");
                }
            }
        }

        private ShipEffect _focusMwd;
    }
}
