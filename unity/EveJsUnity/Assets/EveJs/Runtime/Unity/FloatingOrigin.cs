using System;
using Unity.Mathematics;
using UnityEngine;

namespace EveJs.Movement.Unity
{
    /// <summary>
    /// Floating-origin handling for solar-system-scale coordinates. Lives on the
    /// camera. The simulation runs in double3 meters (positions up to tens of AU);
    /// Unity transforms are float and lose precision beyond a few km, so every
    /// rendered object is placed at (simPosition - Origin) and this component
    /// re-bases Origin onto the focus entity whenever the focus drifts beyond
    /// <see cref="rebaseDistance"/>.
    ///
    /// Views (ShipEntity) read positions through <see cref="ToWorld"/> every frame,
    /// so a rebase is just an origin change — no transform surgery required. The
    /// <see cref="OriginShifted"/> event exists for any non-sim scene content
    /// (particles, trails) that needs manual shifting.
    /// </summary>
    [DefaultExecutionOrder(-90)]
    [DisallowMultipleComponent]
    public class FloatingOrigin : MonoBehaviour
    {
        public static FloatingOrigin Instance { get; private set; }

        [Tooltip("The entity the origin follows (usually the player ship). If unset, the origin stays where it was last based.")]
        [SerializeField] private ShipEntity focus;

        [Tooltip("Re-base the origin once the focus is farther than this from it (meters). Keep well inside float precision (< ~50 km).")]
        [Min(100f)]
        [SerializeField] private float rebaseDistance = 20_000f;

        /// <summary>Current origin in simulation space (double meters).</summary>
        public double3 Origin { get; private set; }

        /// <summary>Raised after a rebase with the delta (new origin - old origin) in sim space.</summary>
        public event Action<double3> OriginShifted;

        public ShipEntity Focus
        {
            get => focus;
            set
            {
                focus = value;
                SnapToFocus();
            }
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Debug.LogWarning("Multiple FloatingOrigin instances; destroying the newer one.", this);
                Destroy(this);
                return;
            }
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }

        private void Start()
        {
            SnapToFocus();
        }

        /// <summary>Runs before views position themselves (they use LateUpdate).</summary>
        private void Update()
        {
            if (focus == null || focus.Entity == null)
            {
                return;
            }

            double3 focusPosition = focus.SimPosition;
            if (math.distance(focusPosition, Origin) > rebaseDistance)
            {
                double3 previousOrigin = Origin;
                Origin = focusPosition;
                OriginShifted?.Invoke(Origin - previousOrigin);
            }
        }

        private void SnapToFocus()
        {
            if (focus != null && focus.Entity != null)
            {
                Origin = focus.SimPosition;
            }
        }

        /// <summary>Sim-space (double meters) to Unity world space (float, origin-relative).</summary>
        public Vector3 ToWorld(in double3 simPosition)
        {
            double3 relative = simPosition - Origin;
            return new Vector3((float)relative.x, (float)relative.y, (float)relative.z);
        }

        /// <summary>Unity world space back to sim space.</summary>
        public double3 ToSim(Vector3 worldPosition)
        {
            return Origin + new double3(worldPosition.x, worldPosition.y, worldPosition.z);
        }

        /// <summary>Static convenience that works even with no FloatingOrigin in the scene.</summary>
        public static Vector3 SimToWorld(in double3 simPosition)
        {
            return Instance != null
                ? Instance.ToWorld(simPosition)
                : new Vector3((float)simPosition.x, (float)simPosition.y, (float)simPosition.z);
        }

        public static double3 WorldToSim(Vector3 worldPosition)
        {
            return Instance != null
                ? Instance.ToSim(worldPosition)
                : new double3(worldPosition.x, worldPosition.y, worldPosition.z);
        }
    }
}
