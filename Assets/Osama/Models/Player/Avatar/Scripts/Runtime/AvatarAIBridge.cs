using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace AIInstructor
{
    /// <summary>
    /// The only link your AI code needs:
    ///   1. Put SystemPrompt (or GetSystemPromptAddon()) into your LLM instructions.
    ///   2. When the LLM answers, call:   string speech = bridge.HandleAIReply(replyText);
    ///      -> runs the actions found in the reply and returns the text to send to your TTS (actions removed).
    ///   3. When your TTS audio is ready, call:   bridge.Speak(audioClip);   (mouth moves automatically)
    /// No keyboard / mouse control. Only allowed actions are executed (falling is blocked).
    /// </summary>
    [DisallowMultipleComponent]
    public class AvatarAIBridge : MonoBehaviour
    {
        public AvatarController avatar;
        public AvatarCommandDispatcher dispatcher;

        [Tooltip("Actions the AI is allowed to trigger.")]
        public List<string> allowedActions = new List<string>
        {
            "walk_to", "go_to", "stop", "turn_to", "look_at", "look_forward",
            "pick_up", "grab", "show", "put_down", "place", "drop",
            "point_at", "present", "wave", "nod", "shake_head", "explain", "think", "shrug", "bow", "reset_pose", "wait"
        };

        [Tooltip("Look at the user while speaking.")]
        public bool lookAtUserWhileSpeaking = true;
        [Tooltip("Talking hand gestures while speaking (only if no other arm action is running).")]
        public bool explainWhileSpeaking = true;

        public bool logActions = true;

        static readonly Regex TagRx = new Regex(@"<action>(.*?)</action>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        static readonly Regex FenceRx = new Regex(@"```(?:json)?\s*(.*?)```", RegexOptions.Singleline | RegexOptions.IgnoreCase);

        void Awake()
        {
            if (avatar == null) avatar = GetComponent<AvatarController>();
            if (dispatcher == null) dispatcher = GetComponent<AvatarCommandDispatcher>();
        }

        // ------------------------------------------------------------------ 1) prompt
        /// <summary>Text to append to your LLM system prompt. Lists the objects/places from the target registry.</summary>
        public string GetSystemPromptAddon()
        {
            var sb = new StringBuilder();
            sb.AppendLine("You are also embodied as a 3D instructor avatar in a VR automotive lab.");
            sb.AppendLine("When the user asks you to do something physical, add the actions at the END of your reply inside <action>...</action> as a JSON array. Speak normally before it.");
            sb.AppendLine("Available actions:");
            sb.AppendLine("- {\"action\":\"walk_to\",\"target\":\"NAME\"}  walk to an object/place");
            sb.AppendLine("- {\"action\":\"pick_up\",\"target\":\"NAME\"}  walk to an object and pick it up");
            sb.AppendLine("- {\"action\":\"show\",\"duration\":3}  hold the carried object up for the user");
            sb.AppendLine("- {\"action\":\"put_down\",\"target\":\"NAME\"}  put the carried object down at a place");
            sb.AppendLine("- {\"action\":\"drop\"}  let go of the carried object");
            sb.AppendLine("- {\"action\":\"look_at\",\"target\":\"NAME\"}  (use \"user\" to look at the user)");
            sb.AppendLine("- {\"action\":\"point_at\",\"target\":\"NAME\"}, {\"action\":\"turn_to\",\"target\":\"NAME\"}");
            sb.AppendLine("- {\"action\":\"wave\"}, {\"action\":\"nod\"}, {\"action\":\"shake_head\"}, {\"action\":\"think\"}, {\"action\":\"shrug\"}, {\"action\":\"stop\"}");
            var names = new List<string>();
            if (avatar != null && avatar.targets != null) names.AddRange(avatar.targets.Names);
            sb.AppendLine("Known NAMEs: user" + (names.Count > 0 ? ", " + string.Join(", ", names) : ""));
            foreach (var p in AvatarActionProviders.All)
            {
                string help = p.PromptHelp;
                if (!string.IsNullOrEmpty(help)) sb.AppendLine(help.TrimEnd());
            }
            sb.AppendLine("Only use NAMEs from this list. If no action is needed, do not add an <action> block.");
            sb.AppendLine("Example: Sure, I'll bring it to you. <action>[{\"action\":\"pick_up\",\"target\":\"multimeter\"},{\"action\":\"walk_to\",\"target\":\"user\"},{\"action\":\"show\",\"duration\":3}]</action>");
            return sb.ToString();
        }

        // ------------------------------------------------------------------ 2) reply
        /// <summary>Runs the actions in an LLM reply and returns the clean text to speak.</summary>
        public string HandleAIReply(string reply)
        {
            if (string.IsNullOrEmpty(reply)) return reply;
            string speech = reply;
            string json = null;

            var m = TagRx.Match(reply);
            if (m.Success) { json = m.Groups[1].Value; speech = TagRx.Replace(reply, ""); }
            else
            {
                var f = FenceRx.Match(reply);
                if (f.Success && f.Groups[1].Value.Contains("\"action\"")) { json = f.Groups[1].Value; speech = FenceRx.Replace(reply, ""); }
            }
            if (!string.IsNullOrWhiteSpace(json)) RunActions(json.Trim());
            return speech.Trim();
        }

        /// <summary>Run actions JSON directly (single object or array).</summary>
        public void RunActions(string json)
        {
            if (dispatcher == null) { Debug.LogWarning("[AvatarAIBridge] No AvatarCommandDispatcher."); return; }
            string s = json.Trim();
            if (s.StartsWith("{") && !s.Contains("\"commands\"")) s = "[" + s + "]";
            // filter by whitelist
            string wrapped = s.StartsWith("[") ? "{\"sequential\":true,\"commands\":" + s + "}" : s;
            AvatarCommandBatch batch;
            try { batch = JsonUtility.FromJson<AvatarCommandBatch>(wrapped); }
            catch (System.Exception e) { Debug.LogWarning("[AvatarAIBridge] Bad action JSON: " + e.Message + "\n" + json); return; }
            if (batch == null || batch.commands == null) return;
            var ok = new List<AvatarCommand>();
            foreach (var c in batch.commands)
            {
                if (c == null || string.IsNullOrEmpty(c.action)) continue;
                string an = c.action.Trim().ToLowerInvariant();
                if (allowedActions.Contains(an) || AvatarActionProviders.Find(an) != null) ok.Add(c);
                else Debug.LogWarning("[AvatarAIBridge] Blocked action '" + c.action + "'");
            }
            if (ok.Count == 0) return;
            batch.commands = ok.ToArray();
            batch.sequential = true;
            if (logActions)
            {
                var names = new List<string>();
                foreach (var c in ok) names.Add(c.action + (string.IsNullOrEmpty(c.target) ? "" : "(" + c.target + ")"));
                Debug.Log("[AvatarAIBridge] Running: " + string.Join(" -> ", names));
            }
            dispatcher.ExecuteBatch(batch);
        }

        // ------------------------------------------------------------------ 3) voice
        /// <summary>Play the TTS clip; the mouth moves with the audio.</summary>
        public void Speak(AudioClip clip)
        {
            if (avatar == null || clip == null) return;
            if (lookAtUserWhileSpeaking && avatar.grab != null && !avatar.grab.IsBusy && !avatar.IsMoving) avatar.LookAt("user");
            avatar.Speak(clip);
            if (explainWhileSpeaking && avatar.gestures != null && !avatar.gestures.ArmsBusy && !(avatar.grab != null && avatar.grab.IsHolding))
                avatar.Explain(clip.length, 0.8f);
        }

        /// <summary>The AudioSource the mouth listens to — use it if your TTS plays/streams audio itself.</summary>
        public AudioSource VoiceSource => avatar != null && avatar.lipSync != null ? avatar.lipSync.source : null;
    }
}
