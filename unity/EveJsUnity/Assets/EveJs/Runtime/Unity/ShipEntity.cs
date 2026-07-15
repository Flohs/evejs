using Unity.Mathematics;
using UnityEngine;

namespace EveJs.Movement.Unity
{
    /// <summary>
    /// The ship component that lives on a prefab with the actual model.
    /// Assign a <see cref="ShipDefinition"/>, drop the prefab in a scene with a
    /// <see cref="SpaceWorld"/>, and it registers itself with the simulation.
    /// The transform is a VIEW: every frame it is placed at the interpolated,
    /// floating-origin-relative sim position. Never write transform.position to
    /// move the ship — issue commands (Approach/Orbit/WarpTo/...) instead.
    /// </summary>
    [DisallowMultipleComponent]
    public class ShipEntity : MonoBehaviour
    {
        [Tooltip("Movement stats for this hull. Configure ships in Tools/EVE/Ship Database.")]
        public ShipDefinition definition;

        [Tooltip("Kind used for warp stop distances when others warp to this entity.")]
        public EntityKind kind = EntityKind.Ship;

        [Tooltip("Spawn the simulation entity at this transform's position (converted through the floating origin).")]
        public bool spawnAtTransformPosition = true;

        [Tooltip("If the definition has a model prefab and this object has no children, instantiate the model as a child.")]
        public bool autoInstantiateModel = true;

        /// <summary>The simulation entity, valid once registered (Start) until disabled.</summary>
        public SpaceEntity Entity { get; private set; }

        public long EntityId => Entity?.Id ?? 0;

        /// <summary>Current (non-interpolated) sim-space position.</summary>
        public double3 SimPosition => Entity?.Position ?? default;

        public bool IsWarping => Entity is { IsWarping: true };
        public bool IsAligningToWarp => Entity is { IsAligningToWarp: true };
        public double CurrentSpeed => Entity?.CurrentSpeed ?? 0.0;

        private bool _hasStarted;

        // Registration happens in Start (not OnEnable) so spawners can Instantiate /
        // AddComponent and assign `definition` in the same frame before the entity
        // is created. After the first enable cycle, OnEnable re-registers.
        private void Start()
        {
            _hasStarted = true;
            Register();
        }

        private void OnEnable()
        {
            if (_hasStarted)
            {
                Register();
            }
        }

        private void OnDisable()
        {
            if (Entity != null && SpaceWorld.Instance != null)
            {
                SpaceWorld.Instance.RemoveEntity(Entity.Id);
            }
            Entity = null;
        }

        private void Register()
        {
            if (Entity != null)
            {
                return;
            }

            SpaceWorld world = SpaceWorld.Instance;
            if (world == null)
            {
                Debug.LogError("ShipEntity requires a SpaceWorld in the scene.", this);
                enabled = false;
                return;
            }

            ShipMovementStats stats = definition != null
                ? definition.ToMovementStats()
                : ShipMovementStats.Default;
            double3 simPosition = spawnAtTransformPosition
                ? FloatingOrigin.WorldToSim(transform.position)
                : default;
            string entityName = definition != null && !string.IsNullOrEmpty(definition.displayName)
                ? definition.displayName
                : gameObject.name;

            Entity = world.AddEntity(kind, stats, simPosition, entityName);

            if (autoInstantiateModel && definition != null && definition.modelPrefab != null && transform.childCount == 0)
            {
                Instantiate(definition.modelPrefab, transform);
            }
        }

        private void LateUpdate()
        {
            if (Entity == null || SpaceWorld.Instance == null)
            {
                return;
            }

            if (SpaceWorld.Instance.TryGetInterpolatedState(Entity.Id, out double3 position, out double3 direction))
            {
                Vector3 worldPosition = FloatingOrigin.SimToWorld(position);
                var forward = new Vector3((float)direction.x, (float)direction.y, (float)direction.z);
                transform.SetPositionAndRotation(
                    worldPosition,
                    forward.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(forward, Vector3.up) : transform.rotation);
            }
        }

        // ------------------------------------------------------------------
        // Pilot commands — thin wrappers over the SpaceSimulation command API.
        // ------------------------------------------------------------------

        private SpaceSimulation Sim => SpaceWorld.Instance != null ? SpaceWorld.Instance.Simulation : null;

        /// <summary>Approach a heading (CmdGotoDirection).</summary>
        public bool GotoDirection(Vector3 worldDirection)
        {
            var direction = new double3(worldDirection.x, worldDirection.y, worldDirection.z);
            return Entity != null && Sim != null && Sim.GotoDirection(Entity, direction);
        }

        /// <summary>Approach a fixed sim-space point (CmdGotoPoint).</summary>
        public bool GotoPoint(in double3 simPoint)
        {
            return Entity != null && Sim != null && Sim.GotoPoint(Entity, simPoint);
        }

        /// <summary>Approach another ship (CmdFollowBall with range 0).</summary>
        public bool Approach(ShipEntity target)
        {
            return KeepAtRange(target, 0.0);
        }

        /// <summary>Keep at range (CmdFollowBall).</summary>
        public bool KeepAtRange(ShipEntity target, double rangeMeters)
        {
            return Entity != null && target?.Entity != null && Sim != null
                && Sim.Follow(Entity, target.Entity.Id, rangeMeters);
        }

        /// <summary>Orbit a target (CmdOrbit).</summary>
        public bool Orbit(ShipEntity target, double rangeMeters)
        {
            return Entity != null && target?.Entity != null && Sim != null
                && Sim.Orbit(Entity, target.Entity.Id, rangeMeters);
        }

        /// <summary>Align to a target (CmdAlignTo).</summary>
        public bool AlignTo(ShipEntity target)
        {
            return Entity != null && target?.Entity != null && Sim != null
                && Sim.AlignToEntity(Entity, target.Entity.Id);
        }

        /// <summary>Set throttle 0..1 (CmdSetSpeedFraction).</summary>
        public bool SetSpeedFraction(double fraction)
        {
            return Entity != null && Sim != null && Sim.SetSpeedFraction(Entity, fraction);
        }

        /// <summary>Stop the ship (CmdStop).</summary>
        public bool Stop()
        {
            return Entity != null && Sim != null && Sim.Stop(Entity);
        }

        /// <summary>Warp to a sim-space point (CmdWarpToStuff).</summary>
        public bool WarpToPoint(in double3 simDestination, double stopDistance = 0.0)
        {
            return Entity != null && Sim != null && Sim.WarpToPoint(Entity, simDestination, stopDistance);
        }

        /// <summary>Warp to another entity at its kind-appropriate stop distance (CmdWarpToStuff).</summary>
        public bool WarpTo(ShipEntity target, double withinRangeMeters = 0.0)
        {
            return Entity != null && target?.Entity != null && Sim != null
                && Sim.WarpToEntity(Entity, target.Entity.Id, withinRangeMeters);
        }
    }
}
