using System;
using System.Collections.Generic;

namespace AIInstructor
{
    /// <summary>
    /// Lets other systems (e.g. the lab wall display) add their own AI actions without editing the avatar scripts.
    /// Implement it on a MonoBehaviour and call AvatarActionProviders.Register(this) in OnEnable.
    /// </summary>
    public interface IAvatarActionProvider
    {
        /// <summary>Action names (lower case) this provider handles.</summary>
        IEnumerable<string> ActionNames { get; }
        /// <summary>Lines added to the AI system prompt: action help + current state.</summary>
        string PromptHelp { get; }
        /// <summary>Run the action and call done(result, message) once (can be immediately).</summary>
        void Execute(AvatarCommand command, Action<ActionResult, string> done);
    }

    public static class AvatarActionProviders
    {
        static readonly List<IAvatarActionProvider> s_List = new List<IAvatarActionProvider>();
        public static IReadOnlyList<IAvatarActionProvider> All => s_List;

        public static void Register(IAvatarActionProvider p) { if (p != null && !s_List.Contains(p)) s_List.Add(p); }
        public static void Unregister(IAvatarActionProvider p) { s_List.Remove(p); }

        public static IAvatarActionProvider Find(string action)
        {
            if (string.IsNullOrEmpty(action)) return null;
            string a = action.Trim().ToLowerInvariant();
            foreach (var p in s_List)
                foreach (var n in p.ActionNames)
                    if (n == a) return p;
            return null;
        }
    }
}
