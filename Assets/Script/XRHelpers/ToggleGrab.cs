using System.Collections;
using System.Reflection;
using UnityEngine;
using UnityEngine.Events;

namespace AutoLab
{
    /// <summary>
    /// Put this ONLY on the object you want to hold with one press (next to its XR Grab Interactable).
    ///   Press once  -> grab. You can let go of the button, the object stays in your hand.
    ///   Press again -> release (it drops, keeping your hand's motion so you can also throw it).
    /// Nothing else in the scene changes. Works with XR Interaction Toolkit 2.x and 3.x.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(100)]
    public class ToggleGrab : MonoBehaviour
    {
        [Tooltip("Keep the hand's speed when released (throw). Off = just drop.")]
        public bool keepHandVelocityOnRelease = true;
        public UnityEvent onHeld = new UnityEvent();
        public UnityEvent onReleased = new UnityEvent();

        /// <summary>True while the object is held after the button was let go.</summary>
        public bool IsLatched { get; private set; }

        Component _grab;
        PropertyInfo _isSelected, _interactorsSelecting, _throwOnDetach;
        Rigidbody _rb;

        Component _hand;                 // the interactor that grabbed it
        PropertyInfo _handPressed;       // interactor.isSelectActive
        Vector3 _localPos;               // object pose relative to the hand
        Quaternion _localRot;
        bool _wasSelected, _handWasPressed, _suppress, _origThrow = true, _throwSaved;
        bool _wasKinematic, _usedGravity;
        Vector3 _lastPos, _vel;

        void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            foreach (var c in GetComponents<Component>())
            {
                if (c == null || !c.GetType().Name.Contains("GrabInteractable")) continue;
                _grab = c;
                var t = c.GetType();
                _isSelected = t.GetProperty("isSelected");
                _interactorsSelecting = t.GetProperty("interactorsSelecting");
                _throwOnDetach = t.GetProperty("throwOnDetach");
                break;
            }
            if (_grab == null) Debug.LogWarning("[ToggleGrab] No XR Grab Interactable on " + name, this);
        }

        void Update()
        {
            if (_grab == null) return;
            bool selected = ((Behaviour)_grab).enabled && (bool)_isSelected.GetValue(_grab);
            bool handPressed = _hand != null && _handPressed != null && (bool)_handPressed.GetValue(_hand);

            // picked up by the AI avatar (or something else re-parented it) -> stop holding it ourselves
            if (IsLatched && HeldByAvatar()) { StopLatch(false); }

            // ---- second press while we hold it -> release
            if (IsLatched && ((handPressed && !_handWasPressed) || selected))
            {
                StopLatch(!selected);   // if XR grabbed it again, XR keeps it until the button is let go
                _suppress = true;       // ...and that release must NOT latch again
            }

            // ---- XR grab started: remember the hand, stop XR from throwing it on button-up
            if (selected && !_wasSelected && !IsLatched)
            {
                _hand = FirstSelectingInteractor();
                _handPressed = _hand != null ? _hand.GetType().GetProperty("isSelectActive") : null;
                if (!_suppress) SetThrow(false);
                else RestoreThrow();            // the "release" grab may throw normally
            }

            // ---- button let go -> keep holding
            if (!selected && _wasSelected)
            {
                if (_suppress) { RestoreThrow(); StartCoroutine(RestoreBody()); }
                else if (_hand != null && !HeldByAvatar()) StartLatch();
            }

            if (_suppress && !selected && !handPressed) _suppress = false;

            _wasSelected = selected;
            _handWasPressed = _hand != null && _handPressed != null && (bool)_handPressed.GetValue(_hand);
        }

        void LateUpdate()
        {
            if (!IsLatched) return;
            if (_hand == null || !_hand.gameObject.activeInHierarchy) { StopLatch(true); return; }
            var h = _hand.transform;
            transform.SetPositionAndRotation(h.TransformPoint(_localPos), h.rotation * _localRot);
            if (Time.deltaTime > 0f) _vel = Vector3.Lerp(_vel, (transform.position - _lastPos) / Time.deltaTime, 0.5f);
            _lastPos = transform.position;
        }

        void StartLatch()
        {
            var h = _hand.transform;
            _localPos = h.InverseTransformPoint(transform.position);
            _localRot = Quaternion.Inverse(h.rotation) * transform.rotation;
            if (_rb != null)
            {
                _wasKinematic = _rb.isKinematic;
                _usedGravity = _rb.useGravity;
                _rb.isKinematic = true;
                _rb.useGravity = false;
            }
            _lastPos = transform.position;
            _vel = Vector3.zero;
            IsLatched = true;
            onHeld.Invoke();
        }

        void StopLatch(bool drop)
        {
            if (!IsLatched) return;
            IsLatched = false;
            if (_rb != null)
            {
                _rb.isKinematic = _wasKinematic;
                _rb.useGravity = _usedGravity;
                if (drop && !_rb.isKinematic)
                {
                    Vector3 v = keepHandVelocityOnRelease ? _vel : Vector3.zero;
#if UNITY_6000_0_OR_NEWER
                    _rb.linearVelocity = v;
#else
                    _rb.velocity = v;
#endif
                    _rb.angularVelocity = Vector3.zero;
                }
            }
            if (drop) RestoreThrow();
            onReleased.Invoke();
        }

        // XR recorded "kinematic" when it re-grabbed the latched object; put the real physics back after its release
        IEnumerator RestoreBody()
        {
            if (_rb == null) yield break;
            _rb.isKinematic = _wasKinematic; _rb.useGravity = _usedGravity;
            yield return new WaitForFixedUpdate();
            if (IsLatched || _rb == null) yield break;
            _rb.isKinematic = _wasKinematic; _rb.useGravity = _usedGravity;
        }

        /// <summary>Release it from code.</summary>
        public void Release() { StopLatch(true); }

        Component FirstSelectingInteractor()
        {
            if (_interactorsSelecting == null) return null;
            if (_interactorsSelecting.GetValue(_grab) is IList list && list.Count > 0) return list[0] as Component;
            return null;
        }

        void SetThrow(bool on)
        {
            if (_throwOnDetach == null) return;
            if (!_throwSaved) { _origThrow = (bool)_throwOnDetach.GetValue(_grab); _throwSaved = true; }
            _throwOnDetach.SetValue(_grab, on);
        }

        void RestoreThrow()
        {
            if (_throwOnDetach == null || !_throwSaved) return;
            _throwOnDetach.SetValue(_grab, _origThrow);
            _throwSaved = false;
        }

        bool HeldByAvatar()
        {
            for (var p = transform.parent; p != null; p = p.parent)
                foreach (var c in p.GetComponents<MonoBehaviour>())
                    if (c != null && c.GetType().Name == "AvatarGrab") return true;
            return false;
        }

        void OnDisable() { StopLatch(false); RestoreThrow(); }
    }
}
