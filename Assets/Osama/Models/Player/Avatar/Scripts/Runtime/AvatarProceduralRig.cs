using UnityEngine;

namespace AIInstructor
{
    /// <summary>
    /// Procedural layer applied on top of the Animator every frame (LateUpdate):
    ///  - waist / spine bend, side-bend, twist and crouch (feet stay planted with leg IK)
    ///  - shoulder raise (shrug)
    ///  - head + neck + eyes look-at with natural limits, plus additive head offsets (nod/shake/tilt)
    ///  - two-bone arm IK with smooth weights for pointing, reaching and gestures
    /// All targets are smoothed, so callers can set values abruptly.
    /// </summary>
    [DefaultExecutionOrder(200)]
    [DisallowMultipleComponent]
    public class AvatarProceduralRig : MonoBehaviour
    {
        public Animator animator;
        [Tooltip("Character root (the object that moves on the floor). Defaults to this transform.")]
        public Transform root;

        [Header("Look-at")]
        public float lookSpeed = 7f;
        public float lookWeightSpeed = 4f;
        public float maxYaw = 75f;
        public float maxPitchUp = 35f;
        public float maxPitchDown = 45f;
        [Range(0f, 1f)] public float chestShare = 0.15f;
        [Range(0f, 1f)] public float neckShare = 0.4f;
        public float eyeMaxAngle = 22f;

        [Header("Body")]
        public float bodySpeed = 5f;
        public float crouchDepth = 0.38f;
        public bool keepFeetPlanted = true;
        [Tooltip("How the bend is spread over Spine / Chest / UpperChest.")]
        public Vector3 spineDistribution = new Vector3(0.3f, 0.35f, 0.35f);

        [Header("Head offsets")]
        public float headOffsetSpeed = 10f;

        [Header("Arms")]
        public float armWeightSpeed = 5f;
        public float armFollowSpeed = 12f;

        public CharacterFrame frame = new CharacterFrame();

        /// <summary>When true (ragdoll), the rig does nothing.</summary>
        public bool Paused { get; set; }

        // ------------------------------------------------------------------ state
        Transform hips, spine, chest, upperChest, neck, head, eyeL, eyeR;
        Transform shoulderL, shoulderR;
        readonly Transform[] arm = new Transform[6];   // L upper, L lower, L hand, R upper, R lower, R hand
        readonly Transform[] leg = new Transform[6];   // L upper, L lower, L foot, R upper, R lower, R foot
        Vector3 headFwdLocal, neckFwdLocal, chestFwdLocal, eyeLFwdLocal, eyeRFwdLocal;
        readonly Vector3[] fingerAxisLocal = new Vector3[2];
        readonly Vector3[] palmAxisLocal = new Vector3[2];
        float armLengthL, armLengthR;
        Transform[] spineBones;
        readonly float[] spineW = new float[3];
        bool ready;

        // body (x = forward bend, y = side bend (+right), z = twist (+right), w = crouch 0..1)
        Vector4 body, bodyTarget;
        Vector2 shrug, shrugTarget;              // degrees raise L,R
        Vector3 headOffset, headOffsetTarget;    // yaw, pitch(+down), roll(+right)

        Transform lookTransform;
        Vector3 lookPoint;
        bool lookActive;
        float lookWeight, lookWeightTarget;
        Vector3 lookDirLocal = Vector3.forward;  // smoothed, character space

        class HandGoal
        {
            public float weight, weightTarget, rotWeight, rotWeightTarget;
            public Vector3 target, smooth;
            public Quaternion rot = Quaternion.identity, smoothRot = Quaternion.identity;
            public bool hasHint;
            public Vector3 hint;
            public bool init;
        }
        readonly HandGoal[] hands = { new HandGoal(), new HandGoal() };

        // ------------------------------------------------------------------ setup
        void Awake()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>();
            if (root == null) root = transform;
            Setup();
        }

        void Setup()
        {
            if (animator == null || !animator.isHuman)
            {
                Debug.LogWarning("[AvatarProceduralRig] Needs a Humanoid Animator.", this);
                return;
            }
            frame.Calibrate(root, animator);
            Transform B(HumanBodyBones b) => animator.GetBoneTransform(b);
            hips = B(HumanBodyBones.Hips);
            spine = B(HumanBodyBones.Spine);
            chest = B(HumanBodyBones.Chest);
            upperChest = B(HumanBodyBones.UpperChest);
            neck = B(HumanBodyBones.Neck);
            head = B(HumanBodyBones.Head);
            eyeL = B(HumanBodyBones.LeftEye);
            eyeR = B(HumanBodyBones.RightEye);
            shoulderL = B(HumanBodyBones.LeftShoulder);
            shoulderR = B(HumanBodyBones.RightShoulder);
            arm[0] = B(HumanBodyBones.LeftUpperArm); arm[1] = B(HumanBodyBones.LeftLowerArm); arm[2] = B(HumanBodyBones.LeftHand);
            arm[3] = B(HumanBodyBones.RightUpperArm); arm[4] = B(HumanBodyBones.RightLowerArm); arm[5] = B(HumanBodyBones.RightHand);
            leg[0] = B(HumanBodyBones.LeftUpperLeg); leg[1] = B(HumanBodyBones.LeftLowerLeg); leg[2] = B(HumanBodyBones.LeftFoot);
            leg[3] = B(HumanBodyBones.RightUpperLeg); leg[4] = B(HumanBodyBones.RightLowerLeg); leg[5] = B(HumanBodyBones.RightFoot);

            Vector3 fwd = frame.Forward(root);
            if (head) headFwdLocal = Quaternion.Inverse(head.rotation) * fwd;
            if (neck) neckFwdLocal = Quaternion.Inverse(neck.rotation) * fwd;
            Transform c = TopSpine();
            if (c) chestFwdLocal = Quaternion.Inverse(c.rotation) * fwd;
            if (eyeL) eyeLFwdLocal = Quaternion.Inverse(eyeL.rotation) * fwd;
            if (eyeR) eyeRFwdLocal = Quaternion.Inverse(eyeR.rotation) * fwd;

            CaptureHandAxes(0, HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftThumbProximal);
            CaptureHandAxes(1, HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightThumbProximal);
            spineBones = new[] { spine, chest, upperChest };
            armLengthL = ArmLength(0);
            armLengthR = ArmLength(1);
            ready = hips != null && head != null && arm[2] != null && arm[5] != null;
        }

        Transform TopSpine() => upperChest != null ? upperChest : (chest != null ? chest : spine);

        float ArmLength(int s)
        {
            int o = s * 3;
            if (arm[o] == null) return 0.55f;
            return Vector3.Distance(arm[o].position, arm[o + 1].position) + Vector3.Distance(arm[o + 1].position, arm[o + 2].position);
        }

        void CaptureHandAxes(int s, HumanBodyBones middle, HumanBodyBones thumb)
        {
            Transform hand = arm[s * 3 + 2], lower = arm[s * 3 + 1];
            if (hand == null) return;
            Transform m = animator.GetBoneTransform(middle);
            Transform t = animator.GetBoneTransform(thumb);
            Vector3 fingerW = m != null ? (m.position - hand.position) : (hand.position - lower.position);
            fingerW.Normalize();
            Vector3 palmW;
            if (t != null)
            {
                palmW = Vector3.Cross(fingerW, (t.position - hand.position).normalized).normalized;
                Vector3 toCenter = hips != null ? hips.position - hand.position : -frame.Right(root) * (s == 0 ? -1f : 1f);
                toCenter.y = 0f;
                float d = Vector3.Dot(palmW, toCenter.normalized);
                if (Mathf.Abs(d) < 0.2f) d = Vector3.Dot(palmW, Vector3.down);
                if (d < 0f) palmW = -palmW;
            }
            else palmW = Vector3.down;
            fingerAxisLocal[s] = Quaternion.Inverse(hand.rotation) * fingerW;
            palmAxisLocal[s] = Quaternion.Inverse(hand.rotation) * palmW;
        }

        // ------------------------------------------------------------------ public API
        /// <summary>Bend the waist: forward (+) / back (-), side (+right), twist (+right), degrees.</summary>
        public void SetBend(float forward, float side = 0f, float twist = 0f)
        {
            bodyTarget.x = Mathf.Clamp(forward, -30f, 90f);
            bodyTarget.y = Mathf.Clamp(side, -40f, 40f);
            bodyTarget.z = Mathf.Clamp(twist, -60f, 60f);
        }

        /// <summary>0 = standing, 1 = deep crouch.</summary>
        public void SetCrouch(float amount) => bodyTarget.w = Mathf.Clamp01(amount);
        public void SetShrug(float leftDeg, float rightDeg) => shrugTarget = new Vector2(leftDeg, rightDeg);
        /// <summary>Additive head rotation in degrees (yaw +right, pitch +down, roll +right ear down).</summary>
        public void SetHeadOffset(float yaw, float pitch, float roll) => headOffsetTarget = new Vector3(yaw, pitch, roll);
        public void ResetBody() { bodyTarget = Vector4.zero; shrugTarget = Vector2.zero; headOffsetTarget = Vector3.zero; }
        public Vector4 BodyState => body;

        public void LookAt(Transform t, float weight = 1f) { lookTransform = t; lookActive = t != null; lookWeightTarget = lookActive ? Mathf.Clamp01(weight) : 0f; }
        public void LookAt(Vector3 p, float weight = 1f) { lookTransform = null; lookPoint = p; lookActive = true; lookWeightTarget = Mathf.Clamp01(weight); }
        public void ClearLook() { lookPoint = LookPoint; lookActive = false; lookTransform = null; lookWeightTarget = 0f; }
        public bool IsLooking => lookActive;
        public Vector3 LookPoint => lookTransform != null ? lookTransform.position : lookPoint;

        /// <summary>Set a world-space goal for a hand. rot == null keeps the animated hand orientation.</summary>
        public void SetHandGoal(HandSide side, Vector3 worldPos, Quaternion? rot = null, Vector3? elbowHint = null, float weight = 1f)
        {
            foreach (int s in Sides(side))
            {
                var g = hands[s];
                g.target = worldPos;
                g.weightTarget = Mathf.Clamp01(weight);
                g.hasHint = elbowHint.HasValue;
                if (elbowHint.HasValue) g.hint = elbowHint.Value;
                if (rot.HasValue) { g.rot = rot.Value; g.rotWeightTarget = g.weightTarget; }
                else g.rotWeightTarget = 0f;
            }
        }

        public void ReleaseHand(HandSide side)
        {
            foreach (int s in Sides(side)) { hands[s].weightTarget = 0f; hands[s].rotWeightTarget = 0f; }
        }

        public bool HandActive(HandSide side)
        {
            foreach (int s in Sides(side)) if (hands[s].weightTarget > 0f) return true;
            return false;
        }

        /// <summary>World rotation for a hand whose fingers point along fingerDir and palm faces palmDir.</summary>
        public Quaternion HandRotation(HandSide side, Vector3 fingerDir, Vector3 palmDir)
        {
            int s = side == HandSide.Left ? 0 : 1;
            Quaternion bind = Quaternion.LookRotation(fingerAxisLocal[s], palmAxisLocal[s]);
            return Quaternion.LookRotation(fingerDir, palmDir) * Quaternion.Inverse(bind);
        }

        public Transform Shoulder(HandSide side) => side == HandSide.Left ? arm[0] : arm[3];
        public Transform HandBone(HandSide side) => side == HandSide.Left ? arm[2] : arm[5];
        public Transform HeadBone => head;
        public Transform HipsBone => hips;
        public float ArmReach(HandSide side) => side == HandSide.Left ? armLengthL : armLengthR;

        static int[] Sides(HandSide s)
        {
            switch (s)
            {
                case HandSide.Left: return new[] { 0 };
                case HandSide.Right: return new[] { 1 };
                default: return new[] { 0, 1 };
            }
        }

        // ------------------------------------------------------------------ per frame
        void LateUpdate()
        {
            if (!ready || Paused || animator == null || !animator.isActiveAndEnabled) return;
            float dt = Time.deltaTime;
            body = AvatarMath.Damp(body, bodyTarget, bodySpeed, dt);
            shrug = Vector2.Lerp(shrug, shrugTarget, 1f - Mathf.Exp(-bodySpeed * dt));
            headOffset = AvatarMath.Damp(headOffset, headOffsetTarget, headOffsetSpeed, dt);
            lookWeight = AvatarMath.Damp(lookWeight, lookWeightTarget, lookWeightSpeed, dt);

            Vector3 F = frame.Forward(root), R = frame.Right(root), U = Vector3.up;

            // 1) crouch (store animated feet first so they stay planted)
            Vector3 fl = leg[2] ? leg[2].position : Vector3.zero, fr = leg[5] ? leg[5].position : Vector3.zero;
            Quaternion flr = leg[2] ? leg[2].rotation : Quaternion.identity, frr = leg[5] ? leg[5].rotation : Quaternion.identity;
            float drop = body.w * crouchDepth;
            if (drop > 0.0005f)
            {
                hips.position -= U * drop;
                hips.rotation = Quaternion.AngleAxis(body.w * 18f, R) * hips.rotation;
            }

            // 2) spine bend / side / twist (+ counter the crouch hip tilt)
            float fwdBend = body.x - body.w * 12f;
            if (Mathf.Abs(fwdBend) + Mathf.Abs(body.y) + Mathf.Abs(body.z) > 0.01f)
            {
                Transform[] sp = spineBones;
                float[] w = spineW;
                w[0] = spineDistribution.x; w[1] = spineDistribution.y; w[2] = spineDistribution.z;
                float total = 0f;
                for (int i = 0; i < 3; i++) if (sp[i] != null) total += w[i];
                if (total > 0f)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        if (sp[i] == null) continue;
                        float k = w[i] / total;
                        Quaternion q = Quaternion.AngleAxis(fwdBend * k, R)
                                     * Quaternion.AngleAxis(-body.y * k, F)
                                     * Quaternion.AngleAxis(body.z * k, U);
                        sp[i].rotation = q * sp[i].rotation;
                    }
                }
            }

            // 3) legs keep the feet where the animation put them
            if (keepFeetPlanted && drop > 0.0005f)
            {
                if (leg[2]) { AvatarMath.SolveTwoBone(leg[0], leg[1], leg[2], fl, leg[1].position + F * 0.6f, 1f); leg[2].rotation = flr; }
                if (leg[5]) { AvatarMath.SolveTwoBone(leg[3], leg[4], leg[5], fr, leg[4].position + F * 0.6f, 1f); leg[5].rotation = frr; }
            }

            // 4) shoulders (shrug)
            if (shoulderL && Mathf.Abs(shrug.x) > 0.01f) shoulderL.rotation = Quaternion.AngleAxis(-shrug.x, F) * shoulderL.rotation;
            if (shoulderR && Mathf.Abs(shrug.y) > 0.01f) shoulderR.rotation = Quaternion.AngleAxis(shrug.y, F) * shoulderR.rotation;

            // 5) look-at
            if (lookWeight > 0.001f && (lookActive || lookWeightTarget <= 0f))
            {
                Vector3 target = LookPoint;
                Vector3 dirW = target - head.position;
                if (dirW.sqrMagnitude > 1e-6f)
                {
                    // character space yaw/pitch, relative to the (twisted) torso
                    float yaw = Mathf.Atan2(Vector3.Dot(dirW, R), Vector3.Dot(dirW, F)) * Mathf.Rad2Deg - body.z;
                    float pitch = Mathf.Asin(Mathf.Clamp(dirW.normalized.y, -1f, 1f)) * Mathf.Rad2Deg;
                    float behind = Mathf.InverseLerp(150f, 110f, Mathf.Abs(yaw));     // give up gracefully behind
                    yaw = Mathf.Clamp(yaw, -maxYaw, maxYaw) + body.z;
                    pitch = Mathf.Clamp(pitch, -maxPitchDown, maxPitchUp);
                    Vector3 desiredLocal = Quaternion.Euler(-pitch, yaw, 0f) * Vector3.forward;
                    lookDirLocal = Vector3.Slerp(lookDirLocal, desiredLocal, 1f - Mathf.Exp(-lookSpeed * dt));
                    Vector3 desiredW = (R * lookDirLocal.x + U * lookDirLocal.y + F * lookDirLocal.z).normalized;
                    float w = lookWeight * behind;
                    Transform c = TopSpine();
                    if (c != null && chestShare > 0f)
                    {
                        Vector3 flat = desiredW; flat.y *= 0.3f;
                        AvatarMath.AimBone(c, chestFwdLocal, flat.normalized, chestShare * w);
                    }
                    if (neck != null) AvatarMath.AimBone(neck, neckFwdLocal, desiredW, neckShare * w);
                    AvatarMath.AimBone(head, headFwdLocal, desiredW, w);
                    Vector3 headFwd = head.rotation * headFwdLocal;
                    AimEye(eyeL, eyeLFwdLocal, target, headFwd, w);
                    AimEye(eyeR, eyeRFwdLocal, target, headFwd, w);
                }
            }

            // 6) additive head offsets (nod / shake / tilt)
            if (headOffset.sqrMagnitude > 0.0001f)
            {
                Vector3 hf = (head.rotation * headFwdLocal).normalized;
                Vector3 hr = Vector3.Cross(U, hf).normalized;
                head.rotation = Quaternion.AngleAxis(headOffset.x, U)
                              * Quaternion.AngleAxis(headOffset.y, hr)
                              * Quaternion.AngleAxis(-headOffset.z, hf)
                              * head.rotation;
            }

            // 7) arms
            for (int s = 0; s < 2; s++) SolveArm(s, dt, F, R);
        }

        void AimEye(Transform eye, Vector3 fwdLocal, Vector3 target, Vector3 headFwd, float w)
        {
            if (eye == null) return;
            Vector3 d = (target - eye.position).normalized;
            d = Vector3.RotateTowards(headFwd, d, eyeMaxAngle * Mathf.Deg2Rad, 0f);
            AvatarMath.AimBone(eye, fwdLocal, d, w);
        }

        void SolveArm(int s, float dt, Vector3 F, Vector3 R)
        {
            var g = hands[s];
            g.weight = AvatarMath.Damp(g.weight, g.weightTarget, armWeightSpeed, dt);
            g.rotWeight = AvatarMath.Damp(g.rotWeight, g.rotWeightTarget, armWeightSpeed, dt);
            int o = s * 3;
            if (arm[o] == null) return;
            if (!g.init || g.weight < 0.002f)
            {
                g.smooth = g.weightTarget > 0f ? g.target : arm[o + 2].position;
                g.smoothRot = g.rotWeightTarget > 0f ? g.rot : arm[o + 2].rotation;
                g.init = true;
            }
            g.smooth = AvatarMath.Damp(g.smooth, g.target, armFollowSpeed, dt);
            g.smoothRot = AvatarMath.Damp(g.smoothRot, g.rot, armFollowSpeed, dt);
            if (g.weight < 0.002f) return;
            float side = s == 0 ? -1f : 1f;
            Vector3 hint = g.hasHint ? g.hint
                : arm[o].position + R * side * 0.25f + Vector3.down * 0.35f - F * 0.25f;
            AvatarMath.SolveTwoBone(arm[o], arm[o + 1], arm[o + 2], g.smooth, hint, g.weight);
            if (g.rotWeight > 0.002f)
                arm[o + 2].rotation = Quaternion.Slerp(arm[o + 2].rotation, g.smoothRot, g.rotWeight);
        }
    }
}
