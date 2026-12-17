using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace AIInstructor.Samples
{
    /// <summary>
    /// Desktop test harness (remove for the Quest build).
    /// Everything needs LEFT ALT held, so it never clashes with your own keys (e.g. G for talking to the AI).
    /// Alt+click floor = walk there (Alt+Shift+click = run). Alt + keys:
    /// 1 wave · 2 point at click spot · 3 explain · 4 nod · 5 shake head · 6 shrug · 7 think
    /// B bend forward · N side bend · T twist · C crouch · R reset pose · L look at camera / forward
    /// Q/E turn 90° · S stop · P play test speech.  (Falling is NOT on the keyboard.)
    /// </summary>
    public class AvatarDemoInput : MonoBehaviour
    {
        public AvatarController avatar;
        public Camera cam;
        public AudioClip testSpeech;
        public LayerMask floorMask = ~0;

        Vector3 lastClick;
        bool looking;

        void Awake()
        {
            if (avatar == null) avatar = GetComponent<AvatarController>();
            if (cam == null) cam = Camera.main;
        }

        void Update()
        {
            if (avatar == null) return;

            if (!AltHeld()) return;

            if (MouseClicked(out Vector2 mp) && cam != null)
            {
                Ray ray = cam.ScreenPointToRay(mp);
                if (Physics.Raycast(ray, out RaycastHit hit, 100f, floorMask, QueryTriggerInteraction.Ignore))
                {
                    lastClick = hit.point;
                    if (ShiftHeld()) avatar.RunTo(hit.point); else avatar.WalkTo(hit.point);
                }
            }

            if (Pressed(1)) avatar.Wave();
            if (Pressed(2)) avatar.PointAt(lastClick + Vector3.up * 0.8f);
            if (Pressed(3)) avatar.Explain(4f);
            if (Pressed(4)) avatar.Nod(2);
            if (Pressed(5)) avatar.ShakeHead(2);
            if (Pressed(6)) avatar.Shrug();
            if (Pressed(7)) avatar.Think(2.5f);
            if (Pressed(10)) avatar.Bend(35f, 0f, 0f, 1.5f);
            if (Pressed(11)) avatar.Bend(0f, 20f, 0f, 1.5f);
            if (Pressed(12)) avatar.Bend(0f, 0f, 35f, 1.5f);
            if (Pressed(13)) avatar.Crouch(0.7f, 2f);
            if (Pressed(14)) avatar.ResetPose();
            if (Pressed(15))
            {
                looking = !looking;
                if (looking && cam != null) avatar.LookAt(cam.transform); else avatar.LookForward();
            }
            if (Pressed(19)) avatar.TurnBy(-90f);
            if (Pressed(20)) avatar.TurnBy(90f);
            if (Pressed(21)) avatar.Stop();
            if (Pressed(22) && testSpeech != null) avatar.Speak(testSpeech);
        }

#if ENABLE_INPUT_SYSTEM
        static readonly Key[] keys =
        {
            Key.None, Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5, Key.Digit6, Key.Digit7, Key.None, Key.None,
            Key.B, Key.N, Key.T, Key.C, Key.R, Key.L, Key.None, Key.None, Key.None, Key.Q, Key.E, Key.S, Key.P
        };

        static bool Pressed(int i)
        {
            var kb = Keyboard.current;
            return kb != null && keys[i] != Key.None && kb[keys[i]].wasPressedThisFrame;
        }

        static bool ShiftHeld() => Keyboard.current != null && Keyboard.current.shiftKey.isPressed;
        static bool AltHeld() => Keyboard.current != null && Keyboard.current.leftAltKey.isPressed;

        static bool MouseClicked(out Vector2 pos)
        {
            pos = Vector2.zero;
            var m = Mouse.current;
            if (m == null || !m.leftButton.wasPressedThisFrame) return false;
            pos = m.position.ReadValue();
            return true;
        }
#else
        static readonly KeyCode[] keys =
        {
            KeyCode.None, KeyCode.Alpha1, KeyCode.Alpha2, KeyCode.Alpha3, KeyCode.Alpha4, KeyCode.Alpha5, KeyCode.Alpha6, KeyCode.Alpha7, KeyCode.None, KeyCode.None,
            KeyCode.B, KeyCode.N, KeyCode.T, KeyCode.C, KeyCode.R, KeyCode.L, KeyCode.None, KeyCode.None, KeyCode.None, KeyCode.Q, KeyCode.E, KeyCode.S, KeyCode.P
        };

        static bool Pressed(int i) => keys[i] != KeyCode.None && Input.GetKeyDown(keys[i]);
        static bool ShiftHeld() => Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        static bool AltHeld() => Input.GetKey(KeyCode.LeftAlt);

        static bool MouseClicked(out Vector2 pos)
        {
            pos = Input.mousePosition;
            return Input.GetMouseButtonDown(0);
        }
#endif
    }
}
