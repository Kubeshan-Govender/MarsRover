# Resilliance the Rover

An early Unity prototype about driving a six-wheel Mars rover across a compact expedition route, collecting field science, and returning the data to base.

![Schematic overview of the First Footprints route](docs/images/mission-route.svg)

> **This is a route schematic, not a gameplay screenshot.** It is drawn from the current scene-builder coordinates so contributors can see where the mission sites sit in relation to the landing zone and crater ramp.

## Latest progress (2026-12-16): the scout helicopter

The game is now called **Resilliance the Rover**.

| | |
| --- | --- |
| ![The helicopter's thermal scan](docs/images/play-helicopter-thermal-scan.jpg) | ![A found sample marked on screen](docs/images/play-helicopter-sample-marker.jpg) |
| *Thermal scan from 30 m: the sweep ring has found a sample.* | *Back on the deck: the sample stays marked with its distance.* |

**No more flags.** Samples and science sites are no longer marked in the world. To find them, use the solar-powered scout helicopter ([`MarsHelicopter.cs`](Assets/Scripts/Vehicle/MarsHelicopter.cs)) that rides on the rover's rear deck:
- Stop the rover and press `H`. The helicopter spins up, climbs 30 m and switches the camera to its downward thermal view.
- A sweep ring spreads out to 26 m. Anything warm it passes over lights up on the heat map: samples, science sites, and the rover's own radioisotope generator.
- Then it flies back and lands. Found targets stay marked on screen in every camera view, with their distance, until you collect or scan them.
- **Battery:** the helicopter charges from its solar panel while docked (+1.25%/s) and drains while flying. It needs 35% to take off. A scan uses roughly half a full charge. It always keeps enough charge to get home: when the battery gets that low, it ends the scan and returns.
- Pressing `H` again in flight recalls it early.
- The rotor sound is synthesised like every other sound (`Loop.Rotor` in [`SoundSynth.cs`](Assets/Scripts/Audio/SoundSynth.cs)).

## Previous update (2026-12-14): sound, personality and a soft map edge

These screenshots come from **Play mode in the Unity editor** (Game view captures, so they are small).

| | |
| --- | --- |
| ![Mission briefing screen](docs/images/play-briefing.jpg) | ![Rover camera booting up with scan-line static](docs/images/play-camera-boot.jpg) |
| *The mission briefing before you start.* | *The mast camera "acquiring signal" as the mission begins.* |
| ![Mast camera view with the expedition HUD](docs/images/play-mast-hud.jpg) | ![Chase camera behind the rover](docs/images/play-chase-view.jpg) |
| *Driving from the mast camera, with the Expedition Status HUD.* | *Chase view behind the rover.* |
| ![The rover dancing, with music notes above it](docs/images/play-dance-emote.jpg) | ![Survey camera looking down on the rover](docs/images/play-survey-view.jpg) |
| *Emote 1: Dance.* | *Survey view from above.* |

**Audio** ([`Assets/Scripts/Audio/`](Assets/Scripts/Audio)):
- Every sound is **synthesised in code** by [`SoundSynth.cs`](Assets/Scripts/Audio/SoundSynth.cs), so the project needs no audio files. This covers Martian wind, drive motors, wheel crunch on gravel, arm servos, the spectrometer beam, radio static, interface clicks, scan and sample confirmations, and the mission start and complete stingers.
- The sounds are rendered on a worker thread at start-up, so the game never stalls while they are generated.
- [`RoverAudio.cs`](Assets/Scripts/Audio/RoverAudio.cs) plays the loops from the rover's state and falls silent while the game is paused.
- Recorded samples in `Assets/Resources/Audio/` (`robot_arm`, `gong`, `spin`) replace the synthesised sounds they are mapped to. If a file is missing, the synthesised sound plays instead.
- Rendered previews of every sound are in [`docs/audio-preview/`](docs/audio-preview), so you can listen without opening Unity.

**Camera boot-up** ([`CameraBootEffect.cs`](Assets/Scripts/Audio/CameraBootEffect.cs)): when a mission starts, the rover camera "powers up". Scan-line static and radio hiss clear to the live feed, then a "systems online" chime plays.

**Emotes** ([`RoverEmotes.cs`](Assets/Scripts/Vehicle/RoverEmotes.cs)), just for fun, on the number keys:

| Key | Emote | Track |
| --- | --- | --- |
| `1` | Dance | Disco-funk, 120 bpm |
| `2` | Spin | 80s synth-pop, 130 bpm |
| `3` | Bow | Two nods, a deep bow and a gong |
| `4` | Shimmy | 60s rock-and-roll stomp, 150 bpm |
| `5` | Moonwalk | 80s pop-funk groove, 117 bpm |

- The wheels do the footwork while the body, mast, head and instrument arm bounce, sway and wave on top.
- Only visual meshes move, so the physics rig is never disturbed.
- Each musical emote lasts exactly one pass of its four-bar track.
- Pressing `W`, `A`, `S` or `D` cancels an emote. Switch to Chase view (`C`) to watch.

**Soft map edge** ([`CommsRangeMonitor.cs`](Assets/Scripts/Vehicle/CommsRangeMonitor.cs)): the edge of the play area is framed as the rover's satellite uplink.
- Near the edge, the signal weakens, warning beeps speed up and radio static rises.
- Past the edge, the link drops and a short cutscene plays. The camera flies up to the relay orbiter, which looks puzzled, finds the rover, and tows it with a beam back to its last position with a good uplink.
- The invisible walls are still there further out as a failsafe.

**Under the hood:** [`ProceduralMeshKit.cs`](Assets/Scripts/Vehicle/ProceduralMeshKit.cs) merges simple shapes into one mesh per part (one renderer instead of dozens) and generates the faceted rocks.

**Not yet checked:** the cutscene and all five emotes have not been play-tested end to end. The screenshots above show the briefing, the boot effect, three camera views and the Dance emote.

## Previous update (2026-12-08): a real-looking rover on a real-looking Mars

![The Perseverance-style rover at the landing zone](docs/images/rover-perseverance-style.png)

![Looking north from the landing zone towards the crater rim](docs/images/mars-landscape.png)

![The rock field, with a science outcrop and survey flag](docs/images/mars-rock-field.png)

*Renders of the generated scene (edit mode, so the instrument arm, which is built at Play time, isn't shown).*

**The rover** is now modelled on Curiosity and Perseverance:
- A white body with panel seams and a grey top deck.
- A finned MMRTG power generator angled off the back.
- A hexagonal high-gain antenna, plus UHF and low-gain antennas.
- Instruments wrapped in gold foil.
- Hazard cameras on the front.
- A remote-sensing mast at the front right, with a camera head carrying SuperCam, Mastcam-Z and Navcams. The head turns with the mast camera.
- Aluminium wheels with chevron grousers and curved titanium spokes, on titanium rockers and bogies.

Everything is generated in code ([`RoverLook.cs`](Assets/Scripts/Vehicle/RoverLook.cs)) as visual-only meshes, so the physics rig is unchanged.

**The world** is now a sculpted Mars landscape ([`MarsWorldBuilder.cs`](Assets/Editor/MarsWorldBuilder.cs)) in place of the grey box blockout:
- **Terrain:** rolling plains, a lumpy rock field, a rippled sandy basin and small impact craters. A large crater lies to the north; its rim forms the 10° ramp and the plateau.
- **Ground textures:** procedural regolith, sand, bedrock and gravel. The rover's grip follows whichever one it is driving on.
- **Rocks:** 130 faceted boulders (the larger ones are solid) and thousands of small stones.
- **Atmosphere:** a dusty butterscotch sky, warm low sun with soft shadows, haze that swallows the distant hills, and gentle colour grading.
- **Mission props:** science outcrops with survey flags, basalt sample rocks, and a tripod base transmitter with a beacon lamp.
- **Clean-up:** the test ground, box ramps, bumps, sphere hills and visible boundary walls are gone; invisible walls now keep the rover in the play area.

### Rover systems

The rover has moved from a box hull on WheelColliders to a physically articulated **rocker-bogie** suspension, the layout used by real Mars rovers:

- **Rockers and bogies on hinge joints.** Each side has a rocker pivoting high on the body and carrying the front wheel, with a bogie hanging from its rear leg for the middle and rear wheels. A differential bar across the top keeps the body level between the two sides.
- **Motor-driven wheels.** Each of the six wheels is a hinge with a speed-controlled motor; there are no WheelColliders or suspension springs.
- **Steering knuckles.** The corner wheels steer so each one rolls along its contact point's real path, which also drives the low-speed pivot turn.
- **Fault protection.** Drive commands ramp gently, wheel slip is capped, drive cuts out after a prolonged stall, and drive that would tip the rover further is cut past 40° of pitch or roll.
- **Slower top speed.** The maximum speed is now **5 km/h** (was 8 km/h), for a heavier, more deliberate drive.
- **More traction, steadier bogies.** Tyre grip and wheel torque are higher, and the suspension is changed so the middle wheels stop lifting under drive (still to be play-tested): the bogie pivot sits lower and the controller eases torque if a bogie starts to tip.
- **Robotic instrument arm.** A five-joint arm on the front of the body (azimuth, shoulder, elbow, wrist and a tool turret) now does the science. Scanning a site unfolds the arm and points its spectrometer at the rock with a visible beam. Collecting a sample lowers the scoop onto the rock, lifts it, and stows it. The rover holds still while the arm is out, like the real rovers.
- **Crater ramp rebuilt** as a 10° ramp that sits flush with the ground and meets the plateau exactly.
- **New editor menu items:** *Mars Rover → Build Rocker-Bogie Prefab* and *Mars Rover → Create Starter Cube Model Prefab*.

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

The whole scene can be regenerated from **Mars Rover → Build Mars Expedition Blockout** in the Unity editor. It rebuilds the rover's look and rocker-bogie rig on the existing `MarsRover` prefab (so that prefab must be present), regenerates the terrain, textures, rocks, sky and props, and saves `MarsRover_Test`. Generated assets go to `Assets/Generated/`. Building takes a little while because the textures and terrain are computed.

## Controls

| Input | Action |
| --- | --- |
| `W` / `S` | Drive forward / reverse (top speed 5 km/h) |
| `A` / `D` | Steer; at very low speed, pivot turn |
| `Space` | Brake |
| `E` | Interact with the nearest visible field object (deploys the instrument arm for scans and samples) |
| `R` | Recover the rover to its last safe position |
| `C` | Change camera view (Mast → Chase → Survey → Free Roam) |
| `Esc` | Pause / resume |
| `1`–`5` | Emotes: Dance, Spin, Bow, Shimmy, Moonwalk (W/A/S/D cancels) |
| Right mouse drag | Mast: pan and tilt the mast camera · Chase/Survey: orbit · Free Roam: look around |
| Mouse wheel | Mast: zoom · Chase/Survey: distance · Free Roam: flying speed |
| Middle click | Mast: recentre the camera · Free Roam: reset flying speed |
| Arrow keys | Free Roam: fly forward, back and sideways |
| `Page Up` / `Page Down` | Free Roam: rise / sink (hold `Shift` to go faster) |

The camera starts at the rover mast; dragging the mouse turns the camera head on top of the mast too. The Free Roam camera flies independently of the rover and passes straight through rocks and terrain. WASD still drives the rover, so you can watch it from anywhere.

## Current mission loop

1. Scan each of the three marked sites. The instrument arm unfolds, aims its spectrometer at the site, and stows again. A site only counts once.
2. Collect the two rock samples. Park with the sample within about 1.7 m of the front of the rover so the arm can reach it. The inventory capacity is two.
3. Return to the landing beacon and transmit the results.
4. Retry the expedition or return to the briefing screen after completion.

The HUD shows scan and sample counts, the current objective, speed, terrain surface, and RTG power source. It does not show or drain a battery.

## How it is put together

![Rover and mission system overview](docs/images/system-overview.svg)

### Project layout

```text
Assets/
├── Editor/
│   ├── RoverPrototypeBuilder.cs          # Builds the rover prefab and the expedition scene
│   └── MarsWorldBuilder.cs               # Terrain, textures, rocks, sky, lighting, post-processing
├── Generated/                            # Output of the builders (terrain, textures, meshes, materials)
├── Missions/FirstFootprints.asset        # Reusable mission configuration
├── Prefabs/
│   ├── MarsRover.prefab
│   ├── ScanSite.prefab
│   └── RockSample.prefab
├── Resources/Audio/                      # Optional recorded samples that replace synthesised sounds
├── Scenes/MarsRover_Test.unity            # Current playable prototype scene
└── Scripts/
    ├── Audio/                            # Sound synthesis, rover audio, camera boot effect
    ├── Interaction/                      # Mission, scan, pickup, transmitter, prompts
    └── Vehicle/                           # Rover physics, look, arm, emotes, comms range, camera
```

The `MissionProgressTracker` is the mission state source. Interactables report scans, samples, and transmission attempts to it; the HUD and menus read the same state. The rover power system remains unconstrained to match the RTG design decision.

### Key implementations

| System | Source |
| --- | --- |
| Rover physics and driving | [`RoverController.cs`](Assets/Scripts/Vehicle/RoverController.cs) |
| Terrain grip profiles | [`RoverSurface.cs`](Assets/Scripts/Vehicle/RoverSurface.cs) |
| Camera views and controls | [`RoverCameraController.cs`](Assets/Scripts/Vehicle/RoverCameraController.cs) |
| Mission state, HUD, and menus | [`MissionProgressTracker.cs`](Assets/Scripts/Interaction/MissionProgressTracker.cs) |
| Instrument arm | [`RoverInstrumentArm.cs`](Assets/Scripts/Vehicle/RoverInstrumentArm.cs) |
| Interactions and scanning | [`RoverInteractor.cs`](Assets/Scripts/Interaction/RoverInteractor.cs), [`ScanSiteInteractable.cs`](Assets/Scripts/Interaction/ScanSiteInteractable.cs) |
| Samples and base transmission | [`SamplePickupInteractable.cs`](Assets/Scripts/Interaction/SamplePickupInteractable.cs), [`BaseTransmitterInteractable.cs`](Assets/Scripts/Interaction/BaseTransmitterInteractable.cs) |
| Sound synthesis and playback | [`SoundSynth.cs`](Assets/Scripts/Audio/SoundSynth.cs), [`SoundSynthMusic.cs`](Assets/Scripts/Audio/SoundSynthMusic.cs), [`RoverAudio.cs`](Assets/Scripts/Audio/RoverAudio.cs) |
| Emotes | [`RoverEmotes.cs`](Assets/Scripts/Vehicle/RoverEmotes.cs) |
| Map edge and orbiter cutscene | [`CommsRangeMonitor.cs`](Assets/Scripts/Vehicle/CommsRangeMonitor.cs) |
| Scene and prefab generation | [`RoverPrototypeBuilder.cs`](Assets/Editor/RoverPrototypeBuilder.cs) |

## Progress and next steps

The [milestone tracker](docs/PROGRESS.md) records completed implementation, intentional scope decisions, and pending checks. **Milestone 9 — audio, effects, and visual pass** is in progress: the visual overhaul, synthesised audio, camera boot effect, emotes and the comms-range cutscene are in. Milestone 10 is reserved for full mission testing, balancing, and a build.

**Verification note:** Unity has compiled the current scripts and the scene builder has generated the scene. The complete expedition loop and common desktop resolutions have not yet been play-tested, so implementation status should not be read as acceptance-test sign-off.

## Keeping this page current

When a milestone changes, update `docs/PROGRESS.md` in the same change. Record what shipped, what was manually checked, what still needs verification, and any deliberate scope decisions. Update the status summary above if the next milestone changes.
