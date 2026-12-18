# S_AUTO_LAB wall display (functional)

Copy the whole `LabDisplay` folder into your Unity project, e.g. `Assets/Osama/LabDisplay/`.
Keep the folder names `Runtime`, `Editor`, `Resources/LabDisplay` exactly as they are.
TextMeshPro must be imported (Window > TextMeshPro > Import TMP Essential Resources).

## 1. The display
1. Create an empty GameObject `WallDisplay` where the screen should be on the wall.
   - Its **blue Z arrow must point INTO the wall** (away from the viewer).
2. Add the component **LabDisplay**. At Play it builds the whole screen as a child canvas
   (1.774 m x 0.887 m by default, change `Display Width`).
3. If you already have a quad/plane showing the old image there, disable it.
4. The scene needs an **XR Interaction Manager** (your XR Origin setup normally has one).

Buttons (XR Simple Interactable, added automatically):
- Tabs: Overview, Diagnostics, Live Data, **ECU Update** (starts the 20 s update), Training.
- The 5 rows of **Vehicle Status** (Engine, Transmission, Brakes, Airbag, BCM) run a check of that system.
Point the ray and press trigger, or poke them.

### Axes (if the screen is rotated, mirrored or faces the wall)
Select the WallDisplay object. While editing, the Scene view shows a preview of the screen plus a gizmo:
**green arrow = front (toward the viewer)**, **yellow edge = top**, **red line = left side**.
Change these on LabDisplay until the preview looks right:
- `Screen Front`: which local axis of the object points out of the screen toward you (default -Z).
- `Screen Up`: which local axis is the top of the screen (default +Y).
- `Mirror Horizontally`: tick if the text reads backwards.
- `Position Offset` (metres) / `Rotation Offset` (degrees: X tilt, Y turn, Z roll): fine adjustment.
Typical cases: a Quad/plane mesh you already placed -> Front -Z, Up +Y. A Unity Plane -> Front +Y, Up +Z (or -Z).
A monitor model from another tool -> often Front +X or -X, Up +Y. Keep the object's scale (1,1,1).
You can also change these in Play mode and see the result live.

## 2. The OBD scanner
1. On your OBD object (it already has XR Grab Interactable + Rigidbody + Box Collider) add **OBDDevice**.
2. Car area: create an empty child of the car (e.g. at the OBD port under the dashboard / driver door),
   add a **Box Collider**, tick **Is Trigger**, size it around the area. Drag it into `Car Area`.
   `Connect Distance` = how close (metres) the OBD must come to that box (0.25 default).
3. Optional: drag a small LED mesh into `Led Renderer` (grey = off, amber = active, green = connected).
4. Drag the OBD into `LabDisplay > Obd` (if empty, it finds it automatically).

Behaviour:
- Grabbed (by you or by the AI avatar) -> **active**.
- Active and next to the car -> **connected**: live data (Engine RPM, Coolant, Speed, Brake pressure, Airbag)
  starts updating, statuses and fault codes appear.
- Diagnostics need the OBD connected (`Require Obd For Diagnostics`).
  The ECU update runs without it unless you tick `Require Obd For Ecu Update`.

## 3. Diagnostics results
`LabDisplay > Systems` lists every system and its result rows (name, value, status, DTC code).
Engine: oil status, oil pressure, heat status... all OK by default. Airbag: airbag status, circuits, sensors...
Change any row to **Warning** or **Fault** (and give it a DTC code like `P0520`) to create a training fault:
the row turns amber/red, the banner shows the fault count, and the code appears in *Active Fault Codes*.

## AI voice control
Add **LabDisplayAIActions** to the same object as LabDisplay. The AI instructor can then:
- `run_diagnostic` (engine, transmission, brakes, airbag, bcm), e.g. "check the airbag"
- `ecu_update`, e.g. "start the software update"
- `display_tab`, e.g. "show the live data"
The AI also receives the current display state (OBD status, live values, check results, update progress)
with every question, so it can answer "what is the engine oil status?" from the display.
Requires the updated avatar scripts: `AvatarActionProviders.cs` (new), `AvatarCommandDispatcher.cs`, `AvatarAIBridge.cs`.

## Script API (for the AI or other scripts)
```csharp
display.StartEcuUpdate();
display.RunDiagnostic("engine");    // or "airbag", "brakes", "transmission", "bcm"
display.ShowTab(LabDisplay.Tab.LiveData);
display.SetItemStatus("engine", "Oil Pressure", DiagStatus.Fault, "0.4 bar", "P0520", "Oil pressure sensor low");
```
Events: `onTabPressed`, `onEcuUpdateStarted`, `onEcuUpdateFinished`, `onDiagnosticFinished`.
Right-click the component header > `Test/...` to try things in Play mode without a headset.
