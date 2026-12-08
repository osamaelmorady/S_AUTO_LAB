using UnityEngine;
using UnityEngine.InputSystem;

namespace Lab.CameraSystem
{
    public enum LabCameraMode { Chase, Orbit }

    [DisallowMultipleComponent]
    public sealed class LabCameraRig : MonoBehaviour
    {
        [SerializeField] private Transform target;
        [SerializeField] private LabCameraMode mode = LabCameraMode.Chase;
        [SerializeField] private Vector3 focusOffset = new Vector3(0f, 0.8f, 0f);
        [SerializeField] private float followSmoothTime = 0.12f;
        [SerializeField] private float rotationSmooth = 8f;
        [SerializeField] private float orbitSensitivity = 0.15f;
        [SerializeField] private float zoomSensitivity = 0.01f;
        [SerializeField] private float minimumDistance = 3.2f;
        [SerializeField] private float maximumDistance = 14f;
        [SerializeField] private float minimumPitch = 8f;
        [SerializeField] private float maximumPitch = 75f;
        [SerializeField] private LayerMask collisionMask = ~0;
        [SerializeField] private float collisionRadius = 0.18f;

        private readonly RaycastHit[] collisionHits = new RaycastHit[32];
        private Vector3 localOffset;
        private Vector3 velocity;
        private float yaw;
        private float pitch;
        private float distance;

        public void Configure(Transform newTarget, LabCameraMode newMode)
        {
            target = newTarget;
            mode = newMode;
            CaptureCurrentFraming();
        }

        private void Awake()
        {
            if (target == null)
            {
                GameObject player = GameObject.FindGameObjectWithTag("Player");
                if (player != null)
                    target = player.transform;
            }

            CaptureCurrentFraming();
        }

        private void OnEnable()
        {
            velocity = Vector3.zero;
            CaptureCurrentFraming();
        }

        private void LateUpdate()
        {
            if (target == null)
                return;

            Vector3 focus = target.position + target.TransformVector(focusOffset);
            Vector3 desired;

            if (mode == LabCameraMode.Orbit)
            {
                desired = CalculateOrbit(focus);
            }
            else
            {
                desired = target.TransformPoint(localOffset);
                Quaternion lookRotation = Quaternion.LookRotation(focus - transform.position, Vector3.up);
                transform.rotation = Quaternion.Slerp(
                    transform.rotation,
                    lookRotation,
                    1f - Mathf.Exp(-rotationSmooth * Time.deltaTime));
            }

            desired = ResolveExternalCollision(focus, desired);
            transform.position = followSmoothTime > 0f
                ? Vector3.SmoothDamp(transform.position, desired, ref velocity, followSmoothTime)
                : desired;

            if (mode == LabCameraMode.Orbit)
                transform.rotation = Quaternion.LookRotation(focus - transform.position, Vector3.up);
        }

        private Vector3 CalculateOrbit(Vector3 focus)
        {
            Mouse mouse = Mouse.current;
            if (mouse != null)
            {
                if (mouse.rightButton.isPressed)
                {
                    Vector2 delta = mouse.delta.ReadValue();
                    yaw += delta.x * orbitSensitivity;
                    pitch = Mathf.Clamp(pitch - delta.y * orbitSensitivity, minimumPitch, maximumPitch);
                }

                distance = Mathf.Clamp(
                    distance - mouse.scroll.ReadValue().y * zoomSensitivity,
                    minimumDistance,
                    maximumDistance);
            }

            return focus + Quaternion.Euler(pitch, yaw, 0f) * Vector3.back * distance;
        }

        private Vector3 ResolveExternalCollision(Vector3 focus, Vector3 desired)
        {
            Vector3 direction = desired - focus;
            float wantedDistance = direction.magnitude;
            if (wantedDistance <= 0.001f)
                return desired;

            int hitCount = Physics.SphereCastNonAlloc(
                focus,
                collisionRadius,
                direction.normalized,
                collisionHits,
                wantedDistance,
                collisionMask,
                QueryTriggerInteraction.Ignore);

            float nearestExternalHit = wantedDistance;
            for (int i = 0; i < hitCount; i++)
            {
                Collider hitCollider = collisionHits[i].collider;
                if (hitCollider == null || IsTargetCollider(hitCollider.transform))
                    continue;

                nearestExternalHit = Mathf.Min(nearestExternalHit, collisionHits[i].distance);
            }

            return nearestExternalHit < wantedDistance
                ? focus + direction.normalized * Mathf.Max(0.5f, nearestExternalHit - collisionRadius)
                : desired;
        }

        private bool IsTargetCollider(Transform hitTransform)
        {
            if (target == null || hitTransform == null)
                return false;

            return hitTransform == target || hitTransform.IsChildOf(target);
        }

        private void CaptureCurrentFraming()
        {
            if (target == null)
                return;

            localOffset = target.InverseTransformPoint(transform.position);
            Vector3 offset = transform.position - (target.position + target.TransformVector(focusOffset));
            distance = Mathf.Clamp(offset.magnitude, minimumDistance, maximumDistance);
            if (offset.sqrMagnitude < 0.0001f)
                offset = Vector3.back;

            Quaternion look = Quaternion.LookRotation(-offset.normalized, Vector3.up);
            yaw = look.eulerAngles.y;
            pitch = NormalizeAngle(look.eulerAngles.x);
        }

        private static float NormalizeAngle(float angle)
        {
            return angle > 180f ? angle - 360f : angle;
        }
    }
}
