using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace EveJs.Movement.Unity
{
    /// <summary>
    /// Hosts the engine-agnostic <see cref="SpaceSimulation"/> inside a Unity scene.
    /// Ticks the sim at a fixed cadence (100 ms, like the EVE server) from Update
    /// via an accumulator, and keeps per-entity snapshots so views can render
    /// smoothly interpolated positions between ticks.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    [DisallowMultipleComponent]
    public class SpaceWorld : MonoBehaviour
    {
        private struct EntitySnapshot
        {
            public double3 PreviousPosition;
            public double3 CurrentPosition;
            public double3 PreviousDirection;
            public double3 CurrentDirection;
        }

        public static SpaceWorld Instance { get; private set; }

        [Tooltip("Simulation tick in milliseconds. 100 ms matches the EVE.js server.")]
        [Range(20f, 1000f)]
        [SerializeField] private float tickIntervalMs = (float)MovementConstants.RuntimeTickIntervalMs;

        [Tooltip("Time scale applied to the simulation clock (1 = realtime).")]
        [Min(0f)]
        [SerializeField] private float timeScale = 1f;

        [Tooltip("Optional prefab for auto-spawned missile views. A small primitive is used when unset.")]
        [SerializeField] private GameObject missileViewPrefab;

        private readonly Dictionary<long, GameObject> _autoViews = new Dictionary<long, GameObject>();

        public SpaceSimulation Simulation { get; private set; }

        private readonly Dictionary<long, EntitySnapshot> _snapshots = new Dictionary<long, EntitySnapshot>();
        private double _accumulatorMs;

        /// <summary>0..1 progress between the previous and current tick, for interpolation.</summary>
        public float InterpolationAlpha => (float)math.saturate(_accumulatorMs / tickIntervalMs);

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Debug.LogWarning("Multiple SpaceWorld instances; destroying the newer one.", this);
                Destroy(this);
                return;
            }
            Instance = this;
            Simulation = new SpaceSimulation();
            Simulation.EntityAdded += OnEntityAdded;
            Simulation.EntityRemoved += OnEntityRemoved;
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }

        private void Update()
        {
            if (Simulation == null)
            {
                return;
            }

            _accumulatorMs += Time.deltaTime * 1000.0 * timeScale;

            // Avoid death spirals after long editor pauses.
            double maxCatchUpMs = tickIntervalMs * 10.0;
            if (_accumulatorMs > maxCatchUpMs)
            {
                _accumulatorMs = maxCatchUpMs;
            }

            while (_accumulatorMs >= tickIntervalMs)
            {
                Simulation.Tick(tickIntervalMs);
                _accumulatorMs -= tickIntervalMs;
                CaptureSnapshots();
            }
        }

        private void CaptureSnapshots()
        {
            IReadOnlyList<SpaceEntity> entities = Simulation.Entities;
            for (int i = 0; i < entities.Count; i++)
            {
                SpaceEntity entity = entities[i];
                if (_snapshots.TryGetValue(entity.Id, out EntitySnapshot snapshot))
                {
                    snapshot.PreviousPosition = snapshot.CurrentPosition;
                    snapshot.PreviousDirection = snapshot.CurrentDirection;
                }
                else
                {
                    snapshot.PreviousPosition = entity.Position;
                    snapshot.PreviousDirection = entity.Direction;
                }
                snapshot.CurrentPosition = entity.Position;
                snapshot.CurrentDirection = entity.Direction;
                _snapshots[entity.Id] = snapshot;
            }
        }

        private void OnEntityAdded(SpaceEntity entity)
        {
            // Simulation-created entities (missiles) get an automatic view;
            // scene objects are represented by their own ShipEntity components.
            if (entity.Kind != EntityKind.Missile)
            {
                return;
            }

            GameObject view;
            if (missileViewPrefab != null)
            {
                view = Instantiate(missileViewPrefab);
            }
            else
            {
                view = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                view.transform.localScale = Vector3.one * math.max(4f, (float)entity.Stats.Radius * 2f);
            }
            view.name = $"missile-{entity.Id}";
            SimEntityView binding = view.GetComponent<SimEntityView>();
            if (binding == null)
            {
                binding = view.AddComponent<SimEntityView>();
            }
            binding.Bind(entity.Id);
            _autoViews[entity.Id] = view;
        }

        private void OnEntityRemoved(SpaceEntity entity)
        {
            _snapshots.Remove(entity.Id);
            if (_autoViews.TryGetValue(entity.Id, out GameObject view))
            {
                _autoViews.Remove(entity.Id);
                if (view != null)
                {
                    Destroy(view);
                }
            }
        }

        /// <summary>
        /// Interpolated sim-space position/heading for rendering. Falls back to the
        /// raw entity state before the first tick snapshot exists.
        /// </summary>
        public bool TryGetInterpolatedState(long entityId, out double3 position, out double3 direction)
        {
            SpaceEntity entity = Simulation?.GetEntityById(entityId);
            if (entity == null)
            {
                position = default;
                direction = new double3(1, 0, 0);
                return false;
            }

            if (_snapshots.TryGetValue(entityId, out EntitySnapshot snapshot))
            {
                double alpha = InterpolationAlpha;
                position = math.lerp(snapshot.PreviousPosition, snapshot.CurrentPosition, alpha);
                direction = EveMath.NormalizeSafe(
                    math.lerp(snapshot.PreviousDirection, snapshot.CurrentDirection, alpha),
                    snapshot.CurrentDirection);
            }
            else
            {
                position = entity.Position;
                direction = entity.Direction;
            }
            return true;
        }

        /// <summary>Registers an entity at a sim-space position and seeds its snapshot.</summary>
        public SpaceEntity AddEntity(
            EntityKind kind,
            in ShipMovementStats stats,
            in double3 simPosition,
            string name,
            long solarSystemId = 0)
        {
            SpaceEntity entity = Simulation.AddEntity(kind, stats, simPosition, name, solarSystemId: solarSystemId);
            _snapshots[entity.Id] = new EntitySnapshot
            {
                PreviousPosition = entity.Position,
                CurrentPosition = entity.Position,
                PreviousDirection = entity.Direction,
                CurrentDirection = entity.Direction,
            };
            return entity;
        }

        public void RemoveEntity(long entityId)
        {
            Simulation?.RemoveEntity(entityId);
        }
    }
}
