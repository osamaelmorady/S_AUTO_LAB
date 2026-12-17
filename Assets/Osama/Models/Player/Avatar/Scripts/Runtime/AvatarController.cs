using System;
using UnityEngine;

namespace AIInstructor
{
    /// <summary>
    /// Single entry point for your AI layer. Wraps locomotion, procedural rig, gestures,
    /// lip-sync, blinking and ragdoll behind one simple C# API.
    /// Every long action accepts an optional callback (Completed / Interrupted / Failed).
    /// </summary>
    [DisallowMultipleComponent]
    public class AvatarController : MonoBehaviour
    {
        [Header("Components (auto-found if empty)")]
        public Animator animator;
        public AvatarLocomotion locomotion;
        public AvatarProceduralRig rig;
        public AvatarGestures gestures;
        public AvatarLipSync lipSync;
        public AvatarBlink blink;
        public AvatarRagdoll ragdoll;
        public AvatarTargetRegistry targets;
        public AvatarGrab grab;

        [Header("Behaviour")]
        [Tooltip("Glance ahead along the path while walking (if no explicit look target is set).")]
        public bool lookWhereWalking = true;
        [Tooltip("Head tracks the user whenever nothing else is being looked at.")]
        public bool lookAtUserWhenIdle = true;
        public string userTargetName = "user";
        [Range(0f, 1f)] public float idleLookWeight = 0.8f;

        public event Action<string> OnLog;

        bool explicitLook;          // the AI chose a look target
        bool walkLook;

        [Serializable]
        public class AvatarStatus
        {
            public float[] position;
            public float yaw;
            public bool moving, turning, speaking, fallen, gettingUp;
            public bool armsBusy, headBusy, bodyBusy;
            public float speed;
            public float[] destination;
            public string holding;
        }

        void Awake()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>();
            if (locomotion == null) locomotion = GetComponentInChildren<AvatarLocomotion>();
            if (rig == null) rig = GetComponentInChildren<AvatarProceduralRig>();
            if (gestures == null) gestures = GetComponentInChildren<AvatarGestures>();
            if (lipSync == null) lipSync = GetComponentInChildren<AvatarLipSync>();
            if (blink == null) blink = GetComponentInChildren<AvatarBlink>();
            if (ragdoll == null) ragdoll = GetComponentInChildren<AvatarRagdoll>();
            if (targets == null) targets = GetComponentInChildren<AvatarTargetRegistry>();
            if (grab == null) grab = GetComponentInChildren<AvatarGrab>();
        }

        void Update()
        {
            if (rig == null || IsDown) return;
            if (explicitLook) return;
            if (lookWhereWalking && locomotion != null && locomotion.IsMoving)
            {
                Vector3 ahead = transform.position + (locomotion.Agent.desiredVelocity.sqrMagnitude > 0.01f
                    ? locomotion.Agent.desiredVelocity.normalized * 3f : rig.frame.Forward(transform) * 3f);
                rig.LookAt(ahead + Vector3.up * 1.45f, 0.5f);
                walkLook = true;
                return;
            }
            if (lookAtUserWhenIdle && ResolveTransform(userTargetName, out Transform user))
            {
                rig.LookAt(user, idleLookWeight);
                walkLook = false;
                return;
            }
            if (walkLook) { rig.ClearLook(); walkLook = false; }
        }

        // ------------------------------------------------------------------ helpers
        public bool IsDown => ragdoll != null && ragdoll.IsDown;
        public bool IsSpeaking => lipSync != null && lipSync.IsSpeaking;
        public bool IsMoving => locomotion != null && locomotion.IsMoving;

        public bool ResolveTransform(string name, out Transform t)
        {
            t = null;
            return targets != null ? targets.TryResolve(name, out t) : false;
        }

        bool Guard(Action<ActionResult> cb)
        {
            if (!IsDown) return true;
            cb?.Invoke(ActionResult.Failed);
            return false;
        }

        // ------------------------------------------------------------------ locomotion
        /// <summary>Walk to a world point using NavMesh path-finding.</summary>
        public bool WalkTo(Vector3 point, float speed = -1f, float stopDistance = -1f, Action<ActionResult> onDone = null,
                           float? faceYaw = null, Transform faceTarget = null)
        {
            if (!Guard(onDone) || locomotion == null) return false;
            return locomotion.MoveTo(point, speed, stopDistance, onDone, faceYaw, faceTarget);
        }

        /// <summary>Walk to a named target (registry / GameObject name). Stops in front of it and faces it.</summary>
        public bool WalkTo(string targetName, float speed = -1f, float stopDistance = 0.8f, Action<ActionResult> onDone = null)
        {
            if (!ResolveTransform(targetName, out Transform t)) { onDone?.Invoke(ActionResult.Failed); return false; }
            return WalkTo(t.position, speed, stopDistance, onDone, null, t);
        }

        public bool RunTo(Vector3 point, Action<ActionResult> onDone = null)
            => WalkTo(point, locomotion != null ? locomotion.runSpeed : 3f, -1f, onDone);

        public void Stop() { if (locomotion) locomotion.Stop(); }

        /// <summary>Turn on the spot to a world yaw (degrees, 0 = +Z, 90 = +X).</summary>
        public void TurnTo(float yaw, Action<ActionResult> onDone = null)
        {
            if (!Guard(onDone) || locomotion == null) return;
            locomotion.TurnToYaw(yaw, onDone);
        }

        public void TurnToward(Vector3 point, Action<ActionResult> onDone = null)
        {
            if (!Guard(onDone) || locomotion == null) return;
            locomotion.TurnToPoint(point, onDone);
        }

        /// <summary>Turn by a relative angle (+ = right).</summary>
        public void TurnBy(float degrees, Action<ActionResult> onDone = null)
            => TurnTo(rig != null ? rig.frame.Yaw(transform) + degrees : transform.eulerAngles.y + degrees, onDone);

        /// <summary>Instantly place the avatar (snaps to NavMesh).</summary>
        public void Teleport(Vector3 position, float? yaw = null) { if (locomotion) locomotion.Teleport(position, yaw); }

        public float Yaw => rig != null ? rig.frame.Yaw(transform) : transform.eulerAngles.y;

        // ------------------------------------------------------------------ head
        public void LookAt(Transform t, float weight = 1f) { if (rig) { rig.LookAt(t, weight); explicitLook = t != null; } }
        public void LookAt(Vector3 p, float weight = 1f) { if (rig) { rig.LookAt(p, weight); explicitLook = true; } }
        public bool LookAt(string name, float weight = 1f)
        {
            if (!ResolveTransform(name, out Transform t)) return false;
            LookAt(t, weight);
            return true;
        }
        /// <summary>Stop looking at the explicit target (returns to idle behaviour).</summary>
        public void LookForward() { explicitLook = false; if (rig) rig.ClearLook(); }

        public void Nod(int count = 2, Action<ActionResult> onDone = null) { if (Guard(onDone)) gestures.Nod(count, 12f, onDone); }
        public void ShakeHead(int count = 2, Action<ActionResult> onDone = null) { if (Guard(onDone)) gestures.ShakeHead(count, 14f, onDone); }
        /// <summary>Additive head rotation (yaw +right, pitch +down, roll +right). duration &lt; 0 = persistent.</summary>
        public void HeadPose(float yaw, float pitch, float roll, float duration = -1f, Action<ActionResult> onDone = null)
        { if (Guard(onDone)) gestures.HeadPose(yaw, pitch, roll, duration, onDone); }
        public void ResetHead() { if (gestures) gestures.ResetHead(); }

        // ------------------------------------------------------------------ arms
        public void PointAt(Vector3 p, HandSide side = HandSide.Auto, float duration = 2.5f, Action<ActionResult> onDone = null)
        { if (Guard(onDone)) gestures.PointAt(p, side, duration, null, onDone); }
        public void PointAt(Transform t, HandSide side = HandSide.Auto, float duration = 2.5f, Action<ActionResult> onDone = null)
        { if (Guard(onDone) && t != null) gestures.PointAt(t.position, side, duration, t, onDone); }
        public void Present(Vector3 p, HandSide side = HandSide.Auto, float duration = 2.5f, Action<ActionResult> onDone = null)
        { if (Guard(onDone)) gestures.Present(p, side, duration, null, onDone); }
        public void ReachTo(Vector3 p, HandSide side = HandSide.Auto, float duration = -1f, Action<ActionResult> onDone = null)
        { if (Guard(onDone)) gestures.ReachTo(p, side, duration, onDone); }
        public void Wave(HandSide side = HandSide.Right, float duration = 2f, Action<ActionResult> onDone = null)
        { if (Guard(onDone)) gestures.Wave(side, duration, onDone); }
        public void Explain(float duration = 4f, float energy = 1f, Action<ActionResult> onDone = null)
        { if (Guard(onDone)) gestures.Explain(duration, energy, onDone); }
        public void Think(float duration = 2.5f, Action<ActionResult> onDone = null)
        { if (Guard(onDone)) gestures.Think(duration, onDone); }
        public void Shrug(Action<ActionResult> onDone = null) { if (Guard(onDone)) gestures.Shrug(onDone); }
        public void ReleaseHands() { if (gestures) gestures.StopArms(); }

        // ------------------------------------------------------------------ body
        /// <summary>Waist bend in degrees: forward (+) / back (-), side (+right), twist (+right). hold &lt; 0 = keep.</summary>
        public void Bend(float forward, float side = 0f, float twist = 0f, float hold = -1f, Action<ActionResult> onDone = null)
        { if (Guard(onDone)) gestures.Bend(forward, side, twist, hold, onDone); }
        public void Crouch(float amount, float hold = -1f, Action<ActionResult> onDone = null)
        { if (Guard(onDone)) gestures.Crouch(amount, hold, onDone); }
        public void Bow(float angle = 30f, Action<ActionResult> onDone = null) { if (Guard(onDone)) gestures.Bow(angle, onDone); }
        public void ResetBody() { if (gestures) gestures.ResetBody(); }

        /// <summary>Cancel all gestures and return to the neutral animated pose.</summary>
        public void ResetPose()
        {
            if (gestures) gestures.StopAll();
            LookForward();
        }

        // ------------------------------------------------------------------ falling
        /// <summary>Fall with a push in a world direction. force ~150 (stumble) .. 450 (hard hit).</summary>
        public void Fall(Vector3 direction, float force = 250f, Vector3? hitPoint = null)
        {
            if (ragdoll == null || IsDown) return;
            if (gestures) gestures.StopAll();
            if (lipSync) lipSync.StopSpeaking();
            Vector3 d = direction.sqrMagnitude > 1e-6f ? direction.normalized : -rig.frame.Forward(transform);
            ragdoll.Fall(d * force, hitPoint);
        }

        public void FallBackward(float force = 250f) => Fall(-rig.frame.Forward(transform) + Vector3.up * 0.1f, force);
        public void FallForward(float force = 250f) => Fall(rig.frame.Forward(transform) + Vector3.up * 0.1f, force);
        /// <summary>Collapse on the spot (faint) with no push.</summary>
        public void Collapse() => Fall(Vector3.down, 30f);

        public void GetUp(Action<ActionResult> onDone = null)
        {
            if (ragdoll == null) { onDone?.Invoke(ActionResult.Failed); return; }
            ragdoll.GetUp(onDone);
        }

        // ------------------------------------------------------------------ grabbing
        /// <summary>Walk to an object, pick it up and hold it.</summary>
        public void PickUp(Transform obj, HandSide side = HandSide.Auto, Action<ActionResult> onDone = null)
        {
            if (!Guard(onDone)) return;
            if (grab == null) { onDone?.Invoke(ActionResult.Failed); return; }
            grab.PickUp(obj, side, onDone);
        }

        public bool PickUp(string objectName, HandSide side = HandSide.Auto, Action<ActionResult> onDone = null)
        {
            if (!ResolveTransform(objectName, out Transform t)) { onDone?.Invoke(ActionResult.Failed); return false; }
            PickUp(t, side, onDone);
            return true;
        }

        /// <summary>Hold the carried object up in front of the user and turn it slowly.</summary>
        public void ShowHeld(float duration = 3f, Action<ActionResult> onDone = null)
        {
            if (!Guard(onDone)) return;
            if (grab == null) { onDone?.Invoke(ActionResult.Failed); return; }
            grab.Show(duration, onDone);
        }

        /// <summary>Put the carried object down at a point (walks there if needed).</summary>
        public void PutDown(Vector3 point, Action<ActionResult> onDone = null)
        {
            if (!Guard(onDone)) return;
            if (grab == null) { onDone?.Invoke(ActionResult.Failed); return; }
            grab.PutDown(point, onDone);
        }

        public bool PutDown(string placeName, Action<ActionResult> onDone = null)
        {
            if (!ResolveTransform(placeName, out Transform t)) { onDone?.Invoke(ActionResult.Failed); return false; }
            PutDown(t.position, onDone);
            return true;
        }

        public void Drop() { if (grab) grab.Drop(); }
        public Transform HeldObject => grab != null ? grab.Held : null;

        // ------------------------------------------------------------------ speech
        public void Speak(AudioClip clip, float volume = 1f) { if (lipSync) lipSync.Speak(clip, volume); }
        public void StopSpeaking() { if (lipSync) lipSync.StopSpeaking(); }

        // ------------------------------------------------------------------ state
        public AvatarStatus GetStatus()
        {
            var p = transform.position;
            var s = new AvatarStatus
            {
                position = new[] { p.x, p.y, p.z },
                yaw = Yaw,
                moving = IsMoving,
                turning = locomotion != null && locomotion.IsTurning,
                speaking = IsSpeaking,
                fallen = ragdoll != null && ragdoll.State == AvatarRagdoll.RagdollState.Ragdoll,
                gettingUp = ragdoll != null && ragdoll.State == AvatarRagdoll.RagdollState.GettingUp,
                armsBusy = gestures != null && gestures.ArmsBusy,
                headBusy = gestures != null && gestures.HeadBusy,
                bodyBusy = gestures != null && gestures.BodyBusy,
                speed = locomotion != null ? locomotion.CurrentSpeed : 0f,
            };
            if (IsMoving) { var d = locomotion.Destination; s.destination = new[] { d.x, d.y, d.z }; }
            s.holding = grab != null && grab.Held != null ? grab.Held.name : "";
            return s;
        }

        public string GetStatusJson() => JsonUtility.ToJson(GetStatus());

        internal void Log(string msg) => OnLog?.Invoke(msg);
    }
}
