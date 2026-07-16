using Unity.Mathematics;
using UnityEngine;

namespace EveJs.Movement.Unity
{
    /// <summary>
    /// A view-only binding to an EXISTING simulation entity (it does not register
    /// one, unlike ShipEntity). Used by SpaceWorld to auto-spawn views for
    /// simulation-created entities such as missiles.
    /// </summary>
    public class SimEntityView : MonoBehaviour
    {
        public long EntityId { get; private set; }

        public void Bind(long entityId)
        {
            EntityId = entityId;
        }

        private void LateUpdate()
        {
            if (EntityId == 0 || SpaceWorld.Instance == null)
            {
                return;
            }

            if (!SpaceWorld.Instance.TryGetInterpolatedState(EntityId, out double3 position, out double3 direction))
            {
                return;
            }

            Vector3 worldPosition = FloatingOrigin.SimToWorld(position);
            var forward = new Vector3((float)direction.x, (float)direction.y, (float)direction.z);
            transform.SetPositionAndRotation(
                worldPosition,
                forward.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(forward, Vector3.up) : transform.rotation);
        }
    }
}
