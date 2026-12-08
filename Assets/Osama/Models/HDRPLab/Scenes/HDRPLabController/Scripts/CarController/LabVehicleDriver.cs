using UnityEngine;

namespace Lab.Vehicle
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(LabVehicleController))]
    public sealed class LabVehicleDriver : MonoBehaviour
    {
        private LabVehicleController controller;
        private void Awake() => controller = GetComponent<LabVehicleController>();
        private void Update()
        {
            Vector2 drive = LabVehicleInput.Drive;
            float throttle = Mathf.Max(0f, drive.y);
            float brake = Mathf.Max(0f, -drive.y);
            controller.SetInput(drive.x, throttle, brake, LabVehicleInput.Handbrake ? 1f : 0f);
        }
    }
}
