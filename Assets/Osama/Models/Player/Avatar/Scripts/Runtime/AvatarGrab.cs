using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace AIInstructor
{
    /// <summary>
    /// Lets the avatar pick up, hold, show, put down and drop objects (e.g. XR Grab Interactables).
    /// PickUp: walk to the object, crouch/bend if it is low, reach, attach it to the hand, stand up and hold it.
    /// While held, the object's physics and XR interactable components are paused and restored on release.
    /// No compile-time dependency on the XR Interaction Toolkit (any component whose type name contains
    /// "Interactable" is paused while the avatar holds the object).
    /// </summary>
    [DefaultExecutionOrder(190)]
    [DisallowMultipleComponent]
    public class AvatarGrab : MonoBehaviour
    {
        public AvatarController avatar;

        [Header("Approach")]
        [Tooltip("Distance from the object where the avatar stops walking (m).")]
        public float approachDistance = 0.35f;
        [Tooltip("Objects below this height (m above the feet) make him crouch.")]
        public float lowObjectHeight = 0.85f;
        [Tooltip("Max time to reach the object with the hand (s).")]
        public float reachTime = 1.4f;
        [Tooltip("If the hand ends up within this distance of the object, the object slides into the hand (m).")]
        public float maxSnapDistance = 0.35f;

        [Header("Holding")]
        [Tooltip("Hand position while holding, character space (x right, y up, z forward).")]
        public Vector3 holdPose = new Vector3(0.14f, 1.18f, 0.36f);
        [Tooltip("Hand position while showing the object to the user.")]
        public Vector3 showPose = new Vector3(0.10f, 1.36f, 0.42f);

        public Transform Held { get; private set; }
        public HandSide HeldHand { get; private set; } = HandSide.Right;
        public bool IsHolding => Held != null;
        public bool IsBusy => co != null;

        class Saved
        {
            public Transform parent;
            public Rigidbody rb;
            public bool kinematic, gravity;
            public List<Collider> cols = new List<Collider>();
            public List<Behaviour> interactables = new List<Behaviour>();
        }

        Saved saved;
        Coroutine co;
        Action<ActionResult> coCb;
        bool holdActive;
        Vector3 holdTarget;
        float showSpin;

        AvatarProceduralRig Rig => avatar.rig;
        Transform Root => avatar.transform;
        CharacterFrame Frame => avatar.rig.frame;

        void Awake()
        {
            if (avatar == null) avatar = GetComponent<AvatarController>();
        }

        void Start()
        {
            if (avatar != null && avatar.ragdoll != null) avatar.ragdoll.OnFell += () => Drop();
        }

        // ------------------------------------------------------------------ public API
        /// <summary>Walk to the object, pick it up and hold it.</summary>
        public void PickUp(Transform obj, HandSide side = HandSide.Auto, Action<ActionResult> onDone = null)
        {
            if (obj == null) { onDone?.Invoke(ActionResult.Failed); return; }
            Run(PickUpRoutine(obj, side), onDone);
        }

        /// <summary>Raise the held object in front of the user and slowly turn it (duration in seconds).</summary>
        public void Show(float duration = 3f, Action<ActionResult> onDone = null)
        {
            if (!IsHolding) { onDone?.Invoke(ActionResult.Failed); return; }
            Run(ShowRoutine(duration), onDone);
        }

        /// <summary>Walk to a spot and put the held object down there.</summary>
        public void PutDown(Vector3 point, Action<ActionResult> onDone = null)
        {
            if (!IsHolding) { onDone?.Invoke(ActionResult.Failed); return; }
            Run(PutDownRoutine(point), onDone);
        }

        /// <summary>Let go immediately (the object falls with physics).</summary>
        public void Drop()
        {
            if (co != null) { StopCoroutine(co); co = null; var c = coCb; coCb = null; c?.Invoke(ActionResult.Interrupted); }
            Release();
            if (Rig != null) { Rig.SetCrouch(0f); Rig.SetBend(0f); }
        }

        // ------------------------------------------------------------------ routines
        void Run(IEnumerator e, Action<ActionResult> cb)
        {
            if (co != null) { StopCoroutine(co); var c = coCb; coCb = null; c?.Invoke(ActionResult.Interrupted); }
            coCb = cb;
            co = StartCoroutine(Wrap(e));
        }

        IEnumerator Wrap(IEnumerator e)
        {
            yield return null;
            yield return e;
        }

        void Finish(ActionResult r)
        {
            co = null;
            var c = coCb;
            coCb = null;
            c?.Invoke(r);
        }

        IEnumerator PickUpRoutine(Transform obj, HandSide side)
        {
            if (IsHolding && Held != obj) Release();

            // 1) walk to the object
            Vector3 flat = obj.position; flat.y = Root.position.y;
            if ((flat - Root.position).magnitude > approachDistance + 0.15f)
            {
                bool walked = false; ActionResult wr = ActionResult.Failed;
                // if the object sits on furniture, the closest walkable point is already away from it:
                // walk all the way to that point instead of stopping early
                float stop = approachDistance;
                if (UnityEngine.AI.NavMesh.SamplePosition(obj.position, out UnityEngine.AI.NavMeshHit nh, 1.5f, UnityEngine.AI.NavMesh.AllAreas))
                {
                    Vector3 gap = obj.position - nh.position; gap.y = 0f;
                    if (gap.magnitude > 0.2f) stop = 0.05f;
                }
                avatar.WalkTo(obj.position, -1f, stop, r => { walked = true; wr = r; }, null, obj);
                while (!walked) yield return null;
                if (wr != ActionResult.Completed) { Finish(wr); yield break; }
            }
            else
            {
                bool turned = false;
                avatar.TurnToward(obj.position, r => turned = true);
                while (!turned) yield return null;
            }

            // 2) prepare: look, choose hand, crouch / bend
            avatar.LookAt(obj);
            if (avatar.gestures) avatar.gestures.StopArms();
            if (side == HandSide.Auto || side == HandSide.Both)
                side = Frame.WorldToLocal(Root, obj.position).x >= 0f ? HandSide.Right : HandSide.Left;
            HeldHand = side;

            Bounds b = ObjectBounds(obj);
            float h = b.center.y - Root.position.y;
            float crouch = Mathf.Clamp01((lowObjectHeight - h) / 0.6f) * 0.85f;
            float horiz = Frame.WorldToLocal(Root, b.center).z;
            // lean further forward the farther the object is (extends the reach over a table)
            float bend = Mathf.Clamp((lowObjectHeight + 0.3f - h) * 45f, 0f, 35f) + Mathf.Clamp((horiz - 0.30f) * 90f, 0f, 30f);
            bend = Mathf.Min(bend, 55f);
            Rig.SetCrouch(crouch);
            Rig.SetBend(bend);
            yield return new WaitForSeconds(0.45f);

            // 3) reach
            Transform hand = Rig.HandBone(side);
            float t = 0f, dist = 1f;
            while (t < reachTime)
            {
                Transform sh = Rig.Shoulder(side);
                Vector3 p = Vector3.Lerp(b.ClosestPoint(sh.position), b.center, 0.35f);
                Vector3 fingers = Vector3.Slerp((p - sh.position).normalized, Vector3.down, 0.35f);
                Vector3 palm = (b.center - p).sqrMagnitude > 1e-6f ? (b.center - p).normalized : Vector3.down;
                Rig.SetHandGoal(side, p, Rig.HandRotation(side, fingers, palm),
                                sh.position + Vector3.down * 0.35f + Frame.Right(Root) * (side == HandSide.Left ? -0.3f : 0.3f));
                dist = Vector3.Distance(hand.position, p);
                if (t > 0.35f && dist < 0.04f) break;
                t += Time.deltaTime;
                yield return null;
            }
            if (dist > maxSnapDistance)
            {
                Debug.LogWarning($"[AvatarGrab] '{obj.name}' is out of reach ({dist:0.00} m from the hand). " +
                                 "Move it closer to the walkable area or raise 'Max Snap Distance'.", obj);
                Rig.ReleaseHand(side);
                Rig.SetCrouch(0f); Rig.SetBend(0f);
                avatar.LookForward();
                Finish(ActionResult.Failed);
                yield break;
            }

            // 4) attach (if the hand stopped a bit short, the object slides into the hand), stand up, hold
            Attach(obj, hand);
            Vector3 startLocal = obj.localPosition;
            Vector3 endLocal = hand.InverseTransformPoint(hand.position + (obj.position - Vector3.Lerp(b.ClosestPoint(hand.position), b.center, 0.35f)));
            if (dist > 0.04f)
            {
                for (float k = 0f; k < 1f; k += Time.deltaTime / 0.25f)
                {
                    obj.localPosition = Vector3.Lerp(startLocal, endLocal, AvatarMath.SmoothStep01(k));
                    yield return null;
                }
                obj.localPosition = endLocal;
            }
            Rig.SetCrouch(0f);
            Rig.SetBend(0f);
            holdTarget = holdPose;
            holdActive = true;
            avatar.LookAt(obj);
            yield return new WaitForSeconds(0.6f);
            avatar.LookAt("user");
            Finish(ActionResult.Completed);
        }

        IEnumerator ShowRoutine(float duration)
        {
            avatar.LookAt(Held);
            holdTarget = showPose;
            float t = 0f;
            while (t < duration)
            {
                showSpin = Mathf.Sin(t * 1.6f) * 35f;
                if (t > duration * 0.5f) avatar.LookAt("user");
                t += Time.deltaTime;
                yield return null;
            }
            showSpin = 0f;
            holdTarget = holdPose;
            yield return new WaitForSeconds(0.3f);
            Finish(ActionResult.Completed);
        }

        IEnumerator PutDownRoutine(Vector3 point)
        {
            Vector3 flat = point; flat.y = Root.position.y;
            if ((flat - Root.position).magnitude > approachDistance + 0.2f)
            {
                bool walked = false; ActionResult wr = ActionResult.Failed;
                avatar.WalkTo(point, -1f, approachDistance, r => { walked = true; wr = r; });
                while (!walked) yield return null;
                if (wr != ActionResult.Completed) { Finish(wr); yield break; }
            }
            bool turned = false;
            avatar.TurnToward(point, r => turned = true);
            while (!turned) yield return null;

            avatar.LookAt(point);
            Bounds b = ObjectBounds(Held);
            float lift = Mathf.Max(0.02f, b.extents.y);
            float h = point.y - Root.position.y;
            Rig.SetCrouch(Mathf.Clamp01((lowObjectHeight - h) / 0.6f) * 0.85f);
            Rig.SetBend(Mathf.Clamp((lowObjectHeight + 0.3f - h) * 45f, 0f, 35f));
            holdActive = false;
            float t = 0f;
            HandSide side = HeldHand;
            Transform hand = Rig.HandBone(side);
            Vector3 offset = Held.position - hand.position;     // keep the object where it sits in the hand
            while (t < reachTime)
            {
                Transform sh = Rig.Shoulder(side);
                Vector3 goal = point + Vector3.up * (lift + 0.01f) - offset;
                Rig.SetHandGoal(side, goal, null, sh.position + Vector3.down * 0.35f);
                if (t > 0.4f && Vector3.Distance(hand.position, goal) < 0.04f) break;
                t += Time.deltaTime;
                yield return null;
            }
            Release();
            Rig.ReleaseHand(side);
            Rig.SetCrouch(0f);
            Rig.SetBend(0f);
            yield return new WaitForSeconds(0.4f);
            avatar.LookAt("user");
            Finish(ActionResult.Completed);
        }

        // ------------------------------------------------------------------ hold every frame
        void LateUpdate()
        {
            if (!holdActive || Held == null || Rig == null || avatar.IsDown) return;
            HandSide s = HeldHand;
            float sx = s == HandSide.Left ? -1f : 1f;
            Vector3 local = new Vector3(holdTarget.x * sx, holdTarget.y, holdTarget.z);
            Vector3 pos = Frame.LocalToWorld(Root, local);
            Vector3 fingers = Quaternion.AngleAxis(showSpin, Vector3.up) * Frame.DirToWorld(Root, new Vector3(-0.3f * sx, 0.1f, 1f));
            Quaternion rot = Rig.HandRotation(s, fingers, Vector3.up);
            Rig.SetHandGoal(s, pos, rot, Frame.LocalToWorld(Root, new Vector3(0.32f * sx, 1.0f, -0.05f)));
        }

        // ------------------------------------------------------------------ attach / release
        void Attach(Transform obj, Transform hand)
        {
            saved = new Saved { parent = obj.parent };
            saved.rb = obj.GetComponent<Rigidbody>();
            if (saved.rb != null)
            {
                saved.kinematic = saved.rb.isKinematic;
                saved.gravity = saved.rb.useGravity;
                saved.rb.isKinematic = true;
                saved.rb.useGravity = false;
            }
            foreach (var c in obj.GetComponentsInChildren<Collider>())
                if (c.enabled) { c.enabled = false; saved.cols.Add(c); }
            foreach (var bhv in obj.GetComponentsInChildren<Behaviour>())
                if (bhv.enabled && bhv.GetType().Name.Contains("Interactable")) { bhv.enabled = false; saved.interactables.Add(bhv); }
            obj.SetParent(hand, true);
            Held = obj;
        }

        void Release()
        {
            holdActive = false;
            if (Held == null) return;
            Transform obj = Held;
            Held = null;
            obj.SetParent(saved != null ? saved.parent : null, true);
            if (saved != null)
            {
                if (saved.rb != null) { saved.rb.isKinematic = saved.kinematic; saved.rb.useGravity = saved.gravity; }
                foreach (var c in saved.cols) if (c) c.enabled = true;
                foreach (var bhv in saved.interactables) if (bhv) bhv.enabled = true;
            }
            saved = null;
            if (Rig != null) Rig.ReleaseHand(HeldHand);
        }

        static Bounds ObjectBounds(Transform obj)
        {
            var rs = obj.GetComponentsInChildren<Renderer>();
            if (rs.Length > 0)
            {
                Bounds b = rs[0].bounds;
                for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
                return b;
            }
            var cs = obj.GetComponentsInChildren<Collider>();
            if (cs.Length > 0)
            {
                Bounds b = cs[0].bounds;
                for (int i = 1; i < cs.Length; i++) b.Encapsulate(cs[i].bounds);
                return b;
            }
            return new Bounds(obj.position, Vector3.one * 0.1f);
        }
    }
}
