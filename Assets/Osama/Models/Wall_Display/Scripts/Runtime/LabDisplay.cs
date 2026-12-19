using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UImage = UnityEngine.UI.Image;
using URawImage = UnityEngine.UI.RawImage;

namespace AutoLab
{
    public enum DiagStatus { OK, Warning, Fault }

    [Serializable]
    public class DiagItem
    {
        public string name = "Item";
        [Tooltip("Text shown on the right, e.g. OK, Normal, 88 °C")]
        public string value = "OK";
        public DiagStatus status = DiagStatus.OK;
        [Tooltip("Optional fault code listed in 'Active Fault Codes' when status is not OK, e.g. P0520")]
        public string dtcCode = "";
        public string dtcText = "";

        public DiagItem() { }
        public DiagItem(string n, string v, DiagStatus s = DiagStatus.OK, string code = "", string text = "")
        { name = n; value = v; status = s; dtcCode = code; dtcText = text; }
    }

    [Serializable]
    public class DiagSystem
    {
        [Tooltip("Short id used by RunDiagnostic(\"engine\")")]
        public string id = "engine";
        public string displayName = "Engine (ECM)";
        [Tooltip("Icon file in Resources/LabDisplay without 'icon_' (engine, transmission, brakes, airbag, bcm)")]
        public string icon = "engine";
        public List<DiagItem> items = new List<DiagItem>();

        public DiagStatus Worst
        {
            get
            {
                var w = DiagStatus.OK;
                foreach (var it in items) if (it != null && it.status > w) w = it.status;
                return w;
            }
        }
    }

    [Serializable] public class IntEvent : UnityEvent<int> { }
    [Serializable] public class StringEvent : UnityEvent<string> { }

    /// <summary>
    /// Functional S_AUTO_LAB wall display. Builds a World Space canvas (1774 x 887 px, same as the design image)
    /// on this GameObject: tabs, Vehicle Status, ECU Update, Live Data / Diagnostics and Active Fault Codes.
    /// Buttons are XR Simple Interactables (see LabDisplayButton).
    /// </summary>
    [DisallowMultipleComponent]
    public class LabDisplay : MonoBehaviour
    {
        public const float W = 1774f, H = 887f;

        public enum Axis { PlusX, MinusX, PlusY, MinusY, PlusZ, MinusZ }

        [Header("Placement / Axes")]
        [Tooltip("Physical width of the display in metres (height follows the 2:1 image).")]
        public float displayWidth = 1.774f;
        [Tooltip("Local axis of THIS object that points OUT of the screen, toward the person looking at it.")]
        public Axis screenFront = Axis.MinusZ;
        [Tooltip("Local axis of THIS object that points to the TOP of the screen.")]
        public Axis screenUp = Axis.PlusY;
        [Tooltip("Flip the picture left/right (use if text appears mirrored).")]
        public bool mirrorHorizontally = false;
        [Tooltip("Move the screen (metres, in this object's local space).")]
        public Vector3 positionOffset = Vector3.zero;
        [Tooltip("Extra rotation in degrees around the screen's own axes: X = tilt, Y = turn, Z = roll.")]
        public Vector3 rotationOffset = Vector3.zero;
        [Tooltip("Show the screen in the Scene view while editing (not saved in the scene).")]
        public bool previewInEditor = true;
        [Tooltip("Optional TMP font. Empty = TMP default font.")]
        public TMP_FontAsset font;

        [Header("OBD")]
        public OBDDevice obd;
        [Tooltip("Diagnostics only run while the OBD is connected to the car.")]
        public bool requireObdForDiagnostics = true;
        [Tooltip("ECU update only runs while the OBD is connected to the car.")]
        public bool requireObdForEcuUpdate = false;
        [Tooltip("Live data shows a car being driven (like the design image). Off = engine idling.")]
        public bool simulateDriving = true;

        [Header("ECU Update")]
        public float ecuUpdateDuration = 20f;
        public string fromVersion = "v2.3.1";
        public string toVersion = "v2.4.0";

        [Header("Diagnostics")]
        [Tooltip("Seconds a single system check takes.")]
        public float checkDuration = 3f;
        public List<DiagSystem> systems = new List<DiagSystem>();

        [Header("Quality")]
        [Tooltip("Pushes the screen slightly off the wall/quad behind it (metres) to stop flickering (z-fighting).")]
        public float surfaceOffset = 0.006f;
        [Tooltip("Makes all live text bigger (1 = design size). Text auto-shrinks if it does not fit.")]
        [Range(0.8f, 1.6f)] public float textScale = 1.2f;
        [Tooltip("Negative = sharper textures at a distance (helps the background text). -0.5 is a good value.")]
        [Range(-1.5f, 0f)] public float textureSharpness = -0.6f;
        [Tooltip("How often the live panels refresh per second (lower = cheaper on Quest).")]
        [Range(2f, 30f)] public float refreshRate = 10f;

        [Header("Interaction")]
        [Tooltip("Thickness of the button colliders in metres.")]
        public float buttonDepth = 0.03f;
        public bool addXRSimpleInteractables = true;

        [Header("Events")]
        public IntEvent onTabPressed = new IntEvent();
        public UnityEvent onEcuUpdateStarted = new UnityEvent();
        public UnityEvent onEcuUpdateFinished = new UnityEvent();
        public StringEvent onDiagnosticFinished = new StringEvent();

        // ---------- state ----------
        public enum Tab { Overview = 0, Diagnostics = 1, LiveData = 2, EcuUpdate = 3, Training = 4 }
        public enum EcuState { Idle, Running, Done, Failed }

        public Tab ActiveTab { get; private set; } = Tab.Overview;
        public EcuState EcuStatus { get; private set; } = EcuState.Idle;
        public float EcuProgress { get; private set; }
        public bool ObdActive => obd != null && obd.IsActive;
        public bool ObdConnected => obd != null && obd.IsConnected;
        public bool IsDiagnosing => _diagBusy >= 0;
        public float Rpm => _rpm;
        public float CoolantTemp => _coolant;
        public float Speed => Mathf.Max(0f, _speed);
        public float BrakePressure => _brake;
        public int DiagnosingSystem => _diagBusy;
        /// <summary>True when the system's result is known (OBD connected and the system was scanned).</summary>
        public bool IsChecked(int system) => ObdConnected && system >= 0 && system < _scanned.Length && _scanned[system];

        enum RightMode { Live, Diag }
        RightMode _rightMode = RightMode.Live;
        int _diagShown = -1;     // system shown in the right panel
        int _diagBusy = -1;      // system being checked
        int _diagRevealed;       // items already checked in the running check
        bool[] _scanned = new bool[0];
        bool _wasConnected;
        string _msg; Color _msgColor; float _msgUntil;
        float _nextLive;
        Coroutine _ecuCo, _diagCo;

        // ---------- colours ----------
        static readonly Color cWhite = new Color(0.94f, 0.97f, 1f);
        static readonly Color cDim = new Color(0.62f, 0.72f, 0.82f);
        static readonly Color cCyan = new Color(0f, 0.80f, 1f);
        static readonly Color cBlue = new Color(0f, 0.52f, 0.87f);
        static readonly Color cGreen = new Color(0.18f, 0.88f, 0.30f);
        static readonly Color cAmber = new Color(1f, 0.67f, 0.15f);
        static readonly Color cRed = new Color(1f, 0.30f, 0.30f);
        static readonly Color cTabIdle = new Color(0.03f, 0.13f, 0.23f, 0.95f);
        static readonly Color cTabLine = new Color(0.20f, 0.52f, 0.78f, 0.55f);

        // ---------- UI refs ----------
        RectTransform _root;
        readonly Dictionary<string, Sprite> _sprites = new Dictionary<string, Sprite>();
        static readonly string[] k_TabNames = { "Overview", "Diagnostics", "Live Data", "ECU Update", "Training" };
        static readonly string[] k_TabIcons = { "tab_overview", "tab_diagnostics", "tab_livedata", "tab_ecu", "tab_training" };
        static readonly float[] k_TabX = { 444, 668, 891, 1115, 1338 };
        UImage[] _tabFill = new UImage[5], _tabLine = new UImage[5], _tabIcon = new UImage[5];
        TextMeshProUGUI[] _tabLabel = new TextMeshProUGUI[5];
        TextMeshProUGUI _clock, _date;

        UImage _bannerBg, _bannerIcon; TextMeshProUGUI _bannerText;
        const int Rows = 5;
        UImage[] _rowSel = new UImage[Rows], _rowIcon = new UImage[Rows], _rowStatus = new UImage[Rows];
        TextMeshProUGUI[] _rowLabel = new TextMeshProUGUI[Rows];
        TextMeshProUGUI _diagHint, _obdText; UImage _obdIcon;

        UImage _ecuIcon, _ecuBarBg, _ecuBarFill, _ecuStepIcon;
        TextMeshProUGUI _ecuStatus, _ecuPercent, _ecuStep;

        UImage _rpIcon; TextMeshProUGUI _rpTitle, _rpBadge;
        UImage[] _rpRowIcon = new UImage[Rows], _rpRowStatus = new UImage[Rows], _rpRowLine = new UImage[Rows];
        TextMeshProUGUI[] _rpRowName = new TextMeshProUGUI[Rows], _rpRowValue = new TextMeshProUGUI[Rows];

        UImage _dtcIcon, _dtcOkIcon; TextMeshProUGUI _dtcTitle, _dtcText;

        // live values
        float _rpm, _speed, _coolant = 76f, _brake;

        // ================================================================== lifecycle

        void Reset() { FillDefaultSystems(); }

        void Awake()
        {
            if (!Application.isPlaying) return;
            if (systems == null || systems.Count == 0) FillDefaultSystems();
            _scanned = new bool[systems.Count];
            if (obd == null) obd = FindAnyOBD();
            Build(false);
        }

        // ================================================================== axes / placement

        static Vector3 AxisVec(Axis a)
        {
            switch (a)
            {
                case Axis.PlusX: return Vector3.right;
                case Axis.MinusX: return Vector3.left;
                case Axis.PlusY: return Vector3.up;
                case Axis.MinusY: return Vector3.down;
                case Axis.PlusZ: return Vector3.forward;
                default: return Vector3.back;
            }
        }

        /// <summary>Rotation of the canvas relative to this object, built from screenFront / screenUp / rotationOffset.</summary>
        public Quaternion ScreenLocalRotation
        {
            get
            {
                Vector3 front = AxisVec(screenFront), up = AxisVec(screenUp);
                if (Mathf.Abs(Vector3.Dot(front, up)) > 0.5f)
                {
                    // invalid combination (same/opposite axis) -> pick any perpendicular up
                    up = Mathf.Abs(front.y) > 0.5f ? Vector3.forward : Vector3.up;
                }
                // a world-space canvas is seen from its -Z side, so its +Z must point away from the viewer
                return Quaternion.LookRotation(-front, up) * Quaternion.Euler(rotationOffset);
            }
        }

        Vector3 ScreenLocalScale
        {
            get
            {
                float s = displayWidth / W;
                return new Vector3(mirrorHorizontally ? -s : s, s, s);
            }
        }

        void ApplyPlacement()
        {
            if (_root == null) return;
            // push along the REAL front of the screen (includes Rotation Offset), toward the viewer
            Vector3 realFront = ScreenLocalRotation * Vector3.back;
            _root.localPosition = positionOffset + realFront * surfaceOffset;
            _root.localRotation = ScreenLocalRotation;
            _root.localScale = ScreenLocalScale;
        }

        void OnValidate()
        {
            if (AxisVec(screenFront) == AxisVec(screenUp) || AxisVec(screenFront) == -AxisVec(screenUp))
                Debug.LogWarning("[LabDisplay] Screen Front and Screen Up cannot be the same axis.", this);
            if (Application.isPlaying) { ApplyPlacement(); return; }
#if UNITY_EDITOR
            UnityEditor.EditorApplication.delayCall -= EditorRefreshPreview;
            UnityEditor.EditorApplication.delayCall += EditorRefreshPreview;
#endif
        }

#if UNITY_EDITOR
        void OnEnable()
        {
            if (Application.isPlaying) return;
            UnityEditor.EditorApplication.delayCall -= EditorRefreshPreview;
            UnityEditor.EditorApplication.delayCall += EditorRefreshPreview;
        }

        void OnDisable()
        {
            if (!Application.isPlaying) ClearPreview();
        }

        void OnPlayModeChanged(UnityEditor.PlayModeStateChange st)
        {
            if (this == null) return;
            if (st == UnityEditor.PlayModeStateChange.ExitingEditMode) ClearPreview();
        }

        void OnSceneClosing(UnityEngine.SceneManagement.Scene scene, bool removing)
        {
            if (this != null) ClearPreview();
        }

        void EditorRefreshPreview()
        {
            if (this == null || Application.isPlaying) return;
            UnityEditor.EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            UnityEditor.EditorApplication.playModeStateChanged += OnPlayModeChanged;
            UnityEditor.SceneManagement.EditorSceneManager.sceneClosing -= OnSceneClosing;
            UnityEditor.SceneManagement.EditorSceneManager.sceneClosing += OnSceneClosing;
            ClearPreview();
            if (!previewInEditor || !isActiveAndEnabled) return;
            if (UnityEditor.EditorUtility.IsPersistent(this)) return; // prefab asset, not a scene object
            if (systems == null || systems.Count == 0) FillDefaultSystems();
            _scanned = new bool[systems.Count];
            Build(true);
            RefreshAll();
            foreach (var t in _root.GetComponentsInChildren<Transform>(true))
                t.gameObject.hideFlags = HideFlags.DontSave | HideFlags.NotEditable;
        }

        [ContextMenu("Refresh Editor Preview")]
        void MenuRefreshPreview() => EditorRefreshPreview();
#endif

        void ClearPreview()
        {
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                var c = transform.GetChild(i);
                if (c.name == "DisplayCanvas_Preview")
                {
                    if (Application.isPlaying) Destroy(c.gameObject); else DestroyImmediate(c.gameObject);
                }
            }
            _sprites.Clear();
        }

        void OnDrawGizmos()
        {
            var m = transform.localToWorldMatrix * Matrix4x4.TRS(positionOffset, ScreenLocalRotation, ScreenLocalScale);
            Gizmos.matrix = m;
            float hw = W * 0.5f, hh = H * 0.5f;
            Vector3 tl = new Vector3(-hw, hh), tr = new Vector3(hw, hh), br = new Vector3(hw, -hh), bl = new Vector3(-hw, -hh);
            Gizmos.color = new Color(0f, 0.8f, 1f, 0.9f);
            Gizmos.DrawLine(tr, br); Gizmos.DrawLine(br, bl); Gizmos.DrawLine(bl, tl);
            Gizmos.color = Color.yellow;                       // TOP edge
            Gizmos.DrawLine(tl, tr);
            Gizmos.DrawLine(new Vector3(-40, hh), new Vector3(0, hh + 60));
            Gizmos.DrawLine(new Vector3(40, hh), new Vector3(0, hh + 60));
            Gizmos.color = Color.green;                        // FRONT direction (toward the viewer)
            Gizmos.DrawLine(Vector3.zero, new Vector3(0, 0, -350));
            Gizmos.DrawLine(new Vector3(0, 0, -350), new Vector3(30, 0, -300));
            Gizmos.DrawLine(new Vector3(0, 0, -350), new Vector3(-30, 0, -300));
            Gizmos.color = Color.red;                          // LEFT edge marker (should be on your left)
            Gizmos.DrawLine(new Vector3(-hw + 20, hh - 20), new Vector3(-hw + 20, -hh + 20));
            Gizmos.matrix = Matrix4x4.identity;
        }

        void Start() { RefreshAll(); }

        static OBDDevice FindAnyOBD()
        {
#if UNITY_2022_2_OR_NEWER
            return FindFirstObjectByType<OBDDevice>();
#else
            return FindObjectOfType<OBDDevice>();
#endif
        }

        void Update()
        {
            bool conn = ObdConnected;
            if (conn && !_wasConnected)
            {
                for (int i = 0; i < _scanned.Length; i++) _scanned[i] = true; // quick scan on connect
            }
            if (!conn && _wasConnected)
            {
                for (int i = 0; i < _scanned.Length; i++) _scanned[i] = false;
            }
            _wasConnected = conn;

            if (Time.time >= _nextLive) { _nextLive = Time.time + 0.5f; SimulateLive(); }
            if (Time.time >= _nextRefresh)
            {
                _nextRefresh = Time.time + 1f / Mathf.Max(1f, refreshRate);
                var now = DateTime.Now;
                SetT(_clock, now.ToString("HH:mm", CultureInfo.InvariantCulture));
                SetT(_date, now.ToString("ddd, MMM d", CultureInfo.InvariantCulture));
                RefreshAll();
            }

            // spinners (only the ones that are spinning are touched)
            var spin = Spr("spinner");
            float z = -Time.time * 360f;
            for (int i = 0; i < Rows; i++)
            {
                Spin(_rowStatus[i], spin, z);
                Spin(_rpRowStatus[i], spin, z);
            }
            Spin(_ecuStepIcon, spin, z);
        }

        float _nextRefresh;

        static void Spin(UImage img, Sprite spin, float z)
        {
            var rt = img.rectTransform;
            if (img.sprite == spin && img.enabled && img.gameObject.activeInHierarchy) rt.localEulerAngles = new Vector3(0, 0, z);
            else if (rt.localEulerAngles != Vector3.zero) rt.localEulerAngles = Vector3.zero;
        }

        /// <summary>Changes the text only when it is different (avoids rebuilding text meshes every frame).</summary>
        static void SetT(TextMeshProUGUI t, string s)
        {
            if (t == null) return;
            if (s == null) s = "";
            if (t.text != s) t.text = s;
        }

        // ================================================================== public API

        public void ShowTab(int index) => PressTab(Mathf.Clamp(index, 0, 4));
        public void ShowTab(Tab tab) => PressTab((int)tab);

        /// <summary>Starts (or restarts after finishing) the ECU software update.</summary>
        public bool StartEcuUpdate()
        {
            if (EcuStatus == EcuState.Running) return false;
            if (requireObdForEcuUpdate && !ObdConnected)
            {
                Flash("Connect the OBD to the car first", cAmber);
                EcuStatus = EcuState.Failed; _ecuFailReason = "OBD not connected";
                return false;
            }
            if (_ecuCo != null) StopCoroutine(_ecuCo);
            _ecuCo = StartCoroutine(EcuRoutine());
            return true;
        }

        /// <summary>Runs a check of one system: id or name, e.g. "engine", "airbag", "brakes", "Transmission".</summary>
        public bool RunDiagnostic(string system)
        {
            int i = FindSystem(system);
            if (i < 0) { Debug.LogWarning("[LabDisplay] Unknown system: " + system); return false; }
            return RunDiagnostic(i);
        }

        public bool RunDiagnostic(int systemIndex)
        {
            if (systemIndex < 0 || systemIndex >= systems.Count) return false;
            ActiveTab = Tab.Diagnostics;
            _rightMode = RightMode.Diag;
            _diagShown = systemIndex;
            if (requireObdForDiagnostics && !ObdConnected)
            {
                Flash(ObdActive ? "Bring the OBD to the car to run diagnostics" : "Grab the OBD and connect it to the car", cAmber);
                return false;
            }
            if (_diagCo != null) StopCoroutine(_diagCo);
            _diagCo = StartCoroutine(DiagRoutine(systemIndex));
            return true;
        }

        /// <summary>Changes a diagnostic result at runtime (e.g. to inject a fault for a training scenario).</summary>
        public bool SetItemStatus(string system, string itemName, DiagStatus status, string value = null, string dtcCode = null, string dtcText = null)
        {
            int s = FindSystem(system);
            if (s < 0) return false;
            foreach (var it in systems[s].items)
            {
                if (it == null || !Norm(it.name).Contains(Norm(itemName))) continue;
                it.status = status;
                if (value != null) it.value = value;
                if (dtcCode != null) it.dtcCode = dtcCode;
                if (dtcText != null) it.dtcText = dtcText;
                return true;
            }
            return false;
        }

        public int FindSystem(string s)
        {
            string n = Norm(s);
            if (n.Length == 0) return -1;
            for (int i = 0; i < systems.Count; i++) if (Norm(systems[i].id) == n) return i;
            for (int i = 0; i < systems.Count; i++)
                if (Norm(systems[i].displayName).Contains(n) || n.Contains(Norm(systems[i].id))) return i;
            return -1;
        }

        static string Norm(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new System.Text.StringBuilder();
            foreach (var ch in s.ToLowerInvariant()) if (char.IsLetterOrDigit(ch)) sb.Append(ch);
            return sb.ToString();
        }

        [ContextMenu("Test/ECU Update")] void TestEcu() => StartEcuUpdate();
        [ContextMenu("Test/Check Engine")] void TestEngine() => RunDiagnostic("engine");
        [ContextMenu("Test/Check Airbag")] void TestAirbag() => RunDiagnostic("airbag");
        [ContextMenu("Test/Force OBD Connected")] void TestObd() { if (obd != null) obd.ForceActivate(); }
        [ContextMenu("Reset Default Diagnostic Systems")] void ResetSystems() { FillDefaultSystems(); }

        // ================================================================== tabs / buttons

        void PressTab(int i)
        {
            onTabPressed.Invoke(i);
            ActiveTab = (Tab)i;
            switch (ActiveTab)
            {
                case Tab.Overview:
                case Tab.LiveData:
                case Tab.Training:
                    _rightMode = RightMode.Live; break;
                case Tab.Diagnostics:
                    _rightMode = RightMode.Diag;
                    if (requireObdForDiagnostics && !ObdConnected)
                        Flash(ObdActive ? "Bring the OBD to the car to run diagnostics" : "Grab the OBD and connect it to the car", cAmber);
                    break;
                case Tab.EcuUpdate:
                    StartEcuUpdate(); break;
            }
        }

        void PressRow(int row)
        {
            if (row < systems.Count) RunDiagnostic(row);
        }

        void Flash(string text, Color c, float seconds = 3f) { _msg = text; _msgColor = c; _msgUntil = Time.time + seconds; }

        // ================================================================== routines

        string _ecuFailReason = "";

        IEnumerator EcuRoutine()
        {
            EcuStatus = EcuState.Running;
            EcuProgress = 0f;
            onEcuUpdateStarted.Invoke();
            float t0 = Time.time, dur = Mathf.Max(1f, ecuUpdateDuration);
            while (EcuProgress < 1f)
            {
                if (requireObdForEcuUpdate && !ObdConnected)
                {
                    EcuStatus = EcuState.Failed; _ecuFailReason = "OBD disconnected";
                    _ecuCo = null; yield break;
                }
                EcuProgress = Mathf.Clamp01((Time.time - t0) / dur);
                yield return null;
            }
            EcuStatus = EcuState.Done;
            _ecuCo = null;
            onEcuUpdateFinished.Invoke();
        }

        IEnumerator DiagRoutine(int s)
        {
            _diagBusy = s;
            _diagRevealed = 0;
            var sys = systems[s];
            int n = Mathf.Max(1, sys.items.Count);
            float step = Mathf.Max(0.2f, checkDuration) / n;
            for (int i = 0; i < n; i++)
            {
                float t = 0;
                while (t < step)
                {
                    if (requireObdForDiagnostics && !ObdConnected)
                    {
                        Flash("Check aborted: OBD disconnected", cRed);
                        _diagBusy = -1; _diagCo = null; yield break;
                    }
                    t += Time.deltaTime; yield return null;
                }
                _diagRevealed = i + 1;
            }
            if (s < _scanned.Length) _scanned[s] = true;
            _diagBusy = -1;
            _diagCo = null;
            onDiagnosticFinished.Invoke(sys.id);
        }

        // ================================================================== live data

        void SimulateLive()
        {
            float t = Time.time;
            if (!ObdConnected) { _coolant = Mathf.MoveTowards(_coolant, 76f, 0.05f); return; }
            if (simulateDriving)
            {
                float a = Mathf.PerlinNoise(t * 0.15f, 1.3f);
                float brakeN = Mathf.PerlinNoise(t * 0.25f, 7.1f);
                _brake = brakeN > 0.68f ? (brakeN - 0.68f) * 140f : 0f;
                _speed = Mathf.Lerp(48f, 72f, a) - _brake * 0.25f;
                _rpm = Mathf.Lerp(2050f, 2750f, a) + Mathf.Sin(t * 7f) * 25f;
            }
            else
            {
                _speed = 0f;
                _brake = 0f;
                _rpm = 800f + Mathf.Sin(t * 3f) * 15f + Mathf.PerlinNoise(t, 0f) * 20f;
            }
            _coolant = Mathf.MoveTowards(_coolant, 87f + Mathf.PerlinNoise(t * 0.05f, 3f), 0.12f);
        }

        // ================================================================== refresh

        void RefreshAll()
        {
            RefreshTabs();
            RefreshVehicleStatus();
            RefreshEcu();
            RefreshRightPanel();
            RefreshDtc();
        }

        void RefreshTabs()
        {
            for (int i = 0; i < 5; i++)
            {
                bool on = (int)ActiveTab == i;
                bool ecuBusy = i == (int)Tab.EcuUpdate && EcuStatus == EcuState.Running;
                _tabFill[i].color = on ? cBlue : cTabIdle;
                _tabLine[i].color = on || ecuBusy ? new Color(0.35f, 0.85f, 1f, 0.95f) : cTabLine;
                _tabIcon[i].color = on ? Color.white : new Color(0.92f, 0.96f, 1f);
                _tabLabel[i].color = on ? Color.white : new Color(0.88f, 0.92f, 0.97f);
            }
        }

        DiagStatus? RowStatus(int s)
        {
            if (!ObdConnected || s >= _scanned.Length || !_scanned[s]) return null;
            return systems[s].Worst;
        }

        void RefreshVehicleStatus()
        {
            bool conn = ObdConnected;
            int faults = 0, warns = 0;
            if (conn)
                for (int s = 0; s < systems.Count; s++)
                {
                    var st = RowStatus(s);
                    if (st == DiagStatus.Fault) faults++; else if (st == DiagStatus.Warning) warns++;
                }

            // banner
            string text; Color col; string icon;
            if (Time.time < _msgUntil) { text = _msg; col = _msgColor; icon = "ring_warning"; }
            else if (_diagBusy >= 0) { text = "Checking " + ShortName(_diagBusy) + "..."; col = cCyan; icon = "spinner_ring"; }
            else if (!ObdActive) { text = "OBD Not Connected"; col = cDim; icon = "ring_warning"; }
            else if (!conn) { text = "OBD Active - Connect to Car"; col = cAmber; icon = "ring_warning"; }
            else if (faults > 0) { text = faults + (faults == 1 ? " Active Fault" : " Active Faults"); col = cRed; icon = "ring_warning"; }
            else if (warns > 0) { text = warns + (warns == 1 ? " Warning" : " Warnings"); col = cAmber; icon = "ring_warning"; }
            else { text = "No Active Faults"; col = cGreen; icon = "ring_check"; }
            SetT(_bannerText, text);
            _bannerText.color = col;
            _bannerIcon.sprite = Spr(icon == "spinner_ring" ? "ring" : icon);
            _bannerIcon.color = col;
            _bannerBg.color = new Color(col.r, col.g, col.b, 0.10f);

            for (int i = 0; i < Rows; i++)
            {
                bool has = i < systems.Count;
                _rowLabel[i].gameObject.SetActive(has);
                _rowIcon[i].gameObject.SetActive(has);
                _rowStatus[i].gameObject.SetActive(has);
                if (!has) continue;
                SetT(_rowLabel[i], systems[i].displayName);
                _rowIcon[i].sprite = Spr("icon_" + systems[i].icon);
                bool sel = ActiveTab == Tab.Diagnostics && _rightMode == RightMode.Diag && _diagShown == i;
                _rowSel[i].color = sel ? new Color(0f, 0.75f, 1f, 0.16f) : new Color(0f, 0.75f, 1f, 0f);
                if (_diagBusy == i) { _rowStatus[i].sprite = Spr("spinner"); _rowStatus[i].color = cCyan; }
                else SetStatusIcon(_rowStatus[i], RowStatus(i));
            }

            _diagHint.gameObject.SetActive(ActiveTab == Tab.Diagnostics);
            SetT(_diagHint, conn ? "Select a system to run a check" : "Connect the OBD to run checks");

            if (!ObdActive) { SetT(_obdText, "OBD-II scanner: inactive (grab it to activate)"); _obdText.color = cDim; SetStatusIcon(_obdIcon, null); }
            else if (!conn) { SetT(_obdText, "OBD-II scanner: active, not connected"); _obdText.color = cAmber; _obdIcon.sprite = Spr("status_warning"); _obdIcon.color = Color.white; }
            else { SetT(_obdText, "OBD-II scanner: connected to vehicle"); _obdText.color = cGreen; _obdIcon.sprite = Spr("status_ok"); _obdIcon.color = Color.white; }
        }

        string ShortName(int s)
        {
            string n = systems[s].displayName;
            int p = n.IndexOf('(');
            return (p > 0 ? n.Substring(0, p) : n).Trim();
        }

        void SetStatusIcon(UImage img, DiagStatus? st)
        {
            img.color = Color.white;
            if (st == null) img.sprite = Spr("status_unknown");
            else if (st == DiagStatus.OK) img.sprite = Spr("status_ok");
            else if (st == DiagStatus.Warning) img.sprite = Spr("status_warning");
            else img.sprite = Spr("status_fault");
        }

        static readonly string[] k_EcuSteps = { "Preparing ECU", "Erasing Memory", "Writing Software", "Verifying" };
        static readonly float[] k_EcuStepEnd = { 0.10f, 0.25f, 0.90f, 1.01f };

        void RefreshEcu()
        {
            float p = EcuStatus == EcuState.Done ? 1f : EcuStatus == EcuState.Idle ? 0f : EcuProgress;
            const float barW = 396f, barH = 30f;
            float fw = p <= 0f ? 0f : Mathf.Max(barH, barW * p);
            var fsz = new Vector2(fw, barH);
            if (_ecuBarFill.rectTransform.sizeDelta != fsz) _ecuBarFill.rectTransform.sizeDelta = fsz;
            _ecuBarFill.enabled = fw > 0f;
            SetT(_ecuPercent, Mathf.FloorToInt(p * 100f + 0.0001f) + "%");

            switch (EcuStatus)
            {
                case EcuState.Idle:
                    _ecuIcon.color = cWhite;
                    SetT(_ecuStatus, "Ready to update  " + fromVersion + "  >  " + toVersion); _ecuStatus.color = cWhite;
                    _ecuStepIcon.sprite = Spr("ring"); _ecuStepIcon.color = cCyan;
                    SetT(_ecuStep, "Press ECU Update to start"); _ecuStep.color = cDim;
                    _ecuBarFill.color = cCyan; _ecuPercent.color = cWhite;
                    break;
                case EcuState.Running:
                    int k = 0; while (k < 3 && p >= k_EcuStepEnd[k]) k++;
                    float remain = Mathf.Max(0f, ecuUpdateDuration * (1f - p));
                    _ecuIcon.color = cCyan;
                    SetT(_ecuStatus, "Programming ECU...   " + Mathf.CeilToInt(remain) + " s left"); _ecuStatus.color = cWhite;
                    _ecuStepIcon.sprite = Spr("spinner"); _ecuStepIcon.color = cCyan;
                    SetT(_ecuStep, "Step " + (k + 1) + " / 4 : " + k_EcuSteps[k]); _ecuStep.color = cWhite;
                    _ecuBarFill.color = cCyan; _ecuPercent.color = cWhite;
                    break;
                case EcuState.Done:
                    _ecuIcon.color = cGreen;
                    SetT(_ecuStatus, "Update Complete"); _ecuStatus.color = cGreen;
                    _ecuStepIcon.sprite = Spr("status_ok"); _ecuStepIcon.color = Color.white;
                    SetT(_ecuStep, "Software " + toVersion + " installed successfully"); _ecuStep.color = cWhite;
                    _ecuBarFill.color = cGreen; _ecuPercent.color = cGreen;
                    break;
                case EcuState.Failed:
                    _ecuIcon.color = cRed;
                    SetT(_ecuStatus, "Update Failed"); _ecuStatus.color = cRed;
                    _ecuStepIcon.sprite = Spr("status_fault"); _ecuStepIcon.color = Color.white;
                    SetT(_ecuStep, _ecuFailReason + " - press ECU Update to retry"); _ecuStep.color = cDim;
                    _ecuBarFill.color = cRed; _ecuPercent.color = cRed;
                    break;
            }
        }

        void RefreshRightPanel()
        {
            bool conn = ObdConnected;
            if (_rightMode == RightMode.Live || _diagShown < 0 && ActiveTab != Tab.Diagnostics)
            {
                _rpIcon.sprite = Spr("icon_chart");
                SetT(_rpTitle, "Live Data");
                if (conn) { SetT(_rpBadge, "LIVE"); _rpBadge.color = Mathf.Repeat(Time.time, 1.2f) < 0.8f ? cGreen : new Color(cGreen.r, cGreen.g, cGreen.b, 0.35f); }
                else { SetT(_rpBadge, ObdActive ? "NO LINK" : "OFFLINE"); _rpBadge.color = cAmber; }

                bool airbagFault = false;
                int ab = FindSystem("airbag");
                if (ab >= 0 && RowStatus(ab) == DiagStatus.Fault) airbagFault = true;
                int br = FindSystem("brakes");
                bool brakeFault = br >= 0 && RowStatus(br) == DiagStatus.Fault;

                string[] names = { "Engine RPM", "Coolant Temp", "Vehicle Speed", "Brake Pressure", "Airbag (SRS)" };
                string[] icons = { "icon_rpm", "icon_temp", "icon_speed", "icon_brakes", "icon_airbag" };
                string[] vals = conn
                    ? new[]
                    {
                        Mathf.RoundToInt(_rpm).ToString("N0", CultureInfo.InvariantCulture) + " rpm",
                        Mathf.RoundToInt(_coolant) + " \u00B0C",
                        Mathf.RoundToInt(Mathf.Max(0, _speed)) + " km/h",
                        brakeFault ? "Fault" : _brake.ToString("0.0", CultureInfo.InvariantCulture) + " bar",
                        airbagFault ? "Fault" : "Ready",
                    }
                    : new[] { "--", "--", "--", "--", "--" };
                for (int i = 0; i < Rows; i++)
                {
                    SetRow(i, true, icons[i], names[i], vals[i], null, false);
                    _rpRowName[i].color = cWhite;
                    Color vc = cWhite;
                    if (conn && i == 4) vc = airbagFault ? cRed : cGreen;
                    if (conn && i == 3 && brakeFault) vc = cRed;
                    if (!conn) vc = cDim;
                    _rpRowValue[i].color = vc;
                }
                return;
            }

            // ---- diagnostics mode ----
            _rpIcon.sprite = Spr("icon_tab_diagnostics");
            if (_diagShown < 0)
            {
                SetT(_rpTitle, "Diagnostics");
                SetT(_rpBadge, conn ? "READY" : "NO OBD"); _rpBadge.color = conn ? cCyan : cAmber;
                string[] lines = conn
                    ? new[] { "Select a system on the", "Vehicle Status panel", "to run a check.", "", "" }
                    : new[] { "1. Grab the OBD scanner", "2. Bring it to the car", "3. Select a system", "", "" };
                for (int i = 0; i < Rows; i++) { SetRow(i, false, null, lines[i], "", null, false); _rpRowName[i].color = cDim; }
                return;
            }

            var sys = systems[_diagShown];
            SetT(_rpTitle, ShortName(_diagShown) + " Check");
            bool busy = _diagBusy == _diagShown;
            bool known = !busy && _diagShown < _scanned.Length && _scanned[_diagShown] && conn;
            if (busy) { SetT(_rpBadge, "CHECKING"); _rpBadge.color = cCyan; }
            else if (known)
            {
                var w = sys.Worst;
                SetT(_rpBadge, w == DiagStatus.OK ? "PASSED" : w == DiagStatus.Warning ? "WARNING" : "FAULT");
                _rpBadge.color = w == DiagStatus.OK ? cGreen : w == DiagStatus.Warning ? cAmber : cRed;
            }
            else { SetT(_rpBadge, conn ? "NOT CHECKED" : "NO OBD"); _rpBadge.color = cAmber; }

            for (int i = 0; i < Rows; i++)
            {
                if (i >= sys.items.Count || sys.items[i] == null) { SetRow(i, false, null, "", "", null, false); continue; }
                var it = sys.items[i];
                if (busy)
                {
                    if (i < _diagRevealed) { SetRow(i, false, null, it.name, it.value, it.status, true); _rpRowValue[i].color = StatusColor(it.status); }
                    else if (i == _diagRevealed) { SetRow(i, false, null, it.name, "Checking...", null, true); _rpRowStatus[i].sprite = Spr("spinner"); _rpRowStatus[i].color = cCyan; _rpRowValue[i].color = cCyan; }
                    else { SetRow(i, false, null, it.name, "", null, false); _rpRowValue[i].color = cDim; }
                }
                else if (known) { SetRow(i, false, null, it.name, it.value, it.status, true); _rpRowValue[i].color = StatusColor(it.status); }
                else { SetRow(i, false, null, it.name, "--", null, true); _rpRowValue[i].color = cDim; }
                _rpRowName[i].color = cWhite;
            }
        }

        static Color StatusColor(DiagStatus s) => s == DiagStatus.OK ? cGreen : s == DiagStatus.Warning ? cAmber : cRed;

        void SetRow(int i, bool withIcon, string icon, string name, string value, DiagStatus? status, bool showStatus)
        {
            float y = RpRowY(i);
            _rpRowIcon[i].enabled = withIcon && icon != null;
            if (_rpRowIcon[i].enabled) { _rpRowIcon[i].sprite = Spr(icon); _rpRowIcon[i].color = cCyan; }
            Place(_rpRowName[i].rectTransform, withIcon ? 1312 : 1266, y, withIcon ? 250 : 300, RpRowH);
            SetT(_rpRowName[i], name ?? "");
            Place(_rpRowValue[i].rectTransform, showStatus ? 1450 : 1480, y, showStatus ? 236 : 256, RpRowH);
            SetT(_rpRowValue[i], value ?? "");
            _rpRowStatus[i].enabled = showStatus;
            if (showStatus) SetStatusIcon(_rpRowStatus[i], status);
            _rpRowLine[i].enabled = i < Rows - 1 && !string.IsNullOrEmpty(name) && withIcon | showStatus;
        }

        void RefreshDtc()
        {
            var lines = new List<string>();
            bool conn = ObdConnected;
            if (conn)
                for (int s = 0; s < systems.Count; s++)
                {
                    if (s >= _scanned.Length || !_scanned[s]) continue;
                    foreach (var it in systems[s].items)
                    {
                        if (it == null || it.status == DiagStatus.OK) continue;
                        string code = string.IsNullOrEmpty(it.dtcCode) ? "U0000" : it.dtcCode;
                        string txt = string.IsNullOrEmpty(it.dtcText) ? ShortName(s) + ": " + it.name : it.dtcText;
                        string hex = it.status == DiagStatus.Fault ? "#FF4D4D" : "#FFAB26";
                        lines.Add("<color=" + hex + "><b>" + code + "</b></color>  " + txt);
                    }
                }

            SetT(_dtcTitle, "Active Fault Codes (" + (conn ? lines.Count.ToString() : "-") + ")");
            if (!conn)
            {
                _dtcIcon.sprite = Spr("ring_warning"); _dtcIcon.color = cDim;
                _dtcOkIcon.enabled = false;
                Place(_dtcText.rectTransform, 50, 748, 640, 66);
                _dtcText.alignment = TextAlignmentOptions.Center;
                SetT(_dtcText, "Connect the OBD scanner to read fault codes"); _dtcText.color = cDim;
            }
            else if (lines.Count == 0)
            {
                _dtcIcon.sprite = Spr("ring_check"); _dtcIcon.color = cGreen;
                _dtcOkIcon.enabled = true;
                Place(_dtcText.rectTransform, 296, 748, 380, 66);
                _dtcText.alignment = TextAlignmentOptions.MidlineLeft;
                SetT(_dtcText, "No DTCs Found"); _dtcText.color = cWhite;
            }
            else
            {
                _dtcIcon.sprite = Spr("ring_warning"); _dtcIcon.color = cRed;
                _dtcOkIcon.enabled = false;
                Place(_dtcText.rectTransform, 60, 744, 630, 74);
                _dtcText.alignment = TextAlignmentOptions.MidlineLeft;
                if (lines.Count > 2) lines[1] = lines[1] + "   (+" + (lines.Count - 2) + " more)";
                SetT(_dtcText, lines.Count == 1 ? lines[0] : lines[0] + "\n" + lines[1]);
                _dtcText.color = cWhite;
            }
        }

        // ================================================================== build

        const float RpRowTop = 560f, RpRowH = 51f;
        static float RpRowY(int i) => RpRowTop + i * RpRowH;
        const float VsRowTop = 366f, VsRowH = 66f;

        bool _preview;

        void Build(bool preview)
        {
            _preview = preview;
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                var c = transform.GetChild(i);
                if (c.name.StartsWith("DisplayCanvas"))
                {
                    if (Application.isPlaying) Destroy(c.gameObject); else DestroyImmediate(c.gameObject);
                }
            }

            var go = new GameObject(preview ? "DisplayCanvas_Preview" : "DisplayCanvas", typeof(RectTransform), typeof(Canvas));
            go.layer = gameObject.layer;
            _root = (RectTransform)go.transform;
            _root.SetParent(transform, false);
            _root.sizeDelta = new Vector2(W, H);
            _root.pivot = new Vector2(0.5f, 0.5f);
            ApplyPlacement();
            var ls = transform.lossyScale;
            if (!preview && (Mathf.Abs(ls.x - ls.y) > 0.001f || Mathf.Abs(ls.y - ls.z) > 0.001f))
                Debug.LogWarning("[LabDisplay] '" + name + "' has non-uniform scale " + ls +
                                 ". Put LabDisplay on an object with scale (1,1,1) or the screen will be stretched.", this);
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;

            // background
            var bgGo = new GameObject("Background", typeof(RectTransform), typeof(URawImage));
            var bgRt = (RectTransform)bgGo.transform;
            bgRt.SetParent(_root, false);
            bgRt.anchorMin = Vector2.zero; bgRt.anchorMax = Vector2.one; bgRt.offsetMin = bgRt.offsetMax = Vector2.zero;
            var raw = bgGo.GetComponent<URawImage>();
            raw.texture = Resources.Load<Texture2D>("LabDisplay/display_background");
            if (raw.texture != null) { raw.texture.mipMapBias = textureSharpness; raw.texture.anisoLevel = 8; }
            raw.raycastTarget = false;
            if (raw.texture == null) Debug.LogError("[LabDisplay] Resources/LabDisplay/display_background.png not found.");

            float depthPx = buttonDepth / Mathf.Max(0.0001f, displayWidth / W) / Mathf.Max(0.0001f, transform.lossyScale.z);

            // ---- tabs ----
            for (int i = 0; i < 5; i++)
            {
                float x = k_TabX[i], y = 22, w = 212, h = 108;
                _tabFill[i] = Img("Tab_" + k_TabNames[i], x, y, w, h, "rr_fill", cTabIdle, true);
                _tabLine[i] = Img("TabLine", x, y, w, h, "rr_outline", cTabLine, true);
                _tabIcon[i] = Img("TabIcon", x + 81, y + 12, 50, 50, k_TabIcons[i], Color.white);
                _tabLabel[i] = Txt("TabLabel", x, y + 64, w, 38, 28, cWhite, TextAlignmentOptions.Center);
                SetT(_tabLabel[i], k_TabNames[i]);
                int idx = i;
                Hotspot("Btn_" + k_TabNames[i].Replace(" ", ""), x, y, w, h, depthPx, () => PressTab(idx));
            }
            _clock = Txt("Clock", 1596, 24, 172, 60, 52, Color.white, TextAlignmentOptions.Center, true);
            _date = Txt("Date", 1596, 86, 172, 34, 24, new Color(0.75f, 0.83f, 0.92f), TextAlignmentOptions.Center);

            // ---- vehicle status ----
            _bannerBg = Img("BannerBg", 752, 270, 440, 84, "rr_fill", new Color(0.18f, 0.88f, 0.3f, 0.1f), true);
            _bannerIcon = Img("BannerIcon", 772, 282, 60, 60, "ring_check", cGreen);
            _bannerText = Txt("BannerText", 848, 270, 338, 84, 34, cGreen, TextAlignmentOptions.MidlineLeft, true);
            Line(752, VsRowTop - 4, 440, 0.10f);
            for (int i = 0; i < Rows; i++)
            {
                float y = VsRowTop + i * VsRowH;
                _rowSel[i] = Img("RowSel" + i, 752, y + 2, 440, VsRowH - 4, "rr_fill", new Color(0, 0.75f, 1f, 0), true);
                _rowIcon[i] = Img("RowIcon" + i, 774, y + 9, 48, 48, "icon_engine", Color.white);
                _rowLabel[i] = Txt("RowLabel" + i, 846, y, 270, VsRowH, 28, cWhite, TextAlignmentOptions.MidlineLeft);
                _rowStatus[i] = Img("RowStatus" + i, 1140, y + 13, 40, 40, "status_unknown", Color.white);
                Line(752, y + VsRowH - 1, 440, 0.08f);
                int r = i;
                Hotspot("Btn_Row" + i, 752, y, 440, VsRowH, depthPx, () => PressRow(r));
            }
            _diagHint = Txt("DiagHint", 752, 700, 440, 40, 22, cCyan, TextAlignmentOptions.Center);
            _diagHint.fontStyle = FontStyles.Italic;
            _obdIcon = Img("ObdIcon", 768, 757, 30, 30, "status_unknown", Color.white);
            _obdText = Txt("ObdText", 810, 744, 380, 56, 23, cDim, TextAlignmentOptions.MidlineLeft);

            // ---- ECU update ----
            _ecuIcon = Img("EcuIcon", 1262, 280, 40, 40, "icon_chip", cWhite);
            _ecuStatus = Txt("EcuStatus", 1316, 272, 424, 56, 27, cWhite, TextAlignmentOptions.MidlineLeft);
            _ecuBarBg = Img("EcuBarBg", 1264, 338, 396, 30, "rr_pill", new Color(0.05f, 0.2f, 0.35f, 1f), true);
            _ecuBarFill = Img("EcuBarFill", 1264, 338, 0, 30, "rr_pill", cCyan, true);
            _ecuPercent = Txt("EcuPercent", 1664, 328, 80, 50, 32, cWhite, TextAlignmentOptions.MidlineRight, true);
            _ecuStepIcon = Img("EcuStepIcon", 1266, 392, 30, 30, "ring", cCyan);
            _ecuStep = Txt("EcuStep", 1310, 384, 430, 46, 24, cDim, TextAlignmentOptions.MidlineLeft);

            // ---- right panel (Live Data / Diagnostics) ----
            _rpIcon = Img("RpIcon", 1262, 496, 46, 46, "icon_chart", Color.white);
            _rpTitle = Txt("RpTitle", 1322, 488, 300, 62, 34, Color.white, TextAlignmentOptions.MidlineLeft, true);
            _rpBadge = Txt("RpBadge", 1560, 488, 180, 62, 22, cGreen, TextAlignmentOptions.MidlineRight, true);
            Line(1252, 552, 488, 0.12f);
            for (int i = 0; i < Rows; i++)
            {
                float y = RpRowY(i);
                _rpRowIcon[i] = Img("RpRowIcon" + i, 1262, y + 8, 36, 36, "icon_rpm", cCyan);
                _rpRowName[i] = Txt("RpRowName" + i, 1312, y, 250, RpRowH, 26, cWhite, TextAlignmentOptions.MidlineLeft);
                _rpRowValue[i] = Txt("RpRowValue" + i, 1480, y, 256, RpRowH, 28, cWhite, TextAlignmentOptions.MidlineRight, true);
                _rpRowStatus[i] = Img("RpRowStatus" + i, 1702, y + 10, 32, 32, "status_ok", Color.white);
                _rpRowLine[i] = Line(1252, y + RpRowH - 1, 488, 0.06f);
            }

            // ---- active fault codes ----
            _dtcIcon = Img("DtcIcon", 52, 676, 52, 52, "ring_check", cGreen);
            _dtcTitle = Txt("DtcTitle", 118, 668, 560, 66, 32, Color.white, TextAlignmentOptions.MidlineLeft, true);
            Line(40, 740, 656, 0.10f);
            _dtcOkIcon = Img("DtcOkIcon", 250, 762, 38, 38, "status_ok", Color.white);
            _dtcText = Txt("DtcText", 296, 748, 380, 66, 26, cWhite, TextAlignmentOptions.MidlineLeft);
        }

        // ---------- build helpers (x, y = top-left in design-image pixels) ----------

        static void Place(RectTransform rt, float x, float y, float w, float h)
        {
            var a = new Vector2(0f, 1f);
            var pos = new Vector2(x, -y);
            var size = new Vector2(w, h);
            if (rt.anchorMin != a) rt.anchorMin = a;
            if (rt.anchorMax != a) rt.anchorMax = a;
            if (rt.pivot != a) rt.pivot = a;
            if (rt.anchoredPosition != pos) rt.anchoredPosition = pos;
            if (rt.sizeDelta != size) rt.sizeDelta = size;
        }

        RectTransform NewRect(string name, float x, float y, float w, float h, params Type[] comps)
        {
            var go = new GameObject(name, comps);
            go.layer = gameObject.layer;
            var rt = go.GetComponent<RectTransform>();
            if (rt == null) rt = go.AddComponent<RectTransform>();
            rt.SetParent(_root, false);
            Place(rt, x, y, w, h);
            return rt;
        }

        UImage Img(string name, float x, float y, float w, float h, string sprite, Color color, bool sliced = false)
        {
            var rt = NewRect(name, x, y, w, h, typeof(RectTransform), typeof(CanvasRenderer), typeof(UImage));
            var img = rt.GetComponent<UImage>();
            img.sprite = Spr(sprite);
            img.color = color;
            img.raycastTarget = false;
            img.type = sliced ? UImage.Type.Sliced : UImage.Type.Simple;
            img.preserveAspect = !sliced;
            // spinning images rotate around their centre
            if (!sliced)
            {
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.anchoredPosition = new Vector2(x + w * 0.5f, -(y + h * 0.5f));
            }
            return img;
        }

        UImage Line(float x, float y, float w, float alpha)
        {
            var rt = NewRect("Line", x, y, w, 2, typeof(RectTransform), typeof(CanvasRenderer), typeof(UImage));
            var img = rt.GetComponent<UImage>();
            img.color = new Color(0.55f, 0.8f, 1f, alpha);
            img.raycastTarget = false;
            return img;
        }

        TextMeshProUGUI Txt(string name, float x, float y, float w, float h, float size, Color color, TextAlignmentOptions align, bool bold = false)
        {
            var rt = NewRect(name, x, y, w, h, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            var t = rt.GetComponent<TextMeshProUGUI>();
            if (font != null) t.font = font;
            t.enableAutoSizing = true;
            t.fontSizeMax = size * textScale;
            t.fontSizeMin = size * 0.7f;
            t.fontSize = size * textScale;
            t.extraPadding = true;
            t.color = color;
            t.alignment = align;
            t.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
            t.overflowMode = TextOverflowModes.Ellipsis;
            t.richText = true;
            t.raycastTarget = false;
            t.margin = Vector4.zero;
            return t;
        }

        void Hotspot(string name, float x, float y, float w, float h, float depthPx, UnityAction onPress)
        {
            if (_preview) return;
            var rt = NewRect(name, x, y, w, h, typeof(RectTransform));
            var hover = Img(name + "_Hover", x, y, w, h, "rr_fill", new Color(0.6f, 0.9f, 1f, 0f), true);
            var btn = rt.gameObject.AddComponent<LabDisplayButton>();
            btn.hoverGraphic = hover;
            btn.Setup(w, h, depthPx, addXRSimpleInteractables);
            btn.onPressed.AddListener(onPress);
        }

        Sprite Spr(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (_sprites.TryGetValue(name, out var s)) return s;
            var tex = Resources.Load<Texture2D>("LabDisplay/" + name);
            if (tex == null)
            {
                Debug.LogWarning("[LabDisplay] Missing sprite Resources/LabDisplay/" + name + ".png");
                _sprites[name] = null;
                return null;
            }
            tex.mipMapBias = textureSharpness;
            float b = name.StartsWith("rr_") ? tex.width * 0.375f : 0f; // 9-slice border for rounded rects
            s = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f, 0,
                              SpriteMeshType.FullRect, new Vector4(b, b, b, b));
            s.name = name;
            if (!Application.isPlaying) s.hideFlags = HideFlags.DontSave;
            _sprites[name] = s;
            return s;
        }

        // ================================================================== defaults

        void FillDefaultSystems()
        {
            systems = new List<DiagSystem>
            {
                new DiagSystem { id = "engine", displayName = "Engine (ECM)", icon = "engine", items = new List<DiagItem>
                {
                    // names match the DisplayItem column of Engine/Scripts/SensorFaults.csv
                    new DiagItem("Air Flow (MAF)", "OK - 4.1 g/s"),
                    new DiagItem("Manifold Pressure (MAP)", "OK - 34 kPa"),
                    new DiagItem("Heat Status (Coolant)", "OK - 88 \u00B0C"),
                    new DiagItem("Throttle Position (TPS)", "OK - 14 %"),
                    new DiagItem("Oil Pressure", "3.2 bar"),
                }},
                new DiagSystem { id = "transmission", displayName = "Transmission (TCM)", icon = "transmission", items = new List<DiagItem>
                {
                    new DiagItem("Fluid Temperature", "72 \u00B0C"),
                    new DiagItem("Gear Shift Response", "Normal"),
                    new DiagItem("Shift Solenoids", "OK"),
                }},
                new DiagSystem { id = "brakes", displayName = "Brakes (ABS/ESC)", icon = "brakes", items = new List<DiagItem>
                {
                    new DiagItem("Brake Fluid Level", "OK"),
                    new DiagItem("Brake Pad Wear", "Front 8 mm"),
                    new DiagItem("ABS Wheel Sensors", "4 / 4 OK"),
                    new DiagItem("ESC Module", "OK"),
                }},
                new DiagSystem { id = "airbag", displayName = "Airbag (SRS)", icon = "airbag", items = new List<DiagItem>
                {
                    new DiagItem("Airbag Status", "Ready"),
                    new DiagItem("Driver Airbag Circuit", "OK"),
                    new DiagItem("Passenger Airbag Circuit", "OK"),
                    new DiagItem("Crash Sensors", "4 / 4 OK"),
                    new DiagItem("Seatbelt Pretensioners", "OK"),
                }},
                new DiagSystem { id = "bcm", displayName = "Body Control (BCM)", icon = "bcm", items = new List<DiagItem>
                {
                    new DiagItem("Battery Voltage", "12.6 V"),
                    new DiagItem("Exterior Lighting", "OK"),
                    new DiagItem("Door Locks", "OK"),
                }},
            };
        }
    }
}
