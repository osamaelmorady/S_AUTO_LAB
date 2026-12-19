using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.Events;

namespace AutoLab
{
    /// <summary>
    /// A pressable hotspot on the wall display. Adds a BoxCollider + XR Simple Interactable
    /// (found by reflection, works with XRI 2.x and 3.x) and fires onPressed when it gets selected
    /// (ray trigger / poke). Also reacts to a mouse click in the Editor (old Input Manager only).
    /// </summary>
    [DisallowMultipleComponent]
    public class LabDisplayButton : MonoBehaviour
    {
        public UnityEvent onPressed = new UnityEvent();
        [Tooltip("Graphic faded in while an XR ray/poke hovers the button.")]
        public UnityEngine.UI.Graphic hoverGraphic;
        [Range(0f, 1f)] public float hoverAlpha = 0.12f;
        [Tooltip("Minimum seconds between two presses.")]
        public float cooldown = 0.35f;

        public bool IsHovered { get; private set; }

        Component _xr;
        PropertyInfo _isSelected, _isHovered;
        bool _wasSelected;
        float _lastPress = -10f;

        static Type s_SimpleType;
        static bool s_Searched;

        static readonly string[] k_TypeNames =
        {
            "UnityEngine.XR.Interaction.Toolkit.Interactables.XRSimpleInteractable", // XRI 3.x
            "UnityEngine.XR.Interaction.Toolkit.XRSimpleInteractable",               // XRI 2.x
        };

        public static Type SimpleInteractableType
        {
            get
            {
                if (s_Searched) return s_SimpleType;
                s_Searched = true;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    foreach (var n in k_TypeNames)
                    {
                        var t = asm.GetType(n, false);
                        if (t != null) { s_SimpleType = t; return t; }
                    }
                }
                Debug.LogWarning("[LabDisplay] XR Simple Interactable type not found (is XR Interaction Toolkit installed?). Buttons only respond to Press()/mouse.");
                return null;
            }
        }

        /// <summary>Size and depth are in the parent canvas' pixel units. The RectTransform pivot is top-left.</summary>
        public void Setup(float widthPx, float heightPx, float depthPx, bool addXR)
        {
            var bc = GetComponent<BoxCollider>();
            if (bc == null) bc = gameObject.AddComponent<BoxCollider>();
            bc.size = new Vector3(widthPx, heightPx, depthPx);
            bc.center = new Vector3(widthPx * 0.5f, -heightPx * 0.5f, -depthPx * 0.5f + 2f);
            if (addXR) AttachInteractable();
            SetHover(false);
        }

        public void AttachInteractable()
        {
            // reuse one that the user added by hand
            foreach (var c in GetComponents<Component>())
            {
                if (c != null && c.GetType().Name.Contains("Interactable")) { Bind(c); return; }
            }
            var t = SimpleInteractableType;
            if (t == null) return;
            Bind(gameObject.AddComponent(t));
        }

        void Bind(Component c)
        {
            _xr = c;
            var t = c.GetType();
            _isSelected = t.GetProperty("isSelected", BindingFlags.Public | BindingFlags.Instance);
            _isHovered = t.GetProperty("isHovered", BindingFlags.Public | BindingFlags.Instance);
        }

        void Awake()
        {
            if (_xr == null)
            {
                foreach (var c in GetComponents<Component>())
                    if (c != null && c.GetType().Name.Contains("Interactable")) { Bind(c); break; }
            }
        }

        void Update()
        {
            if (_xr == null) return;
            bool sel = _isSelected != null && (bool)_isSelected.GetValue(_xr);
            bool hov = _isHovered != null && (bool)_isHovered.GetValue(_xr);
            if (sel && !_wasSelected) Press();
            _wasSelected = sel;
            if (hov != IsHovered) SetHover(hov);
        }

        void SetHover(bool on)
        {
            IsHovered = on;
            if (hoverGraphic == null) return;
            var c = hoverGraphic.color;
            c.a = on ? hoverAlpha : 0f;
            hoverGraphic.color = c;
        }

        [ContextMenu("Press")]
        public void Press()
        {
            if (Time.unscaledTime - _lastPress < cooldown) return;
            _lastPress = Time.unscaledTime;
            onPressed.Invoke();
        }

        void OnMouseUpAsButton() { Press(); }
    }
}
