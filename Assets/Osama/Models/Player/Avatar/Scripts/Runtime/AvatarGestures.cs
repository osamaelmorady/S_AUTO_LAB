using System;
using System.Collections;
using UnityEngine;

namespace AIInstructor
{
    /// <summary>
    /// Library of procedural instructor gestures built on AvatarProceduralRig:
    /// point, present, reach, wave, explain (talk hands), think, shrug, nod, head shake/tilt,
    /// bow, bend and crouch. Three independent channels (arms / head / body): a new gesture
    /// on a channel interrupts the previous one on that channel only.
    /// </summary>
    [DisallowMultipleComponent]
    public class AvatarGestures : MonoBehaviour
    {
        public AvatarProceduralRig rig;
        public AvatarLipSync lipSync;

        [Header("Talking body language")]
        [Tooltip("Small head motion driven by speech loudness.")]
        public bool autoTalkHead = true;
        public float talkHeadAmount = 3.5f;
        [Tooltip("Gentle explaining hand motion while speaking (when no other arm gesture runs).")]
        public bool autoTalkHands = false;

        Coroutine armsCo, headCo, bodyCo;
        Action<ActionResult> armsCb, headCb, bodyCb;
        bool talkHandsRunning;
        Vector3 headBase;               // persistent head pose set by HeadPose(duration < 0)

        void SetHead(float yaw, float pitch, float roll) => rig.SetHeadOffset(headBase.x + yaw, headBase.y + pitch, headBase.z + roll);

        Transform Root => rig.root;
        CharacterFrame Frame => rig.frame;

        void Awake()
        {
            if (rig == null) rig = GetComponentInChildren<AvatarProceduralRig>();
            if (lipSync == null) lipSync = GetComponentInChildren<AvatarLipSync>();
        }

        /// <summary>Scale so gesture heights fit avatars of different size (authored for a 1.82 m character).</summary>
        float H
        {
            get
            {
                Transform h = rig != null ? rig.HeadBone : null;
                if (h == null) return 1f;
                return Mathf.Max(0.3f, (h.position.y - Root.position.y) / 1.62f);
            }
        }

        Vector3 L2W(Vector3 local) => Frame.LocalToWorld(Root, new Vector3(local.x * H, local.y * H, local.z * H));
        Vector3 D2W(Vector3 localDir) => Frame.DirToWorld(Root, localDir);

        // ------------------------------------------------------------------ channels
        public bool ArmsBusy => armsCo != null;
        public bool HeadBusy => headCo != null;
        public bool BodyBusy => bodyCo != null;

        void Run(ref Coroutine co, ref Action<ActionResult> cb, IEnumerator body, Action<ActionResult> onDone, int channel)
        {
            if (co != null) { StopCoroutine(co); var old = cb; cb = null; co = null; old?.Invoke(ActionResult.Interrupted); }
            cb = onDone;
            co = StartCoroutine(Wrap(body, channel));
        }

        IEnumerator Wrap(IEnumerator body, int channel)
        {
            yield return null;          // never finish inside StartCoroutine (keeps channel handles valid)
            yield return body;
            Action<ActionResult> cb;
            if (channel == 0) { cb = armsCb; armsCb = null; armsCo = null; }
            else if (channel == 1) { cb = headCb; headCb = null; headCo = null; }
            else { cb = bodyCb; bodyCb = null; bodyCo = null; }
            cb?.Invoke(ActionResult.Completed);
        }

        void RunArms(IEnumerator e, Action<ActionResult> cb) { talkHandsRunning = false; Run(ref armsCo, ref armsCb, e, cb, 0); }
        void RunHead(IEnumerator e, Action<ActionResult> cb) => Run(ref headCo, ref headCb, e, cb, 1);
        void RunBody(IEnumerator e, Action<ActionResult> cb) => Run(ref bodyCo, ref bodyCb, e, cb, 2);

        public void StopArms()
        {
            if (armsCo != null) { StopCoroutine(armsCo); armsCo = null; var c = armsCb; armsCb = null; c?.Invoke(ActionResult.Interrupted); }
            talkHandsRunning = false;
            rig.ReleaseHand(HandSide.Both);
        }

        public void StopHead()
        {
            if (headCo != null) { StopCoroutine(headCo); headCo = null; var c = headCb; headCb = null; c?.Invoke(ActionResult.Interrupted); }
            SetHead(0f, 0f, 0f);
        }

        public void StopBody()
        {
            if (bodyCo != null) { StopCoroutine(bodyCo); bodyCo = null; var c = bodyCb; bodyCb = null; c?.Invoke(ActionResult.Interrupted); }
        }

        public void StopAll() { StopArms(); StopHead(); StopBody(); headBase = Vector3.zero; rig.ResetBody(); }

        // ------------------------------------------------------------------ helpers
        HandSide Resolve(HandSide side, Vector3 worldTarget)
        {
            if (side == HandSide.Left || side == HandSide.Right) return side;
            return Frame.WorldToLocal(Root, worldTarget).x >= 0f ? HandSide.Right : HandSide.Left;
        }

        static float Sgn(HandSide s) => s == HandSide.Left ? -1f : 1f;

        IEnumerator Hold(float duration)
        {
            if (duration < 0f) { while (true) yield return null; }
            float t = 0f;
            while (t < duration) { t += Time.deltaTime; yield return null; }
        }

        // ------------------------------------------------------------------ ARM GESTURES
        /// <summary>Point at a world position (or a moving Transform). duration &lt; 0 = hold until released.</summary>
        public void PointAt(Vector3 point, HandSide side = HandSide.Auto, float duration = 2.5f, Transform follow = null, Action<ActionResult> onDone = null)
            => RunArms(PointRoutine(point, follow, side, duration, false), onDone);

        /// <summary>Open-palm "presenting" gesture toward a target (e.g. a machine part being explained).</summary>
        public void Present(Vector3 point, HandSide side = HandSide.Auto, float duration = 2.5f, Transform follow = null, Action<ActionResult> onDone = null)
            => RunArms(PointRoutine(point, follow, side, duration, true), onDone);

        IEnumerator PointRoutine(Vector3 point, Transform follow, HandSide side, float duration, bool present)
        {
            side = Resolve(side, follow ? follow.position : point);
            float t = 0f;
            while (duration < 0f || t < duration)
            {
                Vector3 target = follow ? follow.position : point;
                Transform sh = rig.Shoulder(side);
                Vector3 dir = (target - sh.position).normalized;
                Vector3 local = Frame.WorldToLocal(Root, sh.position + dir) - Frame.WorldToLocal(Root, sh.position);
                if (local.z < 0.15f) local.z = 0.15f;                       // keep it in front of the body
                if (present) local.y = Mathf.Min(local.y, -0.25f);           // presenting is lower, palm up
                dir = D2W(local.normalized);
                float reach = rig.ArmReach(side) * (present ? 0.78f : 0.93f);
                Vector3 pos = sh.position + dir * reach;
                Vector3 palm = present ? Vector3.up : Vector3.ProjectOnPlane(Vector3.down, dir);
                if (palm.sqrMagnitude < 1e-4f) palm = Frame.Forward(Root);
                Vector3 hint = sh.position + Vector3.down * 0.35f + Frame.Right(Root) * Sgn(side) * 0.3f - Frame.Forward(Root) * 0.1f;
                rig.SetHandGoal(side, pos, rig.HandRotation(side, dir, palm.normalized), hint);
                t += Time.deltaTime;
                yield return null;
            }
            rig.ReleaseHand(side);
        }

        /// <summary>Reach a hand to a world point (clamped to arm length), palm toward it.</summary>
        public void ReachTo(Vector3 point, HandSide side = HandSide.Auto, float duration = -1f, Action<ActionResult> onDone = null)
            => RunArms(ReachRoutine(point, side, duration), onDone);

        IEnumerator ReachRoutine(Vector3 point, HandSide side, float duration)
        {
            side = Resolve(side, point);
            float t = 0f;
            while (duration < 0f || t < duration)
            {
                Transform sh = rig.Shoulder(side);
                Vector3 d = point - sh.position;
                float reach = rig.ArmReach(side) * 0.98f;
                Vector3 pos = d.magnitude > reach ? sh.position + d.normalized * reach : point;
                Vector3 fingers = Vector3.Slerp(d.normalized, Vector3.down, 0.25f);
                Vector3 hint = sh.position + Vector3.down * 0.35f + Frame.Right(Root) * Sgn(side) * 0.3f;
                rig.SetHandGoal(side, pos, rig.HandRotation(side, fingers, Vector3.ProjectOnPlane(d.normalized, fingers).normalized + Vector3.down * 0.3f), hint);
                t += Time.deltaTime;
                yield return null;
            }
            rig.ReleaseHand(side);
        }

        /// <summary>Friendly wave.</summary>
        public void Wave(HandSide side = HandSide.Right, float duration = 2f, Action<ActionResult> onDone = null)
            => RunArms(WaveRoutine(side == HandSide.Auto || side == HandSide.Both ? HandSide.Right : side, duration), onDone);

        IEnumerator WaveRoutine(HandSide side, float duration)
        {
            float s = Sgn(side), t = 0f;
            while (t < duration)
            {
                float osc = Mathf.Sin(t * Mathf.PI * 2f * 2.1f);
                Vector3 pos = L2W(new Vector3(0.30f * s + 0.06f * osc, 1.62f, 0.10f));
                Vector3 fingers = D2W(new Vector3(0.25f * osc * s * 0.5f, 1f, 0.05f));
                Vector3 hint = L2W(new Vector3(0.48f * s, 1.25f, -0.02f));
                rig.SetHandGoal(side, pos, rig.HandRotation(side, fingers, Frame.Forward(Root)), hint);
                t += Time.deltaTime;
                yield return null;
            }
            rig.ReleaseHand(side);
        }

        /// <summary>Explaining / talking hands. duration &lt; 0 = until stopped.</summary>
        public void Explain(float duration = 4f, float energy = 1f, Action<ActionResult> onDone = null)
            => RunArms(ExplainRoutine(duration, energy), onDone);

        IEnumerator ExplainRoutine(float duration, float energy)
        {
            float t = 0f;
            float seed = UnityEngine.Random.value * 10f;
            while (duration < 0f || t < duration)
            {
                float vol = lipSync != null ? lipSync.Volume : 0.5f;
                float a = (0.35f + 0.65f * vol) * energy;
                for (int i = 0; i < 2; i++)
                {
                    HandSide side = i == 0 ? HandSide.Left : HandSide.Right;
                    float s = Sgn(side);
                    float nx = Mathf.PerlinNoise(seed + i * 3.1f, t * 0.9f) - 0.5f;
                    float ny = Mathf.PerlinNoise(seed + i * 7.7f, t * 1.3f) - 0.5f;
                    Vector3 local = new Vector3(0.19f * s + nx * 0.10f * a, 1.10f + ny * 0.12f * a, 0.30f + nx * 0.05f * a);
                    Vector3 fingers = D2W(new Vector3(0.35f * s, 0.15f, 1f));
                    Vector3 palm = D2W(new Vector3(-0.45f * s, 0.85f, 0f));
                    rig.SetHandGoal(side, L2W(local), rig.HandRotation(side, fingers, palm), L2W(new Vector3(0.36f * s, 0.95f, -0.05f)), 0.95f);
                }
                t += Time.deltaTime;
                yield return null;
            }
            rig.ReleaseHand(HandSide.Both);
        }

        /// <summary>Thinking pose: hand to chin, other arm across the waist.</summary>
        public void Think(float duration = 2.5f, Action<ActionResult> onDone = null)
            => RunArms(ThinkRoutine(duration), onDone);

        IEnumerator ThinkRoutine(float duration)
        {
            float t = 0f;
            while (duration < 0f || t < duration)
            {
                Transform head = rig.HeadBone;
                Vector3 chin = head.position + Frame.Forward(Root) * 0.09f * H - Vector3.up * 0.10f * H + Frame.Right(Root) * 0.01f;
                rig.SetHandGoal(HandSide.Right, chin, rig.HandRotation(HandSide.Right, Vector3.up, -Frame.Forward(Root)),
                                L2W(new Vector3(0.22f, 1.15f, 0.05f)));
                rig.SetHandGoal(HandSide.Left, L2W(new Vector3(0.10f, 1.05f, 0.17f)),
                                rig.HandRotation(HandSide.Left, Frame.Right(Root), Vector3.up), L2W(new Vector3(-0.28f, 1.05f, 0.0f)));
                t += Time.deltaTime;
                yield return null;
            }
            rig.ReleaseHand(HandSide.Both);
        }

        /// <summary>Shrug: shoulders up, palms up, slight head tilt.</summary>
        public void Shrug(Action<ActionResult> onDone = null) => RunArms(ShrugRoutine(), onDone);

        IEnumerator ShrugRoutine()
        {
            float t = 0f, d = 1.4f;
            while (t < d)
            {
                float k = Mathf.Sin(Mathf.Clamp01(t / d) * Mathf.PI);
                rig.SetShrug(12f * k, 12f * k);
                if (headCo == null) SetHead(0f, -2f * k, 7f * k);
                for (int i = 0; i < 2; i++)
                {
                    HandSide side = i == 0 ? HandSide.Left : HandSide.Right;
                    float s = Sgn(side);
                    rig.SetHandGoal(side, L2W(new Vector3(0.30f * s, 1.02f, 0.22f)),
                        rig.HandRotation(side, D2W(new Vector3(0.5f * s, 0f, 1f)), Vector3.up), L2W(new Vector3(0.32f * s, 1.05f, -0.15f)), k);
                }
                t += Time.deltaTime;
                yield return null;
            }
            rig.SetShrug(0f, 0f);
            if (headCo == null) SetHead(0f, 0f, 0f);
            rig.ReleaseHand(HandSide.Both);
        }

        // ------------------------------------------------------------------ HEAD GESTURES
        public void Nod(int count = 2, float amount = 12f, Action<ActionResult> onDone = null) => RunHead(NodRoutine(count, amount), onDone);

        IEnumerator NodRoutine(int count, float amount)
        {
            for (int i = 0; i < Mathf.Max(1, count); i++)
            {
                SetHead(0f, amount, 0f); yield return Hold(0.2f);
                SetHead(0f, -amount * 0.25f, 0f); yield return Hold(0.2f);
            }
            SetHead(0f, 0f, 0f);
            yield return Hold(0.15f);
        }

        public void ShakeHead(int count = 2, float amount = 14f, Action<ActionResult> onDone = null) => RunHead(ShakeRoutine(count, amount), onDone);

        IEnumerator ShakeRoutine(int count, float amount)
        {
            for (int i = 0; i < Mathf.Max(1, count); i++)
            {
                SetHead(-amount, 0f, 0f); yield return Hold(0.22f);
                SetHead(amount, 0f, 0f); yield return Hold(0.22f);
            }
            SetHead(0f, 0f, 0f);
            yield return Hold(0.15f);
        }

        /// <summary>Hold an additive head rotation (yaw, pitch +down, roll +right) for duration seconds (&lt;0 = until changed).</summary>
        public void HeadPose(float yaw, float pitch, float roll, float duration = -1f, Action<ActionResult> onDone = null)
            => RunHead(HeadPoseRoutine(yaw, pitch, roll, duration), onDone);

        IEnumerator HeadPoseRoutine(float yaw, float pitch, float roll, float duration)
        {
            if (duration < 0f)
            {
                headBase = new Vector3(yaw, pitch, roll);                    // persistent until ResetHead / another HeadPose
                SetHead(0f, 0f, 0f);
                yield return Hold(0.3f);
                yield break;
            }
            SetHead(yaw, pitch, roll);
            yield return Hold(duration);
            SetHead(0f, 0f, 0f);
        }

        /// <summary>Clear any persistent head pose.</summary>
        public void ResetHead() { StopHead(); headBase = Vector3.zero; rig.SetHeadOffset(0f, 0f, 0f); }

        // ------------------------------------------------------------------ BODY GESTURES
        /// <summary>Bend the waist (degrees). hold &lt; 0 keeps the pose until ResetBody / another body command.</summary>
        public void Bend(float forward, float side = 0f, float twist = 0f, float hold = -1f, Action<ActionResult> onDone = null)
            => RunBody(BendRoutine(forward, side, twist, hold), onDone);

        IEnumerator BendRoutine(float forward, float side, float twist, float hold)
        {
            rig.SetBend(forward, side, twist);
            yield return Hold(0.5f);
            if (hold >= 0f)
            {
                yield return Hold(hold);
                rig.SetBend(0f, 0f, 0f);
                yield return Hold(0.45f);
            }
        }

        public void Crouch(float amount, float hold = -1f, Action<ActionResult> onDone = null)
            => RunBody(CrouchRoutine(amount, hold), onDone);

        IEnumerator CrouchRoutine(float amount, float hold)
        {
            rig.SetCrouch(amount);
            yield return Hold(0.6f);
            if (hold >= 0f) { yield return Hold(hold); rig.SetCrouch(0f); yield return Hold(0.6f); }
        }

        public void Bow(float angle = 30f, Action<ActionResult> onDone = null) => RunBody(BendRoutine(angle, 0f, 0f, 0.7f), onDone);

        public void ResetBody(Action<ActionResult> onDone = null)
        {
            StopBody();
            rig.SetBend(0f, 0f, 0f);
            rig.SetCrouch(0f);
            onDone?.Invoke(ActionResult.Completed);
        }

        // ------------------------------------------------------------------ talking layer
        void Update()
        {
            if (rig == null || lipSync == null) return;
            bool speaking = lipSync.IsSpeaking;

            if (autoTalkHead && headCo == null)
            {
                if (speaking)
                {
                    float v = lipSync.Volume, t = Time.time;
                    SetHead((Mathf.PerlinNoise(t * 0.7f, 1.3f) - 0.5f) * 2f * talkHeadAmount,
                            (Mathf.PerlinNoise(t * 2.3f, 4.1f) - 0.5f) * 2f * talkHeadAmount * (0.4f + v),
                            (Mathf.PerlinNoise(t * 0.5f, 7.9f) - 0.5f) * talkHeadAmount);
                }
                else SetHead(0f, 0f, 0f);
            }

            if (autoTalkHands)
            {
                if (speaking && armsCo == null && !talkHandsRunning)
                {
                    talkHandsRunning = true;
                    Run(ref armsCo, ref armsCb, ExplainRoutine(-1f, 0.8f), null, 0);
                    talkHandsRunning = true;
                }
                else if (!speaking && talkHandsRunning) StopArms();
            }
        }
    }
}
