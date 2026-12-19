using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace AIInstructor
{
    /// <summary>One command. Unused fields can be omitted from the JSON.</summary>
    [Serializable]
    public class AvatarCommand
    {
        public string id;
        public string action;
        public string target;              // named target (registry / GameObject name / "user")
        public float[] position;           // [x, y, z] world
        public float[] direction;          // [x, y, z] world (fall)
        public string hand = "auto";       // left | right | both | auto
        public string face;                // walk_to: target to face on arrival
        public string audio;               // speak: clip name
        public float speed = -1f;
        public float stop_distance = -1f;
        public bool run;
        public float yaw = float.NaN;      // turn_to / teleport / head_pose
        public float pitch;
        public float roll;
        public float angle = float.NaN;    // turn_by, bow
        public float forward, side, twist; // bend
        public float amount = 0.5f;        // crouch
        public float duration = float.NaN; // gestures; < 0 = hold
        public float hold = float.NaN;     // bend / crouch hold time; < 0 = keep
        public float weight = 1f;
        public float energy = 1f;
        public float force = 250f;
        public float get_up_after = -1f;
        public int count = 2;
    }

    [Serializable]
    public class AvatarCommandBatch
    {
        public bool sequential = true;
        public AvatarCommand[] commands;
    }

    [Serializable]
    public class AvatarCommandStatus
    {
        public string id;
        public string action;
        public string status;     // started | done | interrupted | failed
        public string message;    // for 'status': the avatar state as JSON
    }

    /// <summary>
    /// JSON front-end for an AI agent / LLM. Feed it a single command, an array, or
    /// {"sequential":true,"commands":[...]}; it reports progress as JSON status messages.
    /// </summary>
    [DisallowMultipleComponent]
    public class AvatarCommandDispatcher : MonoBehaviour
    {
        [Serializable] public class StringEvent : UnityEvent<string> { }

        public AvatarController avatar;
        [Tooltip("Clips that 'speak' commands can reference by name.")]
        public List<AudioClip> audioClips = new List<AudioClip>();
        [Tooltip("Fired with a JSON status message for every started / finished command.")]
        public StringEvent onStatus = new StringEvent();
        public bool logToConsole = true;

        [TextArea(3, 12)]
        public string testJson = "{\"sequential\":true,\"commands\":[" +
                                 "{\"id\":\"1\",\"action\":\"look_at\",\"target\":\"user\"}," +
                                 "{\"id\":\"2\",\"action\":\"wave\",\"hand\":\"right\",\"duration\":2}," +
                                 "{\"id\":\"3\",\"action\":\"nod\",\"count\":2}," +
                                 "{\"id\":\"4\",\"action\":\"bend\",\"forward\":25,\"hold\":1.5}]}";

        public event Action<string> StatusJson;

        void Awake()
        {
            if (avatar == null) avatar = GetComponentInParent<AvatarController>();
            if (avatar == null) avatar = GetComponentInChildren<AvatarController>();
        }

        [ContextMenu("Run Test JSON")]
        public void RunTestJson() => Execute(testJson);

        // ------------------------------------------------------------------ entry points
        /// <summary>Execute a JSON command / array / batch. Returns false if the JSON could not be parsed.</summary>
        public bool Execute(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return false;
            try
            {
                string s = json.Trim();
                if (s.StartsWith("[")) s = "{\"sequential\":true,\"commands\":" + s + "}";
                if (s.Contains("\"commands\""))
                {
                    var batch = JsonUtility.FromJson<AvatarCommandBatch>(s);
                    StartCoroutine(RunBatch(batch));
                }
                else
                {
                    var c = JsonUtility.FromJson<AvatarCommand>(s);
                    StartCoroutine(RunOne(c));
                }
                return true;
            }
            catch (Exception e)
            {
                Report(null, null, "failed", "JSON parse error: " + e.Message);
                return false;
            }
        }

        public void Execute(AvatarCommand command) => StartCoroutine(RunOne(command));

        /// <summary>Run a batch object directly (sequential or parallel).</summary>
        public void ExecuteBatch(AvatarCommandBatch batch) => StartCoroutine(RunBatch(batch));

        IEnumerator RunBatch(AvatarCommandBatch b)
        {
            if (b == null || b.commands == null) yield break;
            if (b.sequential) { foreach (var c in b.commands) yield return RunOne(c); }
            else foreach (var c in b.commands) StartCoroutine(RunOne(c));
        }

        // ------------------------------------------------------------------ execution
        IEnumerator RunOne(AvatarCommand c)
        {
            if (c == null || string.IsNullOrEmpty(c.action)) { Report(c?.id, null, "failed", "missing 'action'"); yield break; }
            if (avatar == null) { Report(c.id, c.action, "failed", "no AvatarController"); yield break; }

            string id = string.IsNullOrEmpty(c.id) ? Guid.NewGuid().ToString("N").Substring(0, 8) : c.id;
            string action = c.action.Trim().ToLowerInvariant();
            bool done = false;
            ActionResult result = ActionResult.Completed;
            string msg = null;
            Action<ActionResult> cb = r => { if (!done) { done = true; result = r; } };
            void Finish(ActionResult r = ActionResult.Completed, string m = null) { if (!done) { done = true; result = r; msg = m; } }

            Report(id, action, "started");
            HandSide hand = ParseHand(c.hand);
            float dur = float.IsNaN(c.duration) ? 2.5f : c.duration;
            bool holdForever = !float.IsNaN(c.duration) && c.duration < 0f;
            bool hasPoint = ResolvePoint(c, out Vector3 point, out Transform tgt);

            switch (action)
            {
                // ---------------- locomotion
                case "walk_to":
                case "go_to":
                case "run_to":
                {
                    float spd = c.speed > 0f ? c.speed : ((c.run || action == "run_to") ? avatar.locomotion.runSpeed : -1f);
                    Transform faceT = null;
                    if (!string.IsNullOrEmpty(c.face)) avatar.ResolveTransform(c.face, out faceT);
                    if (tgt != null)
                    {
                        float stop = c.stop_distance >= 0f ? c.stop_distance : 0.8f;
                        if (!avatar.WalkTo(tgt.position, spd, stop, cb, null, faceT != null ? faceT : tgt)) Finish(ActionResult.Failed, "unreachable");
                    }
                    else if (hasPoint)
                    {
                        float? fy = float.IsNaN(c.yaw) ? (float?)null : c.yaw;
                        if (!avatar.WalkTo(point, spd, c.stop_distance, cb, fy, faceT)) Finish(ActionResult.Failed, "unreachable");
                    }
                    else Finish(ActionResult.Failed, "need target or position");
                    break;
                }
                case "stop": avatar.Stop(); Finish(); break;
                case "turn_to":
                    if (!float.IsNaN(c.yaw)) avatar.TurnTo(c.yaw, cb);
                    else if (hasPoint) avatar.TurnToward(point, cb);
                    else Finish(ActionResult.Failed, "need yaw, target or position");
                    break;
                case "turn_by":
                    avatar.TurnBy(float.IsNaN(c.angle) ? (float.IsNaN(c.yaw) ? 90f : c.yaw) : c.angle, cb);
                    break;
                case "teleport":
                    if (hasPoint) { avatar.Teleport(point, float.IsNaN(c.yaw) ? (float?)null : c.yaw); Finish(); }
                    else Finish(ActionResult.Failed, "need position or target");
                    break;
                case "set_speed":
                    if (c.speed > 0f) avatar.locomotion.walkSpeed = c.speed;
                    Finish();
                    break;

                // ---------------- head
                case "look_at":
                    if (tgt != null) avatar.LookAt(tgt, c.weight);
                    else if (hasPoint) avatar.LookAt(point, c.weight);
                    else { Finish(ActionResult.Failed, "need target or position"); break; }
                    if (!float.IsNaN(c.duration) && c.duration > 0f) { yield return new WaitForSeconds(c.duration); avatar.LookForward(); }
                    Finish();
                    break;
                case "look_forward":
                case "look_away":
                    avatar.LookForward(); Finish(); break;
                case "nod": avatar.Nod(c.count, cb); break;
                case "shake_head": avatar.ShakeHead(c.count, cb); break;
                case "head":
                case "head_pose":
                    avatar.HeadPose(float.IsNaN(c.yaw) ? 0f : c.yaw, c.pitch, c.roll, float.IsNaN(c.duration) ? -1f : c.duration, cb);
                    break;
                case "reset_head": avatar.ResetHead(); Finish(); break;

                // ---------------- arms
                case "point_at":
                case "present":
                    if (!hasPoint) { Finish(ActionResult.Failed, "need target or position"); break; }
                    if (action == "present") avatar.Present(point, hand, holdForever ? -1f : dur, cb);
                    else if (tgt != null) avatar.PointAt(tgt, hand, holdForever ? -1f : dur, cb);
                    else avatar.PointAt(point, hand, holdForever ? -1f : dur, cb);
                    break;
                case "reach":
                    if (!hasPoint) { Finish(ActionResult.Failed, "need target or position"); break; }
                    avatar.ReachTo(point, hand, float.IsNaN(c.duration) ? -1f : c.duration, cb);
                    holdForever = float.IsNaN(c.duration) || c.duration < 0f;
                    break;
                case "wave": avatar.Wave(hand == HandSide.Auto ? HandSide.Right : hand, float.IsNaN(c.duration) ? 2f : c.duration, cb); break;
                case "explain": avatar.Explain(float.IsNaN(c.duration) ? 4f : c.duration, c.energy, cb); holdForever = !float.IsNaN(c.duration) && c.duration < 0f; break;
                case "think": avatar.Think(dur, cb); break;
                case "shrug": avatar.Shrug(cb); break;
                case "release_hands": avatar.ReleaseHands(); Finish(); break;

                // ---------------- body
                case "bend":
                    avatar.Bend(c.forward, c.side, c.twist, float.IsNaN(c.hold) ? -1f : c.hold, cb);
                    break;
                case "crouch":
                    avatar.Crouch(c.amount, float.IsNaN(c.hold) ? -1f : c.hold, cb);
                    break;
                case "bow": avatar.Bow(float.IsNaN(c.angle) ? 30f : c.angle, cb); break;
                case "reset_body": avatar.ResetBody(); Finish(); break;
                case "reset_pose": avatar.ResetPose(); Finish(); break;

                // ---------------- falling
                case "fall":
                case "fall_backward":
                case "fall_forward":
                case "collapse":
                {
                    if (action == "fall_backward") avatar.FallBackward(c.force);
                    else if (action == "fall_forward") avatar.FallForward(c.force);
                    else if (action == "collapse") avatar.Collapse();
                    else avatar.Fall(AvatarMath.ToVector3(c.direction, Vector3.zero), c.force);
                    float t = 0f;
                    while (avatar.ragdoll != null && !avatar.ragdoll.IsSettled && t < 4f) { t += Time.deltaTime; yield return null; }
                    if (c.get_up_after >= 0f)
                    {
                        yield return new WaitForSeconds(c.get_up_after);
                        avatar.GetUp(cb);
                    }
                    else Finish();
                    break;
                }
                case "get_up": avatar.GetUp(cb); break;

                // ---------------- grabbing
                case "pick_up":
                case "grab":
                    if (tgt == null) { Finish(ActionResult.Failed, "need target (object name)"); break; }
                    avatar.PickUp(tgt, hand, cb);
                    break;
                case "show":
                case "show_object":
                    avatar.ShowHeld(float.IsNaN(c.duration) ? 3f : c.duration, cb);
                    break;
                case "put_down":
                case "place":
                    if (!hasPoint) { Finish(ActionResult.Failed, "need target or position"); break; }
                    avatar.PutDown(point, cb);
                    break;
                case "drop": avatar.Drop(); Finish(); break;

                // ---------------- speech
                case "speak":
                {
                    AudioClip clip = audioClips.Find(a => a != null && a.name == c.audio);
                    if (clip == null) { Finish(ActionResult.Failed, "unknown audio clip '" + c.audio + "'"); break; }
                    avatar.Speak(clip);
                    yield return null;
                    while (avatar.lipSync != null && avatar.lipSync.source != null && avatar.lipSync.source.isPlaying) yield return null;
                    Finish();
                    break;
                }
                case "stop_speaking": avatar.StopSpeaking(); Finish(); break;

                // ---------------- misc
                case "wait": yield return new WaitForSeconds(float.IsNaN(c.duration) ? 1f : Mathf.Max(0f, c.duration)); Finish(); break;
                case "status": Finish(ActionResult.Completed, avatar.GetStatusJson()); break;
                default:
                {
                    var provider = AvatarActionProviders.Find(action);
                    if (provider != null) provider.Execute(c, (r, m) => Finish(r, m));
                    else Finish(ActionResult.Failed, "unknown action '" + c.action + "'");
                    break;
                }
            }

            // Held poses report 'done' once they are reached; they stay until replaced/released.
            if (holdForever && !done) { yield return new WaitForSeconds(0.6f); Finish(); }
            while (!done) yield return null;

            string status = result == ActionResult.Completed ? "done" : result == ActionResult.Interrupted ? "interrupted" : "failed";
            Report(id, action, status, msg);
        }

        // ------------------------------------------------------------------ helpers
        bool ResolvePoint(AvatarCommand c, out Vector3 p, out Transform t)
        {
            t = null;
            p = Vector3.zero;
            if (!string.IsNullOrEmpty(c.target) && avatar.ResolveTransform(c.target, out t)) { p = t.position; return true; }
            if (c.position != null && c.position.Length >= 3) { p = AvatarMath.ToVector3(c.position, Vector3.zero); return true; }
            return false;
        }

        static HandSide ParseHand(string h)
        {
            if (string.IsNullOrEmpty(h)) return HandSide.Auto;
            switch (h.Trim().ToLowerInvariant())
            {
                case "left": case "l": return HandSide.Left;
                case "right": case "r": return HandSide.Right;
                case "both": return HandSide.Both;
                default: return HandSide.Auto;
            }
        }

        void Report(string id, string action, string status, string message = null)
        {
            var s = new AvatarCommandStatus { id = id, action = action, status = status, message = message };
            string json = JsonUtility.ToJson(s);
            if (logToConsole) Debug.Log("[Avatar] " + json, this);
            StatusJson?.Invoke(json);
            onStatus?.Invoke(json);
        }
    }
}
