using System;
using System.Collections.Generic;
using UnityEngine;

namespace AIInstructor
{
    /// <summary>
    /// Named points of interest so an AI/LLM can say "walk_to engine_bench" or "look_at user"
    /// instead of raw coordinates. "user" / "player" / "camera" resolve to the main (XR) camera
    /// unless you register them explicitly.
    /// </summary>
    [DisallowMultipleComponent]
    public class AvatarTargetRegistry : MonoBehaviour
    {
        [Serializable]
        public class NamedTarget
        {
            public string name;
            public Transform transform;
        }

        public List<NamedTarget> targets = new List<NamedTarget>();
        [Tooltip("Fallback: search the scene by GameObject name when a target is not registered.")]
        public bool findByGameObjectName = true;

        readonly Dictionary<string, Transform> cache = new Dictionary<string, Transform>(StringComparer.OrdinalIgnoreCase);

        void Awake() => Rebuild();

        public void Rebuild()
        {
            cache.Clear();
            foreach (var t in targets)
                if (t != null && !string.IsNullOrEmpty(t.name) && t.transform != null) cache[t.name.Trim()] = t.transform;
        }

        public void Register(string name, Transform t)
        {
            if (string.IsNullOrEmpty(name) || t == null) return;
            cache[name.Trim()] = t;
        }

        public void Unregister(string name)
        {
            if (!string.IsNullOrEmpty(name)) cache.Remove(name.Trim());
        }

        public IEnumerable<string> Names => cache.Keys;

        public bool TryResolve(string name, out Transform t)
        {
            t = null;
            if (string.IsNullOrEmpty(name)) return false;
            name = name.Trim();
            if (cache.TryGetValue(name, out t) && t != null) return true;
            string n = name.ToLowerInvariant();
            if (n == "user" || n == "player" || n == "camera" || n == "viewer")
            {
                var cam = Camera.main;
                if (cam != null) { t = cam.transform; return true; }
            }
            if (findByGameObjectName)
            {
                var go = GameObject.Find(name);
                if (go != null) { t = go.transform; cache[name] = t; return true; }
            }
            return false;
        }
    }
}
