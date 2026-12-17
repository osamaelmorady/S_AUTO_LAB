using System;
using UnityEngine;
using UnityEngine.AI;

namespace AIInstructor
{
    /// <summary>
    /// Moves the avatar on the floor with a NavMeshAgent (path-finding around lab obstacles),
    /// turns it smoothly, and feeds the Animator locomotion blend tree (Speed / Turn).
    /// Root motion is OFF: the agent owns the position, this script owns the rotation.
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent))]
    [DisallowMultipleComponent]
    public class AvatarLocomotion : MonoBehaviour
    {
        [Header("References")]
        public Animator animator;

        [Header("Speeds")]
        [Tooltip("Default walking speed (m/s). Match the speed your walk clip was authored at.")]
        public float walkSpeed = 1.3f;
        [Tooltip("Running speed (m/s) used when a command asks for run=true.")]
        public float runSpeed = 3.2f;
        [Tooltip("Turn rate while walking (deg/s).")]
        public float turnSpeed = 240f;
        [Tooltip("Turn rate when turning on the spot (deg/s).")]
        public float turnInPlaceSpeed = 150f;
        [Tooltip("If the path bends more than this, the avatar slows down and turns first.")]
        public float turnInPlaceAngle = 65f;
        public float defaultStopDistance = 0.35f;

        [Header("Animator parameters (leave empty to skip)")]
        public string speedParam = "Speed";
        public string turnParam = "Turn";
        public float animatorDamping = 8f;

        public CharacterFrame frame = new CharacterFrame();

        public bool IsMoving { get; private set; }
        public bool IsTurning { get; private set; }
        public bool IsSuspended { get; private set; }
        public Vector3 Destination { get; private set; }
        public float CurrentSpeed => smoothSpeed;
        public NavMeshAgent Agent => agent;

        public event Action OnArrived;

        NavMeshAgent agent;
        Action<ActionResult> moveCallback, turnCallback;
        float moveSpeed, smoothSpeed, smoothTurn, turnTargetYaw, prevYaw;
        float? finalYaw;
        Transform faceAfterArrival;
        bool hasSpeedParam, hasTurnParam;

        void Awake()
        {
            agent = GetComponent<NavMeshAgent>();
            if (animator == null) animator = GetComponentInChildren<Animator>();
            agent.updateRotation = false;
            agent.updatePosition = true;
            agent.autoBraking = true;
            if (animator != null)
            {
                animator.applyRootMotion = false;
                foreach (var p in animator.parameters)
                {
                    if (p.name == speedParam) hasSpeedParam = true;
                    if (p.name == turnParam) hasTurnParam = true;
                }
            }
            frame.Calibrate(transform, animator);
            prevYaw = frame.Yaw(transform);
        }

        // ------------------------------------------------------------------ public API
        /// <summary>Walk (or run) to a point on the NavMesh. Callback fires on arrival, interruption or failure.</summary>
        public bool MoveTo(Vector3 point, float speed = -1f, float stopDistance = -1f,
                           Action<ActionResult> onDone = null, float? faceYaw = null, Transform faceTarget = null)
        {
            if (IsSuspended || agent == null || !agent.enabled || !agent.isOnNavMesh)
            {
                onDone?.Invoke(ActionResult.Failed);
                return false;
            }
            if (!NavMesh.SamplePosition(point, out NavMeshHit hit, 1.5f, NavMesh.AllAreas))
            {
                onDone?.Invoke(ActionResult.Failed);
                return false;
            }
            CancelMove(ActionResult.Interrupted);
            CancelTurn(ActionResult.Interrupted);
            moveSpeed = speed > 0f ? speed : walkSpeed;
            agent.speed = moveSpeed;
            agent.stoppingDistance = stopDistance >= 0f ? stopDistance : defaultStopDistance;
            agent.isStopped = false;
            if (!agent.SetDestination(hit.position))
            {
                onDone?.Invoke(ActionResult.Failed);
                return false;
            }
            Destination = hit.position;
            finalYaw = faceYaw;
            faceAfterArrival = faceTarget;
            moveCallback = onDone;
            IsMoving = true;
            return true;
        }

        /// <summary>Stop walking immediately (decelerates).</summary>
        public void Stop()
        {
            CancelMove(ActionResult.Interrupted);
            CancelTurn(ActionResult.Interrupted);
        }

        /// <summary>Turn on the spot to a world yaw in degrees (0 = +Z).</summary>
        public void TurnToYaw(float yaw, Action<ActionResult> onDone = null)
        {
            if (IsSuspended) { onDone?.Invoke(ActionResult.Failed); return; }
            CancelTurn(ActionResult.Interrupted);
            turnTargetYaw = yaw;
            turnCallback = onDone;
            IsTurning = true;
        }

        /// <summary>Turn on the spot to face a world point.</summary>
        public void TurnToPoint(Vector3 point, Action<ActionResult> onDone = null)
        {
            Vector3 d = point - transform.position;
            d.y = 0f;
            if (d.sqrMagnitude < 1e-4f) { onDone?.Invoke(ActionResult.Completed); return; }
            TurnToYaw(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, onDone);
        }

        /// <summary>Instantly place the avatar (snapped to the NavMesh) and set its yaw.</summary>
        public void Teleport(Vector3 position, float? yaw = null)
        {
            Stop();
            if (NavMesh.SamplePosition(position, out NavMeshHit hit, 2f, NavMesh.AllAreas)) position = hit.position;
            if (agent != null && agent.enabled) agent.Warp(position);
            else transform.position = position;
            if (yaw.HasValue) frame.SetYaw(transform, yaw.Value);
            prevYaw = frame.Yaw(transform);
        }

        /// <summary>Used by the ragdoll: freezes navigation while the body is physical.</summary>
        public void SetSuspended(bool suspended)
        {
            if (suspended == IsSuspended) return;
            IsSuspended = suspended;
            if (suspended)
            {
                Stop();
                if (agent != null) agent.enabled = false;
                smoothSpeed = 0f;
            }
            else if (agent != null)
            {
                agent.enabled = true;
                if (NavMesh.SamplePosition(transform.position, out NavMeshHit hit, 2f, NavMesh.AllAreas))
                    agent.Warp(hit.position);
                prevYaw = frame.Yaw(transform);
            }
        }

        // ------------------------------------------------------------------ update
        void Update()
        {
            if (IsSuspended) return;
            float dt = Time.deltaTime;

            if (IsMoving)
            {
                if (agent.pathStatus == NavMeshPathStatus.PathInvalid)
                {
                    CancelMove(ActionResult.Failed);
                }
                else
                {
                    Vector3 desired = agent.desiredVelocity;
                    desired.y = 0f;
                    if (desired.sqrMagnitude > 0.0025f)
                    {
                        float ang = AvatarMath.SignedYaw(frame.Forward(transform), desired);
                        // Slow down for sharp corners so the avatar turns instead of sliding sideways.
                        float k = Mathf.InverseLerp(turnInPlaceAngle, turnInPlaceAngle * 0.5f, Mathf.Abs(ang));
                        agent.speed = Mathf.Lerp(moveSpeed * 0.12f, moveSpeed, k);
                        RotateYaw(ang, turnSpeed * dt);
                    }
                    if (!agent.pathPending)
                    {
                        Vector3 flat = Destination - transform.position;
                        flat.y = 0f;
                        bool close = agent.hasPath
                            ? agent.remainingDistance <= agent.stoppingDistance + 0.03f
                            : flat.magnitude <= agent.stoppingDistance + 0.05f;
                        if (close) Arrive();
                    }
                }
            }

            if (IsTurning)
            {
                float delta = Mathf.DeltaAngle(frame.Yaw(transform), turnTargetYaw);
                RotateYaw(delta, turnInPlaceSpeed * dt);
                if (Mathf.Abs(delta) < 1.5f)
                {
                    IsTurning = false;
                    var cb = turnCallback;
                    turnCallback = null;
                    cb?.Invoke(ActionResult.Completed);
                }
            }

            // Animator feed
            Vector3 v = agent.enabled ? agent.velocity : Vector3.zero;
            v.y = 0f;
            smoothSpeed = AvatarMath.Damp(smoothSpeed, v.magnitude, animatorDamping, dt);
            float yaw = frame.Yaw(transform);
            float yawRate = dt > 0f ? Mathf.DeltaAngle(prevYaw, yaw) / dt : 0f;
            prevYaw = yaw;
            smoothTurn = AvatarMath.Damp(smoothTurn, Mathf.Clamp(yawRate / 180f, -1f, 1f), animatorDamping, dt);
            if (animator != null && animator.isActiveAndEnabled)
            {
                if (hasSpeedParam) animator.SetFloat(speedParam, smoothSpeed);
                if (hasTurnParam) animator.SetFloat(turnParam, smoothTurn);
            }
        }

        void RotateYaw(float deltaDeg, float maxStep)
        {
            float step = Mathf.Clamp(deltaDeg, -maxStep, maxStep);
            transform.rotation = Quaternion.AngleAxis(step, Vector3.up) * transform.rotation;
        }

        void Arrive()
        {
            IsMoving = false;
            if (agent.enabled && agent.isOnNavMesh) agent.ResetPath();
            var cb = moveCallback;
            moveCallback = null;
            OnArrived?.Invoke();
            if (faceAfterArrival != null) { TurnToPoint(faceAfterArrival.position, r => cb?.Invoke(r)); return; }
            if (finalYaw.HasValue) { TurnToYaw(finalYaw.Value, r => cb?.Invoke(r)); return; }
            cb?.Invoke(ActionResult.Completed);
        }

        void CancelMove(ActionResult reason)
        {
            if (!IsMoving) return;
            IsMoving = false;
            if (agent != null && agent.enabled && agent.isOnNavMesh) agent.ResetPath();
            var cb = moveCallback;
            moveCallback = null;
            cb?.Invoke(reason);
        }

        void CancelTurn(ActionResult reason)
        {
            if (!IsTurning) return;
            IsTurning = false;
            var cb = turnCallback;
            turnCallback = null;
            cb?.Invoke(reason);
        }
    }
}
