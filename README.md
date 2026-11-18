# Mars Rover: First Footprints

An early Unity prototype about driving a six-wheel Mars rover across a compact expedition route, collecting field science, and returning the data to base.

![Schematic overview of the First Footprints route](docs/images/mission-route.svg)

> **This is a route schematic, not a gameplay screenshot.** It is drawn from the current scene-builder coordinates so contributors can see where the mission sites sit in relation to the landing zone and crater ramp.

## Project snapshot

- **Engine:** Unity 6.6 (`6000.6.9f1`)
- **Render pipeline:** Universal Render Pipeline
- **Input:** Unity Input System with keyboard controls
- **Current scene:** `Assets/Scenes/MarsRover_Test.unity`
- **Mission:** *First Footprints* — three unique science scans, two rock samples, then return to the landing beacon and transmit
- **Power:** Radioisotope generator (RTG); there is intentionally no battery-drain mechanic

The project is being built milestone by milestone. Milestones 0–8 have implementation in the project; gameplay and resolution verification remain outstanding. See the [progress tracker](docs/PROGRESS.md) for details and caveats.

## Get started

1. Open this repository in Unity **6000.6.9f1** or a compatible Unity 6.6 editor.
2. Open `Assets/Scenes/MarsRover_Test.unity`.
3. Enter Play mode. The mission briefing appears first; select **Start Mission** to drive.
4. Follow the science markers, then return to the landing beacon to transmit your data.

The expedition blockout can be regenerated from **Mars Rover → Build Mars Expedition Blockout** in the Unity editor. The scene builder also recreates the rover and science prefabs and writes the `FirstFootprints` mission asset.

## Controls

| Input | Action |
| --- | --- |
| `W` / `S` | Drive forward / reverse |
| `A` / `D` | Steer; at very low speed, pivot turn |
| `Space` | Brake |
| `E` | Interact with the nearest visible field object |
| `R` | Recover the rover to its last safe position |
| `C` | Change camera view |
| `Esc` | Pause / resume |
| Right mouse drag | Orbit the camera |
| Mouse wheel | Zoom the camera |

The camera starts at the rover mast. Chase and survey views are also available.

## Current mission loop

1. Scan each of the three marked sites. A scan takes a short uninterrupted moment and a site only counts once.
2. Collect the two rock samples. The inventory capacity is two.
3. Return to the landing beacon and transmit the results.
4. Retry the expedition or return to the briefing screen after completion.

The HUD shows scan and sample counts, the current objective, speed, terrain surface, and RTG power source. It does not show or drain a battery.

## How it is put together

![Rover and mission system overview](docs/images/system-overview.svg)

### Project layout

```text
Assets/
├── Editor/RoverPrototypeBuilder.cs       # Generates the rover and expedition blockout
├── Missions/FirstFootprints.asset        # Reusable mission configuration
├── Prefabs/
│   ├── MarsRover.prefab
│   ├── ScanSite.prefab
│   └── RockSample.prefab
├── Scenes/MarsRover_Test.unity            # Current playable prototype scene
└── Scripts/
    ├── Interaction/                      # Mission, scan, pickup, transmitter, prompts
    └── Vehicle/                           # Rover physics, surfaces, camera
```

The `MissionProgressTracker` is the mission state source. Interactables report scans, samples, and transmission attempts to it; the HUD and menus read the same state. The rover power system remains unconstrained to match the RTG design decision.

### Key implementations

| System | Source |
| --- | --- |
| Rover physics and driving | [`RoverController.cs`](Assets/Scripts/Vehicle/RoverController.cs) |
| Terrain grip profiles | [`RoverSurface.cs`](Assets/Scripts/Vehicle/RoverSurface.cs) |
| Camera views and controls | [`RoverCameraController.cs`](Assets/Scripts/Vehicle/RoverCameraController.cs) |
| Mission state, HUD, and menus | [`MissionProgressTracker.cs`](Assets/Scripts/Interaction/MissionProgressTracker.cs) |
| Interactions and scanning | [`RoverInteractor.cs`](Assets/Scripts/Interaction/RoverInteractor.cs), [`ScanSiteInteractable.cs`](Assets/Scripts/Interaction/ScanSiteInteractable.cs) |
| Samples and base transmission | [`SamplePickupInteractable.cs`](Assets/Scripts/Interaction/SamplePickupInteractable.cs), [`BaseTransmitterInteractable.cs`](Assets/Scripts/Interaction/BaseTransmitterInteractable.cs) |
| Scene and prefab generation | [`RoverPrototypeBuilder.cs`](Assets/Editor/RoverPrototypeBuilder.cs) |

## Progress and next steps

The [milestone tracker](docs/PROGRESS.md) records completed implementation, intentional scope decisions, and pending checks. The next milestone is **Milestone 9 — audio, effects, and visual pass**. Milestone 10 is reserved for full mission testing, balancing, and a build.

**Verification note:** Unity has compiled the current scripts and the scene builder has generated the scene. The complete expedition loop and common desktop resolutions have not yet been play-tested, so implementation status should not be read as acceptance-test sign-off.

## Keeping this page current

When a milestone changes, update `docs/PROGRESS.md` in the same change. Record what shipped, what was manually checked, what still needs verification, and any deliberate scope decisions. Update the status summary above if the next milestone changes.
