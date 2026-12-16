using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

public class EngineSensorManager : MonoBehaviour
{
    [System.Serializable]
    public class SensorPort
    {
        public string sensorName;           // e.g., "Battery Pack", "Sensor 1", "Sensor 2"
        public string obdFaultCode;         // e.g., "P0562", "P0113", "P0102"
        public XRSocketInteractor socket;
        [HideInInspector] public bool isConnected;
    }

    [Header("Engine Slots (Assign All 3)")]
    public List<SensorPort> sensorPorts = new List<SensorPort>();

    [Header("Optional Events (For OBD-II / Virtual Assistant)")]
    public UnityEvent onAllSensorsConnected;
    public UnityEvent<string> onFaultTriggered;
    public UnityEvent<string> onFaultCleared;

    void Start()
    {
        foreach (var port in sensorPorts)
        {
            if (port.socket != null)
            {
                port.isConnected = port.socket.hasSelection;
            }
        }
    }

    void OnEnable()
    {
        foreach (var port in sensorPorts)
        {
            if (port.socket == null) continue;
            port.socket.selectEntered.AddListener(_ => OnSensorPlugged(port));
            port.socket.selectExited.AddListener(_ => OnSensorUnplugged(port));
        }
    }

    void OnDisable()
    {
        foreach (var port in sensorPorts)
        {
            if (port.socket == null) continue;
            port.socket.selectEntered.RemoveAllListeners();
            port.socket.selectExited.RemoveAllListeners();
        }
    }

    private void OnSensorPlugged(SensorPort port)
    {
        port.isConnected = true;
        Debug.Log($"[ENGINE] {port.sensorName} CONNECTED! Fault {port.obdFaultCode} resolved.");
        onFaultCleared?.Invoke(port.obdFaultCode);
        CheckAllSensors();
    }

    private void OnSensorUnplugged(SensorPort port)
    {
        port.isConnected = false;
        Debug.LogWarning($"[ENGINE] {port.sensorName} DISCONNECTED! Triggering OBD Code: {port.obdFaultCode}");
        onFaultTriggered?.Invoke(port.obdFaultCode);
    }

    private void CheckAllSensors()
    {
        foreach (var port in sensorPorts)
        {
            if (!port.isConnected) return;
        }
        Debug.Log("[ENGINE] All 3 components connected — Engine ready!");
        onAllSensorsConnected?.Invoke();
    }
}