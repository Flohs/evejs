using UnityEngine;

namespace EveJs.Movement.Unity
{
    /// <summary>
    /// Minimal chase camera for the demo scene: follows the FloatingOrigin focus
    /// ship at a configurable offset. Works together with FloatingOrigin on the
    /// same GameObject — the target's transform is already origin-relative, so the
    /// camera itself never needs rebasing.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public class SimpleShipCamera : MonoBehaviour
    {
        [Tooltip("Followed ship. Defaults to the FloatingOrigin focus.")]
        public ShipEntity target;

        [Min(1f)] public float distance = 250f;
        public float height = 80f;
        [Range(0.01f, 1f)] public float smoothing = 0.15f;

        private void LateUpdate()
        {
            ShipEntity resolved = target != null
                ? target
                : FloatingOrigin.Instance != null ? FloatingOrigin.Instance.Focus : null;
            if (resolved == null)
            {
                return;
            }

            Transform shipTransform = resolved.transform;
            Vector3 desired = shipTransform.position - shipTransform.forward * distance + Vector3.up * height;
            transform.position = Vector3.Lerp(transform.position, desired, smoothing);
            transform.rotation = Quaternion.Slerp(
                transform.rotation,
                Quaternion.LookRotation(shipTransform.position - transform.position, Vector3.up),
                smoothing);
        }
    }
}
