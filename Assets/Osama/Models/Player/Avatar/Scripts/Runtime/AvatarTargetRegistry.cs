using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;

namespace AIInstructor
{
    /// <summary>
    /// Named points of interest so the AI can say "pick_up obd" or "walk_to workbench".
    /// Fill it in bulk — any combination of:
    ///  • Objects        : drag MANY objects at once onto this list (name = GameObject name)
    ///  • Containers     : every child of these parents is registered (e.g. a "Lab Objects" parent)
    ///  • Auto Tag       : every GameObject with this tag
    ///  • Auto Grabbables: every XR Grab Interactable in the scene
    ///  • Named Targets  : optional, only when you want a custom name / alias
    /// Lookups ignore case, spaces, '_' and '-' ("OBD Scanner" == "obd_scanner" == "obdscanner").
    /// "user" / "player" / "camera" = the main (XR) camera.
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

        [Header("Bulk (drag many at once)")]
        [Tooltip("Select several objects in the Hierarchy and drag them all onto this list header. Their GameObject names are used.")]
        public List<Transform> objects = new List<Transform>();

        [Tooltip("All children of these objects are registered (one level deep, or all levels if 'Include All Levels').")]
        public List<Transform> containers = new List<Transform>();
        public bool includeAllLevels = false;

        [Header("Automatic")]
        [Tooltip("Register every XR Grab Interactable in the scene.")]
        public bool autoRegisterGrabbables = true;
        [Tooltip("Register every GameObject with this tag (leave empty to skip). Create the tag first in Tags & Layers.")]
        public string autoTag = "";

        [Header("Custom names / aliases (optional)")]
        public List<NamedTarget> targets = new List<NamedTarget>();

        [Tooltip("Fallback: search the scene by GameObject name when a name is not registered.")]
        public bool findByGameObjectName = true;

        // normalized key -> (display name, transform)
        readonly Dictionary<string, KeyValuePair<string, Transform>> map = new Dictionary<string, KeyValuePair<string, Transform>>();

        static readonly Regex CloneRx = new Regex(@"\s*\((Clone|\d+)\)\s*$");

        void Awake() => Rebuild();

        // ------------------------------------------------------------------ build
        [ContextMenu("Rebuild Now")]
        public void Rebuild()
        {
            map.Clear();
            foreach (var t in objects) Add(t != null ? t.name : null, t);
            foreach (var c in containers)
            {
                if (c == null) continue;
                if (includeAllLevels)
                {
                    foreach (var t in c.GetComponentsInChildren<Transform>(true))
                        if (t != c) Add(t.name, t);
                }
                else
                {
                    for (int i = 0; i < c.childCount; i++) Add(c.GetChild(i).name, c.GetChild(i));
                }
            }
            if (!string.IsNullOrEmpty(autoTag))
            {
                try { foreach (var go in GameObject.FindGameObjectsWithTag(autoTag)) Add(go.name, go.transform); }
                catch (UnityException) { Debug.LogWarning("[AvatarTargetRegistry] Tag '" + autoTag + "' does not exist.", this); }
            }
            if (autoRegisterGrabbables)
            {
#if UNITY_2022_2_OR_NEWER
                var all = UnityEngine.Object.FindObjectsByType<Behaviour>(FindObjectsSortMode.None);
#else
                var all = UnityEngine.Object.FindObjectsOfType<Behaviour>();
#endif
                foreach (var b in all)
                    if (b != null && b.GetType().Name.Contains("GrabInteractable")) Add(b.gameObject.name, b.transform);
            }
            // custom names last, so they win over automatic ones
            foreach (var t in targets)
                if (t != null && t.transform != null) Add(string.IsNullOrEmpty(t.name) ? t.transform.name : t.name, t.transform, true);
        }

        void Add(string name, Transform t, bool overwrite = false)
        {
            if (t == null || string.IsNullOrWhiteSpace(name)) return;
            string display = CloneRx.Replace(name.Trim(), "");
            string key = Norm(display);
            if (key.Length == 0) return;
            if (overwrite || !map.ContainsKey(key)) map[key] = new KeyValuePair<string, Transform>(display, t);
        }

        static string Norm(string s)
        {
            if (s == null) return "";
            var chars = new System.Text.StringBuilder(s.Length);
            foreach (char ch in s.ToLowerInvariant())
                if (char.IsLetterOrDigit(ch)) chars.Append(ch);
            return chars.ToString();
        }

        // ------------------------------------------------------------------ API
        public void Register(string name, Transform t) => Add(name, t, true);

        public void Unregister(string name) => map.Remove(Norm(name));

        /// <summary>Names the AI may use (display names).</summary>
        public IEnumerable<string> Names
        {
            get { foreach (var kv in map.Values) if (kv.Value != null) yield return kv.Key; }
        }

        public bool TryResolve(string name, out Transform t)
        {
            t = null;
            if (string.IsNullOrWhiteSpace(name)) return false;
            string key = Norm(name);
            if (key == "user" || key == "player" || key == "camera" || key == "viewer" || key == "me")
            {
                var cam = Camera.main;
                if (cam != null) { t = cam.transform; return true; }
            }
            if (map.TryGetValue(key, out var kv) && kv.Value != null) { t = kv.Value; return true; }
            // forgiving match: "obd" finds "OBD Scanner" if it is the only one containing it
            Transform found = null;
            int hits = 0;
            foreach (var e in map)
                if (e.Value.Value != null && (e.Key.Contains(key) || key.Contains(e.Key))) { found = e.Value.Value; hits++; }
            if (hits == 1) { t = found; return true; }
            if (findByGameObjectName)
            {
                var go = GameObject.Find(name.Trim());
                if (go != null) { t = go.transform; Add(go.name, t); return true; }
            }
            return false;
        }

#if UNITY_EDITOR
        /// <summary>Right-click the component ▸ "Add Selected Objects" — adds everything selected in the Hierarchy.</summary>
        [ContextMenu("Add Selected Objects")]
        void AddSelected()
        {
            UnityEditor.Undo.RecordObject(this, "Add selected targets");
            foreach (var go in UnityEditor.Selection.gameObjects)
                if (go != null && !UnityEditor.EditorUtility.IsPersistent(go) && go != gameObject && !objects.Contains(go.transform))
                    objects.Add(go.transform);
            UnityEditor.EditorUtility.SetDirty(this);
        }

        [ContextMenu("Log Registered Names")]
        void LogNames()
        {
            Rebuild();
            Debug.Log("[AvatarTargetRegistry] " + map.Count + " targets: " + string.Join(", ", new List<string>(Names)), this);
        }
#endif
    }
}
