using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactors;   // XRI 3.x. For XRI 2.x delete this line.

/// <summary>
/// Put this on each Socket_* object (next to its XRSocketInteractor).
/// Logs when its sensor is plugged in or pulled out.
/// </summary>
[RequireComponent(typeof(XRSocketInteractor))]
public class SensorSocket : MonoBehaviour
{
    [Tooltip("Drag the sensor object that belongs in this socket, e.g. Sensor_MAF")]
    [SerializeField] private GameObject expectedSensor;

    [Tooltip("Display name, e.g. MAF, MAP, ECT, TPS")]
    [SerializeField] private string sensorName = "MAF";

    [Tooltip("Fault code logged when the sensor is disconnected")]
    [SerializeField] private string faultCode = "P0102";

    [Tooltip("Fault description, e.g. Mass Air Flow Sensor Circuit Low")]
    [SerializeField] private string description = "Mass or Volume Air Flow Sensor \"A\" Circuit Low";

    [Tooltip("Dashboard row this fault belongs to, e.g. Engine (ECM) or Brakes (ABS/ESC)")]
    [SerializeField] private string displayModule = "Engine (ECM)";

    [Tooltip("Check item on the wall display for this sensor, e.g. Air Flow (MAF), Oil Pressure")]
    [SerializeField] private string displayItem = "Air Flow (MAF)";

    [Header("Wall display")]
    [Tooltip("LabDisplay on the wall. Empty = found automatically.")]
    [SerializeField] private AutoLab.LabDisplay display;

    [Tooltip("Value shown on the display while the sensor is unplugged")]
    [SerializeField] private string faultValue = "Disconnected";

    [Header("Optional: load from CSV")]
    [Tooltip("CSV columns: Sensor,UnityObject,FaultCode,Description,Module,DisplayItem. The row whose UnityObject matches " +
             "the Expected Sensor's object name (or whose Sensor matches Sensor Name) fills the fields at start.")]
    [SerializeField] private TextAsset faultTable;

    public bool IsConnected { get; private set; }
    public GameObject ExpectedSensor => expectedSensor;
    public string SensorName => sensorName;
    public string FaultCode => faultCode;
    public string Description => description;
    public string DisplayModule => displayModule;
    public string DisplayItem => displayItem;

    private XRSocketInteractor socket;
    private string okValue;          // the item's normal value on the display, restored on reconnect

    private void Awake()
    {
        socket = GetComponent<XRSocketInteractor>();

        if (expectedSensor == null)
            Debug.LogError($"[Engine] {name}: no sensor assigned in 'Expected Sensor'", this);

        if (faultTable != null)
            LoadFromCsv();

        if (display == null)
#if UNITY_2023_1_OR_NEWER
            display = FindFirstObjectByType<AutoLab.LabDisplay>();
#else
            display = FindObjectOfType<AutoLab.LabDisplay>();
#endif
        if (display == null)
            Debug.LogWarning($"[Engine] {name}: no LabDisplay in the scene, sensor faults will not reach the display", this);
    }

    private System.Collections.IEnumerator Start()
    {
        // Wait one frame so a sensor that starts plugged in (Starting Selected Interactable) is already selected
        yield return null;
        IsConnected = false;
        foreach (var it in socket.interactablesSelected)
            if (it != null && IsExpected(it.transform)) { IsConnected = true; break; }
        PushToDisplay();
    }

    private void LoadFromCsv()
    {
        // Columns: 0 Sensor, 1 UnityObject, 2 FaultCode, 3 Description, 4 Module
        string objectName = expectedSensor != null ? expectedSensor.name.Trim() : "";
        string[] lines = faultTable.text.Split('\n');
        System.Collections.Generic.List<string> bySensorName = null;

        for (int i = 1; i < lines.Length; i++)          // line 0 = header
        {
            string line = lines[i].TrimEnd('\r');
            if (string.IsNullOrWhiteSpace(line)) continue;

            var cols = ParseCsvLine(line);
            if (cols.Count < 5) continue;

            // 1st choice: match the Unity object name
            if (objectName.Length > 0 &&
                string.Equals(cols[1].Trim(), objectName, System.StringComparison.OrdinalIgnoreCase))
            {
                Apply(cols);
                return;
            }
            // fallback: match the Sensor column against Sensor Name
            if (bySensorName == null &&
                string.Equals(cols[0].Trim(), sensorName.Trim(), System.StringComparison.OrdinalIgnoreCase))
                bySensorName = cols;
        }

        if (bySensorName != null) { Apply(bySensorName); return; }

        Debug.LogWarning($"[Engine] {name}: '{objectName}' / '{sensorName}' not found in {faultTable.name}, using inspector values", this);
    }

    private void Apply(System.Collections.Generic.List<string> cols)
    {
        sensorName    = cols[0].Trim();
        faultCode     = cols[2].Trim();
        description   = cols[3].Trim();
        displayModule = cols[4].Trim();
        if (cols.Count > 5 && cols[5].Trim().Length > 0)
            displayItem = cols[5].Trim();
    }

    // Handles quoted fields and "" inside quotes, e.g. "Sensor ""A"" Circuit Low"
    private static System.Collections.Generic.List<string> ParseCsvLine(string line)
    {
        var result = new System.Collections.Generic.List<string>();
        var sb = new System.Text.StringBuilder();
        bool inQuotes = false;

        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (inQuotes)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                else if (c == '"') inQuotes = false;
                else sb.Append(c);
            }
            else if (c == '"') inQuotes = true;
            else if (c == ',') { result.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        result.Add(sb.ToString());
        return result;
    }

    private void OnEnable()
    {
        socket.selectEntered.AddListener(OnSensorInserted);
        socket.selectExited.AddListener(OnSensorRemoved);
    }

    private void OnDisable()
    {
        socket.selectEntered.RemoveListener(OnSensorInserted);
        socket.selectExited.RemoveListener(OnSensorRemoved);
    }

    private bool IsExpected(Transform part) =>
        expectedSensor != null && part.gameObject == expectedSensor;

    private void OnSensorInserted(SelectEnterEventArgs args)
    {
        Transform inserted = args.interactableObject.transform;
        if (!IsExpected(inserted))
        {
            Debug.LogWarning($"[Engine] Wrong part in {sensorName} socket: {inserted.name}", this);
            return;
        }

        IsConnected = true;
        Debug.Log($"[Engine] {sensorName} sensor CONNECTED", this);
        PushToDisplay();
    }

    private void OnSensorRemoved(SelectExitEventArgs args)
    {
        if (!IsExpected(args.interactableObject.transform)) return;

        IsConnected = false;
        Debug.Log($"[Engine] {sensorName} sensor DISCONNECTED -> {displayModule}: {faultCode} - {description}", this);
        PushToDisplay();
    }

    /// <summary>Sends this sensor's state to the wall display: OK when connected, Fault + DTC when unplugged.</summary>
    private void PushToDisplay()
    {
        if (display == null) return;

        if (okValue == null) okValue = CurrentDisplayValue() ?? "OK";

        bool found = IsConnected
            ? display.SetItemStatus(displayModule, displayItem, AutoLab.DiagStatus.OK, okValue)
            : display.SetItemStatus(displayModule, displayItem, AutoLab.DiagStatus.Fault, faultValue, faultCode, description);

        if (!found)
            Debug.LogWarning($"[Engine] {name}: display has no item '{displayItem}' in '{displayModule}'. " +
                             "Add it to LabDisplay > Systems (or right-click LabDisplay > Reset Default Diagnostic Systems).", this);
    }

    /// <summary>Reads the item's current value from the display (same matching as LabDisplay.SetItemStatus).</summary>
    private string CurrentDisplayValue()
    {
        int s = display.FindSystem(displayModule);
        if (s < 0) return null;
        string key = Norm(displayItem);
        foreach (var it in display.systems[s].items)
            if (it != null && Norm(it.name).Contains(key)) return it.value;
        return null;
    }

    private static string Norm(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new System.Text.StringBuilder();
        foreach (var ch in s.ToLowerInvariant()) if (char.IsLetterOrDigit(ch)) sb.Append(ch);
        return sb.ToString();
    }
}
