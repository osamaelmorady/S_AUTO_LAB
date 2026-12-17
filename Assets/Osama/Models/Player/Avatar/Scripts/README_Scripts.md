# AI Instructor – Avatar Control Scripts (Unity 2021.3 LTS → Unity 6)

Drop the `AIInstructorAvatar` folder anywhere under `Assets/`. You don't need any packages apart from **AI Navigation** (only for baking the NavMesh) and, if you use it, the Input System for the demo.

## Setup (5 minutes)
1. Import `AI_Instructor.fbx` as **Humanoid** (see README_Unity.md) and drag it into the lab scene.
2. Get the clips. Idle is inside the FBX. From Mixamo, download *Walking* and *Running* with **In Place** ticked, plus *Getting Up* clips from the back and from the front (all "FBX for Unity", without skin). Set each clip's Rig to Humanoid, then tick *Loop Time* on Walk and Run.
3. Open **Tools ▸ AI Instructor ▸ Avatar Setup**, select the avatar, assign the clips, then click **1) Create Animator Controller** and **2) Add & wire avatar components**.
4. Add a `NavMeshSurface` to the lab floor and click **Bake**.
5. Press Play. Right-click the `AvatarCommandDispatcher` component and choose **Run Test JSON**. You can also add `Samples/AvatarDemoInput` for keyboard/mouse testing.

## Components
| Script | Role |
|---|---|
| `AvatarController` | **The C# API** your code calls (facade). |
| `AvatarCommandDispatcher` | **JSON API** for your AI/LLM layer and status reports. |
| `AvatarLocomotion` | NavMesh walk/run to a target, smooth turning, teleport, and Animator `Speed`/`Turn`. |
| `AvatarProceduralRig` | Per-frame layer: waist bend/side/twist, crouch with planted feet, shrug, head/neck/eye look-at, head offsets, two-bone arm IK. |
| `AvatarGestures` | Gestures: point, present, reach, wave, explain, think, shrug, nod, head shake/pose, bow, bend, crouch. Head and hands also move automatically while he talks. |
| `AvatarLipSync` | Real-time viseme lip-sync from the AudioSource (TTS clip or stream). |
| `AvatarBlink` | Random natural blinking. |
| `AvatarRagdoll` | Auto-built physics ragdoll: fall / collapse / get up with a smooth blend back to animation. |
| `AvatarGrab` | Pick up / hold / show / put down / drop objects (works with XR Grab Interactables). |
| `AvatarTargetRegistry` | Named targets (`"user"`, `"engine_bench"` …) so the AI never needs coordinates. |

Gestures run on three independent channels: **arms, head and body**. Starting a new gesture only interrupts the previous one on the same channel. So the avatar can, for example, walk, look at the user, point and bend all at once.

## C# API (AvatarController)
```csharp
avatar.WalkTo("engine_bench", onDone: r => Debug.Log(r));   // named target, stops in front & faces it
avatar.WalkTo(new Vector3(2,0,5), speed: 1.2f);
avatar.RunTo(pos);  avatar.Stop();  avatar.Teleport(pos, yaw: 90);
avatar.TurnTo(180);  avatar.TurnBy(-45);  avatar.TurnToward(pos);

avatar.LookAt("user");  avatar.LookAt(transform);  avatar.LookForward();
avatar.Nod(2);  avatar.ShakeHead();  avatar.HeadPose(yaw:10, pitch:-5, roll:8, duration:2);  avatar.ResetHead();

avatar.PointAt(partTransform, HandSide.Right, 3f);  avatar.Present(pos);  avatar.ReachTo(pos, HandSide.Left);
avatar.Wave();  avatar.Explain(5f);  avatar.Think();  avatar.Shrug();  avatar.ReleaseHands();

avatar.Bend(forward:30, side:0, twist:15, hold:2);  avatar.Crouch(0.6f, hold:3);  avatar.Bow();  avatar.ResetBody();
avatar.FallBackward(300);  avatar.Fall(hitDirection, 400, hitPoint);  avatar.Collapse();  avatar.GetUp();

avatar.PickUp("wrench");  avatar.ShowHeld(3f);  avatar.PutDown("workbench");  avatar.Drop();
avatar.Speak(ttsClip);  avatar.StopSpeaking();      // or play TTS on avatar.lipSync.source yourself
string state = avatar.GetStatusJson();
```
Every action takes an optional `Action<ActionResult> onDone` (Completed / Interrupted / Failed).
Units: metres and degrees. Yaw 0 = +Z, 90 = +X. Head pitch is positive when looking down. Side bend, twist and roll are positive to the right.

### Lip-sync with your TTS
- **Clip:** `avatar.Speak(clip)`.
- **Stream:** play it on `avatar.lipSync.source`, for example with `AudioClip.Create(..., stream: true, pcmReaderCallback)`. Analysis reads whatever that source outputs.
- **Audio outside Unity's AudioSource:** call `avatar.lipSync.SetExternalLevel(level01)` every frame.

Tune `intensity`, `attack`, `release` and `noiseFloor` in the inspector.

## JSON API (AvatarCommandDispatcher.Execute(json))
Accepted forms:
- a single object;
- an array (run in order);
- `{"sequential":false,"commands":[...]}` to run commands in parallel.

Each command reports back through `StatusJson` / `onStatus`:
`{"id":"c7","action":"walk_to","status":"started|done|interrupted|failed","message":"..."}`

| action | fields |
|---|---|
| `walk_to` / `go_to` / `run_to` | `target` or `position[3]`, `speed`, `run`, `stop_distance`, `face` (target), `yaw` |
| `stop`, `turn_to` (`yaw` / `target` / `position`), `turn_by` (`angle`), `teleport` (`position`, `yaw`), `set_speed` (`speed`) | |
| `look_at` (`target` / `position`, `weight`, `duration`), `look_forward` | |
| `nod` (`count`), `shake_head` (`count`), `head_pose` (`yaw`, `pitch`, `roll`, `duration`, &lt;0 = keep), `reset_head` | |
| `point_at`, `present` (`target` / `position`, `hand`, `duration`, &lt;0 = hold), `reach` (`position` / `target`, `hand`) | |
| `wave` (`hand`, `duration`), `explain` (`duration`, `energy`), `think`, `shrug`, `release_hands` | |
| `bend` (`forward`, `side`, `twist`, `hold`, &lt;0 = keep), `crouch` (`amount` 0–1, `hold`), `bow` (`angle`), `reset_body`, `reset_pose` | |
| `fall` (`direction[3]`, `force`, `get_up_after`), `fall_backward`, `fall_forward`, `collapse`, `get_up` | |
| `pick_up` / `grab` (`target` = object name, `hand`), `show` (`duration`), `put_down` (`target` / `position`), `drop` | |
| `speak` (`audio` = clip name in the dispatcher list), `stop_speaking`, `wait` (`duration`), `status` | |

`hand` can be `left`, `right`, `both` or `auto` (auto picks the side the target is on).

Example sequence for an instructor explaining a part:
```json
[
 {"id":"1","action":"walk_to","target":"engine_bench","face":"engine_bench"},
 {"id":"2","action":"look_at","target":"user"},
 {"id":"3","action":"point_at","target":"turbo_part","hand":"auto","duration":3},
 {"id":"4","action":"bend","forward":20,"hold":2},
 {"id":"5","action":"explain","duration":4}
]
```
Tip for an LLM: put the table above in its system prompt and have it reply only with this JSON.

## Notes
- Root motion is **off**: the NavMeshAgent moves the avatar and the walk clip should be *In Place*. To remove foot sliding, set the blend tree thresholds to the clips' real speeds (fields in the setup window).
- If you have no get-up clips, the avatar still gets up with a procedural recovery blend, but the clips look much better.
- For the Quest, the ragdoll is built only on the first fall (`buildOnAwake = false`), so it costs nothing while walking.
- I couldn't compile these scripts here (there's no Unity in my environment). They use only stable Unity APIs. If Unity reports an error, paste it to me and I'll fix it.
