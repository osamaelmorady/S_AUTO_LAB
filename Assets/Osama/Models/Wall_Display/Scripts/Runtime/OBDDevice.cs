using System.Reflection;
using UnityEngine;
using UnityEngine.Events;

namespace AutoLab
{
    /// <summary>
    /// Put this on the OBD scanner (the object that already has XR Grab Interactable + Rigidbody).
    /// - Becomes ACTIVE the first time it is grabbed (by the user or by the AI avatar).
    /// - Becomes CONNECTED while it is active and inside / near the car area.
    /// LabDisplay reads IsActive / IsConnected.
    /// </summary>
    [DisallowMultipleComponent]
    public class OBDDevice : MonoBehaviour
    {
        [Header("Car area")]
        [Tooltip("A Box Collider (Is Trigger) around the car or around the OBD port under the dashboard.")]
        public Collider carArea;
        [Tooltip("Used only when Car Area is empty: a point (e.g. the OBD port).")]
        public Transform carPoint;
        [Tooltip("Metres from the car area / point at which the OBD connects.")]
        public float connectDistance = 0.25f;
        [Tooltip("Extra metres before it disconnects again (prevents flicker at the edge).")]
        public float disconnectMargin = 0.10f;

        [Header("Activation")]
        [Tooltip("Stay active after it is released (latched). Off = active only while held or connected.")]
        public bool stayActive = true;
        public bool activeOnStart = false;

        [Header("Optional LED")]
        public Renderer ledRenderer;
        public Color offColor = new Color(0.15f, 0.15f, 0.15f);
        public Color activeColor = new Color(1f, 0.65f, 0.1f);
        public Color connectedColor = new Color(0.2f, 1f, 0.35f);
        public float ledEmission = 2.5f;

        [Header("Events")]
        public UnityEvent onActivated = new UnityEvent();
        public UnityEvent onConnected = new UnityEvent();
        public UnityEvent onDisconnected = new UnityEvent();

        public bool IsActive { get; private set; }
        public bool IsConnected { get; private set; }
        public bool IsHeld { get; private set; }
        public float DistanceToCar { get; private set; } = float.PositiveInfinity;

        Component _grab;
        PropertyInfo _isSelected;
        Material _ledMat;
        int _ledState = -1;

        void Awake()
        {
            foreach (var c in GetComponentsInChildren<Component>(true))
            {
                if (c != null && c.GetType().Name.Contains("GrabInteractable"))
                {
                    _grab = c;
                    _isSelected = c.GetType().GetProperty("isSelected", BindingFlags.Public | BindingFlags.Instance);
                    break;
                }
            }
            if (_grab == null)
                Debug.LogWarning("[OBDDevice] No XR Grab Interactable found on " + name + ". Only the avatar grab will activate it.");
            if (ledRenderer != null) _ledMat = ledRenderer.material;
            IsActive = activeOnStart;
        }

        void Update()
        {
            IsHeld = HeldByXR() || HeldByAvatar();

            if (IsHeld && !IsActive)
            {
                IsActive = true;
                onActivated.Invoke();
            }

            DistanceToCar = ComputeDistance();
            bool near = IsConnected ? DistanceToCar <= connectDistance + disconnectMargin
                                    : DistanceToCar <= connectDistance;
            bool conn = IsActive && near;

            if (!stayActive && !IsHeld && !conn) IsActive = false;

            if (conn != IsConnected)
            {
                IsConnected = conn;
                if (conn) onConnected.Invoke(); else onDisconnected.Invoke();
            }
            UpdateLed();
        }

        bool HeldByXR()
        {
            return _grab != null && _isSelected != null && (bool)_isSelected.GetValue(_grab);
        }

        bool HeldByAvatar()
        {
            // AvatarGrab parents the object under a hand bone of the avatar
            for (var p = transform.parent; p != null; p = p.parent)
                foreach (var c in p.GetComponents<MonoBehaviour>())
                    if (c != null && c.GetType().Name == "AvatarGrab") return true;
            return false;
        }

        float ComputeDistance()
        {
            Vector3 pos = transform.position;
            if (carArea != null && carArea.enabled && carArea.gameObject.activeInHierarchy)
            {
                if (carArea is BoxCollider || carArea is SphereCollider || carArea is CapsuleCollider ||
                    (carArea is MeshCollider mc && mc.convex))
                    return Vector3.Distance(pos, carArea.ClosestPoint(pos));
                return Vector3.Distance(pos, carArea.bounds.ClosestPoint(pos));
            }
            if (carPoint != null) return Vector3.Distance(pos, carPoint.position);
            return float.PositiveInfinity;
        }

        void UpdateLed()
        {
            if (_ledMat == null) return;
            int s = IsConnected ? 2 : IsActive ? 1 : 0;
            if (s == _ledState) return;
            _ledState = s;
            Color c = s == 2 ? connectedColor : s == 1 ? activeColor : offColor;
            if (_ledMat.HasProperty("_BaseColor")) _ledMat.SetColor("_BaseColor", c);
            if (_ledMat.HasProperty("_Color")) _ledMat.SetColor("_Color", c);
            if (_ledMat.HasProperty("_EmissionColor"))
            {
                _ledMat.EnableKeyword("_EMISSION");
                _ledMat.SetColor("_EmissionColor", s == 0 ? Color.black : c * ledEmission);
            }
        }

        [ContextMenu("Test: Activate")]
        public void ForceActivate() { if (!IsActive) { IsActive = true; onActivated.Invoke(); } }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.2f, 1f, 0.4f, 0.6f);
            if (carPoint != null && carArea == null) Gizmos.DrawWireSphere(carPoint.position, connectDistance);
        }
    }
}
