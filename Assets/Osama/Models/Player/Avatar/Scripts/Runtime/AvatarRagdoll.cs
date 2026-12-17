using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace AIInstructor
{
    /// <summary>
    /// Physics ragdoll built automatically from the Humanoid bones (no manual setup).
    /// Fall() switches the body to physics with an optional push; GetUp() blends smoothly
    /// from the lying pose back to animation (using GetUpBack / GetUpFront clips if the
    /// Animator has them, otherwise a procedural recovery blend).
    /// </summary>
    [DefaultExecutionOrder(150)]
    [DisallowMultipleComponent]
    public class AvatarRagdoll : MonoBehaviour
    {
        public enum RagdollState { Animated, Ragdoll, GettingUp }

        public Animator animator;
        public Transform root;
        public AvatarLocomotion locomotion;
        public AvatarProceduralRig rig;
        public AvatarBlink blink;

        [Header("Build")]
        [Tooltip("Build colliders/joints at start. Off = build lazily on the first fall (cheaper while walking).")]
        public bool buildOnAwake = false;
        public float totalMass = 75f;
        [Tooltip("Keep ragdoll colliders active while animated (lets hands/objects hit the body). Costs a little.")]
        public bool collidersWhileAnimated = false;

        [Header("Get up")]
        public string getUpFromBackState = "GetUpBack";
        public string getUpFromFrontState = "GetUpFront";
        public string locomotionState = "Locomotion";
        public float clipBlendTime = 0.45f;
        public float proceduralBlendTime = 1.2f;
        public bool autoGetUp = false;
        public float autoGetUpDelay = 2.0f;
        public LayerMask groundMask = ~0;
        [Tooltip("Hips speed (m/s) under which the body counts as at rest.")]
        public float settleSpeed = 0.08f;

        public RagdollState State { get; private set; } = RagdollState.Animated;
        public bool IsDown => State != RagdollState.Animated;
        public bool IsSettled { get; private set; }

        public event Action OnFell, OnSettled, OnGotUp;

        class Part { public Transform t; public Rigidbody rb; public Collider col; }
        readonly List<Part> parts = new List<Part>();
        Rigidbody hipsRb, chestRb;
        Transform hips, headT;
        Transform[] bones;
        Quaternion[] snap;
        Vector3 snapHipsPos, hipsFwdLocal;
        Quaternion snapHipsRot;
        bool built, blending;
        float blendT, blendDur, settleTimer, downTimer;
        Vector3 lastRootPos, rootVel, lastHipsPos;
        readonly CharacterFrame frame = new CharacterFrame();
        Collider[] rootColliders;
        SkinnedMeshRenderer[] renderers;
        bool[] offscreenFlags;

        void Awake()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>();
            if (root == null) root = transform;
            if (locomotion == null) locomotion = GetComponentInChildren<AvatarLocomotion>();
            if (rig == null) rig = GetComponentInChildren<AvatarProceduralRig>();
            if (blink == null) blink = GetComponentInChildren<AvatarBlink>();
            lastRootPos = root.position;
            if (buildOnAwake) Build();
        }

        // ------------------------------------------------------------------ build
        public void Build()
        {
            if (built || animator == null || !animator.isHuman) return;
            frame.Calibrate(root, animator);
            Vector3 F = frame.Forward(root), R = frame.Right(root), U = Vector3.up;
            Transform B(HumanBodyBones b) => animator.GetBoneTransform(b);

            hips = B(HumanBodyBones.Hips);
            headT = B(HumanBodyBones.Head);
            Transform chest = B(HumanBodyBones.Chest);
            if (chest == null) chest = B(HumanBodyBones.Spine);
            Transform neck = B(HumanBodyBones.Neck);
            if (neck == null) neck = headT;
            if (hips == null || chest == null || headT == null) { Debug.LogWarning("[AvatarRagdoll] Missing core bones.", this); return; }
            hipsFwdLocal = Quaternion.Inverse(hips.rotation) * F;

            // pelvis
            Transform lu = B(HumanBodyBones.LeftUpperLeg), ru = B(HumanBodyBones.RightUpperLeg);
            hipsRb = AddBody(hips, 0.15f);
            float hipW = Vector3.Distance(lu.position, ru.position);
            AddCapsule(hips, (lu.position + ru.position) * 0.5f + U * 0.05f, ru.position - lu.position, hipW + 0.20f, 0.11f);

            // chest (covers spine to neck)
            chestRb = AddBody(chest, 0.25f);
            float chestH = Vector3.Distance(chest.position, neck.position) + 0.06f;
            AddBox(chest, (chest.position + neck.position) * 0.5f, new Vector3(0.34f, chestH, 0.22f), R, U, F);
            AddJoint(chest, hipsRb, R, F, -20f, 20f, 10f);

            // head
            var headRb = AddBody(headT, 0.08f);
            var sph = headT.gameObject.AddComponent<SphereCollider>();
            sph.center = headT.InverseTransformPoint(headT.position + U * 0.08f);
            sph.radius = 0.11f / Scale(headT);
            Register(headT, headRb, sph);
            AddJoint(headT, chestRb, R, F, -40f, 25f, 25f);

            // arms
            for (int s = 0; s < 2; s++)
            {
                bool left = s == 0;
                Transform ua = B(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
                Transform la = B(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
                Transform hd = B(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
                if (ua == null || la == null || hd == null) continue;
                var uaRb = AddBody(ua, 0.03f);
                AddCapsuleBetween(ua, la.position, 0.05f);
                AddJoint(ua, chestRb, left ? U : -U, F, -70f, 10f, 50f);
                var laRb = AddBody(la, 0.025f);
                Vector3 handEnd = hd.position + (hd.position - la.position).normalized * 0.10f;
                AddCapsuleBetween(la, handEnd, 0.04f);
                AddJoint(la, uaRb, left ? F : -F, U, -90f, 0f, 0f);
            }

            // legs
            for (int s = 0; s < 2; s++)
            {
                bool left = s == 0;
                Transform ul = B(left ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg);
                Transform ll = B(left ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg);
                Transform ft = B(left ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot);
                if (ul == null || ll == null || ft == null) continue;
                var ulRb = AddBody(ul, 0.12f);
                AddCapsuleBetween(ul, ll.position, 0.08f);
                AddJoint(ul, hipsRb, R, F, -20f, 70f, 30f);
                var llRb = AddBody(ll, 0.05f);
                AddCapsuleBetween(ll, ft.position, 0.055f);
                AddJoint(ll, ulRb, R, F, -80f, 0f, 0f);
                var ftRb = AddBody(ft, 0.02f);
                AddBox(ft, ft.position + F * 0.05f - U * 0.045f, new Vector3(0.10f, 0.08f, 0.26f), R, U, F);
                AddJoint(ft, llRb, R, F, -25f, 25f, 10f);
            }

            // no self collisions between ragdoll parts
            for (int i = 0; i < parts.Count; i++)
                for (int j = i + 1; j < parts.Count; j++)
                    if (parts[i].col && parts[j].col) Physics.IgnoreCollision(parts[i].col, parts[j].col, true);

            bones = hips.GetComponentsInChildren<Transform>();
            snap = new Quaternion[bones.Length];
            rootColliders = root.GetComponents<Collider>();
            renderers = root.GetComponentsInChildren<SkinnedMeshRenderer>();
            offscreenFlags = new bool[renderers.Length];
            SetPhysical(false);
            built = true;
        }

        static float Scale(Transform t) => Mathf.Max(1e-4f, Mathf.Abs(t.lossyScale.x));

        Rigidbody AddBody(Transform t, float massFraction)
        {
            if (!t.TryGetComponent(out Rigidbody rb)) rb = t.gameObject.AddComponent<Rigidbody>();
            rb.mass = totalMass * massFraction;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            rb.solverIterations = 12;
            rb.isKinematic = true;
            parts.Add(new Part { t = t, rb = rb });
            return rb;
        }

        void Register(Transform t, Rigidbody rb, Collider c)
        {
            foreach (var p in parts) if (p.t == t) { p.col = c; return; }
            parts.Add(new Part { t = t, rb = rb, col = c });
        }

        void AddCapsuleBetween(Transform t, Vector3 worldEnd, float radius)
        {
            Vector3 localEnd = t.InverseTransformPoint(worldEnd);
            var c = t.gameObject.AddComponent<CapsuleCollider>();
            c.direction = MajorAxis(localEnd);
            c.center = localEnd * 0.5f;
            c.radius = radius / Scale(t);
            c.height = localEnd.magnitude + c.radius;
            Register(t, t.GetComponent<Rigidbody>(), c);
        }

        void AddCapsule(Transform t, Vector3 worldCenter, Vector3 worldAxis, float length, float radius)
        {
            var c = t.gameObject.AddComponent<CapsuleCollider>();
            c.direction = MajorAxis(t.InverseTransformDirection(worldAxis));
            c.center = t.InverseTransformPoint(worldCenter);
            c.radius = radius / Scale(t);
            c.height = length / Scale(t);
            Register(t, t.GetComponent<Rigidbody>(), c);
        }

        void AddBox(Transform t, Vector3 worldCenter, Vector3 sizeRUF, Vector3 R, Vector3 U, Vector3 F)
        {
            var c = t.gameObject.AddComponent<BoxCollider>();
            c.center = t.InverseTransformPoint(worldCenter);
            Vector3 size = Vector3.zero;
            for (int i = 0; i < 3; i++)
            {
                Vector3 ax = t.TransformDirection(i == 0 ? Vector3.right : i == 1 ? Vector3.up : Vector3.forward).normalized;
                size[i] = Mathf.Abs(Vector3.Dot(ax, R)) * sizeRUF.x + Mathf.Abs(Vector3.Dot(ax, U)) * sizeRUF.y + Mathf.Abs(Vector3.Dot(ax, F)) * sizeRUF.z;
            }
            c.size = size / Scale(t);
            Register(t, t.GetComponent<Rigidbody>(), c);
        }

        static int MajorAxis(Vector3 v)
        {
            v = new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
            return v.x >= v.y && v.x >= v.z ? 0 : (v.y >= v.z ? 1 : 2);
        }

        void AddJoint(Transform t, Rigidbody parent, Vector3 twistAxisW, Vector3 swingAxisW, float low, float high, float swing)
        {
            var j = t.gameObject.AddComponent<CharacterJoint>();
            j.connectedBody = parent;
            j.axis = t.InverseTransformDirection(twistAxisW).normalized;
            j.swingAxis = t.InverseTransformDirection(swingAxisW).normalized;
            j.enableProjection = true;
            var l = j.lowTwistLimit; l.limit = low; j.lowTwistLimit = l;
            var h = j.highTwistLimit; h.limit = high; j.highTwistLimit = h;
            var s1 = j.swing1Limit; s1.limit = swing; j.swing1Limit = s1;
            var s2 = j.swing2Limit; s2.limit = swing * 0.5f; j.swing2Limit = s2;
        }

        void SetPhysical(bool on)
        {
            foreach (var p in parts)
            {
                if (p.rb) p.rb.isKinematic = !on;
                if (p.col) p.col.enabled = on || collidersWhileAnimated;
            }
        }

        // ------------------------------------------------------------------ fall
        /// <summary>Collapse into a ragdoll. impulse in N·s (e.g. direction * 150..400). point = where the hit lands.</summary>
        public void Fall(Vector3 impulse, Vector3? point = null)
        {
            if (State != RagdollState.Animated) return;
            Build();
            if (!built) return;
            if (locomotion) locomotion.SetSuspended(true);
            if (rig) rig.Paused = true;
            animator.enabled = false;
            if (rootColliders != null) foreach (var c in rootColliders) if (c) c.enabled = false;
            for (int i = 0; i < renderers.Length; i++) { offscreenFlags[i] = renderers[i].updateWhenOffscreen; renderers[i].updateWhenOffscreen = true; }

            SetPhysical(true);
            foreach (var p in parts) if (p.rb) p.rb.AddForce(rootVel, ForceMode.VelocityChange);
            if (point.HasValue) chestRb.AddForceAtPosition(impulse, point.Value, ForceMode.Impulse);
            else { chestRb.AddForce(impulse * 0.7f, ForceMode.Impulse); hipsRb.AddForce(impulse * 0.3f, ForceMode.Impulse); }

            State = RagdollState.Ragdoll;
            IsSettled = false;
            settleTimer = 0f;
            downTimer = 0f;
            lastHipsPos = hips.position;
            OnFell?.Invoke();
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt > 0f && State == RagdollState.Animated)
            {
                rootVel = (root.position - lastRootPos) / dt;
                lastRootPos = root.position;
            }
        }

        void FixedUpdate()
        {
            if (State != RagdollState.Ragdoll) return;
            float sp = (hips.position - lastHipsPos).magnitude / Time.fixedDeltaTime;
            lastHipsPos = hips.position;
            settleTimer = sp < settleSpeed ? settleTimer + Time.fixedDeltaTime : 0f;
            if (!IsSettled && settleTimer > 0.6f)
            {
                IsSettled = true;
                if (blink) blink.SetEyesClosed(0.6f);
                OnSettled?.Invoke();
            }
            if (IsSettled && autoGetUp)
            {
                downTimer += Time.fixedDeltaTime;
                if (downTimer > autoGetUpDelay) GetUp();
            }
        }

        // ------------------------------------------------------------------ get up
        public void GetUp(Action<ActionResult> onDone = null)
        {
            if (State != RagdollState.Ragdoll) { onDone?.Invoke(ActionResult.Failed); return; }
            StartCoroutine(GetUpRoutine(onDone));
        }

        IEnumerator GetUpRoutine(Action<ActionResult> onDone)
        {
            State = RagdollState.GettingUp;
            if (blink) blink.SetEyesClosed(0f);

            bool onBack = (hips.rotation * hipsFwdLocal).y > 0f;
            Vector3 along = headT.position - hips.position;
            along.y = 0f;
            if (along.sqrMagnitude < 1e-4f) along = frame.Forward(root);
            Vector3 newFwd = (onBack ? -along : along).normalized;

            for (int i = 0; i < bones.Length; i++) snap[i] = bones[i].localRotation;
            snapHipsPos = hips.position;
            snapHipsRot = hips.rotation;
            SetPhysical(false);

            // move the character root under the body and face the get-up direction
            Vector3 p = hips.position;
            if (Physics.Raycast(p + Vector3.up * 0.5f, Vector3.down, out RaycastHit hit, 3f, groundMask, QueryTriggerInteraction.Ignore))
                p = hit.point;
            else p.y = root.position.y;
            if (NavMesh.SamplePosition(p, out NavMeshHit nh, 1.0f, NavMesh.AllAreas)) p = nh.position;
            root.position = p;
            frame.SetYaw(root, Mathf.Atan2(newFwd.x, newFwd.z) * Mathf.Rad2Deg);
            hips.position = snapHipsPos;
            hips.rotation = snapHipsRot;

            animator.enabled = true;
            string st = onBack ? getUpFromBackState : getUpFromFrontState;
            int hash = Animator.StringToHash(st);
            bool hasClip = !string.IsNullOrEmpty(st) && animator.HasState(0, hash);
            if (hasClip) animator.Play(hash, 0, 0f);
            else
            {
                int loco = Animator.StringToHash(locomotionState);
                if (animator.HasState(0, loco)) animator.Play(loco, 0, 0f);
            }
            animator.Update(0f);

            blendT = 0f;
            blendDur = hasClip ? clipBlendTime : proceduralBlendTime;
            blending = true;
            while (blending) yield return null;

            if (hasClip)
            {
                float timeout = 8f;
                while (timeout > 0f)
                {
                    var info = animator.GetCurrentAnimatorStateInfo(0);
                    if (!info.IsName(st) || info.normalizedTime >= 0.98f) break;
                    timeout -= Time.deltaTime;
                    yield return null;
                }
            }

            for (int i = 0; i < renderers.Length; i++) renderers[i].updateWhenOffscreen = offscreenFlags[i];
            if (rootColliders != null) foreach (var c in rootColliders) if (c) c.enabled = true;
            if (locomotion) locomotion.SetSuspended(false);
            if (rig) rig.Paused = false;
            State = RagdollState.Animated;
            lastRootPos = root.position;
            rootVel = Vector3.zero;
            OnGotUp?.Invoke();
            onDone?.Invoke(ActionResult.Completed);
        }

        void LateUpdate()
        {
            if (!blending) return;
            blendT += Time.deltaTime / Mathf.Max(0.01f, blendDur);
            float w = AvatarMath.SmoothStep01(blendT);
            for (int i = 0; i < bones.Length; i++)
            {
                if (bones[i] == hips) continue;
                bones[i].localRotation = Quaternion.Slerp(snap[i], bones[i].localRotation, w);
            }
            hips.position = Vector3.Lerp(snapHipsPos, hips.position, w);
            hips.rotation = Quaternion.Slerp(snapHipsRot, hips.rotation, w);
            if (blendT >= 1f) blending = false;
        }
    }
}
