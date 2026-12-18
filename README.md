# Resilliance the Rover

<img src="docs/images/logo.png" alt="Resilliance the Rover logo" width="160">

An early Unity prototype about driving a six-wheel Mars rover, finding science targets with a scout helicopter, and sending the data home to Earth.

## Download

**[Get the latest Windows release (v1.1.0)](https://github.com/Kubeshan-Govender/MarsRover/releases/latest)** for Windows 10/11, 64-bit:

- `Resilliance-the-Rover-Setup-1.1.0.exe`: the installer. It installs for your user without an admin prompt.
- `Resilliance-the-Rover-1.1.0-win64-portable.zip`: the portable build. Unzip it anywhere and run `Resilliance the Rover.exe`.

The installer is not code-signed, so Windows SmartScreen may warn you. Choose **More info → Run anyway**.

![Schematic overview of the First Footprints route](docs/images/mission-route.svg)

> **This is a route schematic, not a gameplay screenshot.** It is drawn from the current scene-builder coordinates so contributors can see where the mission sites sit in relation to the landing zone and crater ramp.

## Latest progress (2026-12-18): landing intro, main menu with levels, tutorial, flight HUD

**Landing intro** ([`IntroCinematic.cs`](Assets/Scripts/Game/IntroCinematic.cs)). The game opens with entry, descent and landing in the style of the real rovers: cruise-stage separation above Mars, a burning atmospheric entry with a plasma sheath, the striped supersonic parachute and heat-shield drop, powered descent, then the sky crane lowering the rover on its bridles, cutting the cables and flying away. The real rover is lowered onto its start spot, so the intro hands straight over to the game. Telemetry captions run along the letterbox. `Space`, `Enter`, `Esc` or a click skips it. It plays once per launch, and **Watch Landing** on the menu replays it. Every prop is built in code and removed afterwards. Each separation (cruise stage, heat shield, backshell, bridles) plays `Resources/Audio/separation.mp3`, and the descent engines play `Resources/Audio/rocket_engine.wav`: they ignite, throttle back for the sky crane, then roar away and fade. If either file is missing, a synthesised sound plays instead.

**Main menu and levels** ([`GameFlow.cs`](Assets/Scripts/Game/GameFlow.cs), [`LevelCatalog.cs`](Assets/Scripts/Game/LevelCatalog.cs)). The briefing screen is gone. The menu sits over a slow orbit of the parked rover and lists the levels. Each one unlocks when the one before it is done, and best times are saved:

| # | Level | Objectives |
| --- | --- | --- |
| 01 | **Landing Day** (training) | 1 scan, 1 sample |
| 02 | **First Footprints** | 3 scans, 2 samples |
| 03 | **Storm Front** | 3 scans, 2 samples in 12 minutes, while a dust storm thickens the haze. If the clock runs out, the uplink is lost. |

Results now show your time (and **NEW BEST**) with a **Next Mission** button. The pause menu has a **Controls** card for players who skipped the training.

**Tutorial** ([`TutorialDirector.cs`](Assets/Scripts/Game/TutorialDirector.cs)). Landing Day coaches you through 14 steps, with one short instruction and its keys at a time: drive, steer, brake, change camera, look around, launch and fly the scout, use the thermal camera, lock on to a target, recall the scout, scan, collect, emote and transmit. Each step moves on as soon as you have actually done it.

**Less text on screen.** The control lists, camera help, emote list, the Expedition Status box and the helicopter's hint lines are gone. The tutorial teaches the controls instead.

**Flight-style camera HUD** ([`FlightHud.cs`](Assets/Scripts/UI/FlightHud.cs), [`RoverHud.cs`](Assets/Scripts/UI/RoverHud.cs)):
- **Rover Mastcam:** a conformal horizon and pitch ladder projected through the live camera, a boresight and flight-path marker, a heading tape with carets for marked targets (SMP/SITE) and the landing beacon (BCN), a speed tape in km/h and an elevation tape. The corners show pitch and roll with a roll gauge (amber past 25°, red past 33°), the terrain, the scout battery, the uplink bars, and the mission counts and objective. Cautions (DRIVE FAULT, TILT, UPLINK WEAK, RECOVERED) flash under the tape. The other views keep the tapes and readouts without the ladder.
- **Scout helicopter:** the same instruments, with a ground-speed tape, a height-above-ground tape and vertical speed. The heading tape has a HOME caret and carets for marked targets. The HUD also shows battery and radio-link bars and the marked-target counts.
- Interaction prompts use the same HUD style.

**Logo** ([`GameLogoBuilder.cs`](Assets/Editor/GameLogoBuilder.cs)). **Resilliance → Generate Game Logo** photographs the real rover on the terrain and turns it into a rounded badge with an orange rim. It becomes the .exe and taskbar icon, the installer icon (`Installer/Resilliance.ico`) and the logo beside the title on the main menu. The release build makes it if it is missing.

## Previous update (2026-12-16): fly the scout helicopter, transmit from anywhere

The game is now called **Resilliance the Rover**.

| | |
| --- | --- |
| ![The helicopter popping out of the deck with a puff of smoke](docs/images/play-helicopter-deploy.jpg) | ![Thermal camera locking on to a sample](docs/images/play-helicopter-thermal-lock.jpg) |
| *Launch: a puff of smoke and the folded helicopter pops out of the deck, then unfolds in mid-air.* | *Flying it yourself: the thermal camera has locked on to a sample.* |
| ![The relay orbiter transmitting to Earth](docs/images/play-uplink-orbiter.jpg) | ![Mission complete on the mission control screen](docs/images/play-uplink-mission-control.jpg) |
| *The relay orbiter, turned towards Earth, sends the data on from the same dish.* | *Mission control: the results on the big screen, and the team cheers.* |

**No more flags.** Samples and science sites are not marked in the world. You find them with the solar-powered scout helicopter ([`MarsHelicopter.cs`](Assets/Scripts/Vehicle/MarsHelicopter.cs)):
- It travels folded up inside a launch bay in the rover's rear deck. Stop the rover and press `H`: the bay lid flips open and, with a puff of smoke, the folded helicopter pops up out of the top of the rover. In mid-air its legs swing down and its rotor blades fold out, it dips, the rotors catch it, and it climbs away.
- **You fly it.** `W`/`A`/`S`/`D` move, `Space`/`Ctrl` climb and sink, right-drag or the arrow keys turn and tilt the camera, `V` switches between its nose camera and a chase view, and `F` turns the thermal camera on and off.
- In thermal view, warm targets glow in the feed. Get within 22 m and keep one near the middle of the view for a second: the camera locks on and marks it. Marked targets stay highlighted on screen for the rover in every camera view, with their distance.
- The rover stays parked while the helicopter is out. It can fly up to 60 m from the rover.
- `H` again flies it home. It hovers over the bay, folds its legs and blades back up, and drops inside; the lid closes.
- **Battery:** it charges from its solar panel while stowed (+1.25%/s), drains while the rotors turn (1%/s), and needs 30% to take off. When the charge left only covers the trip home, it flies back on its own.

**Transmit from anywhere** ([`DataUplinkCutscene.cs`](Assets/Scripts/Vehicle/DataUplinkCutscene.cs)). There is no need to drive back to the landing beacon. Once the science is done, press `T` wherever you are with a good uplink:
1. Data packets and radio rings stream up from the rover's high-gain antenna.
2. The relay orbiter receives with its dish pointed at Mars. The download stops, small thrusters on the corners of the orbiter puff to start it turning and the opposite ones puff to stop it, so the same dish ends up facing Earth, and it transmits.
3. The signal reaches Earth.
4. In mission control the team sits at their consoles while the big screen decodes the data (with a progress bar). When it arrives, "SCIENCE DATA RECEIVED" comes up and everyone jumps up and cheers. The game ends there: MISSION COMPLETE and your results are on the big screen, with Retry, Main Menu and Quit buttons.

`Space` skips the cutscene. The space and control-room sets are built in code the first time and kept far from the terrain. The landing beacon still works (`E` there does the same as `T`).

**Instrument arm.** The arm is attached to the front of the body again (its base was saved 0.4 m out in front of the bracket). When it collects a sample it lifts it high, swings round above the deck, lowers it straight down into a hatch on top of the rover (which opens and closes), then stows.

**Emote 6: Boomerang.** The helicopter pops out of the bay and flies to the arm, which grabs it by the mast, winds up and throws it. It spins out on a loop in front of the rover, comes back and is caught, then flies back over the bay and drops in.

When the relay orbiter is looking for a rover that has driven out of range, it now chirps "beep bee-beep... boop boop?" instead of humming.

In the Unity editor only, `F9` marks the science objectives as done and `F10` parks the rover in front of the nearest sample, for testing.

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
- **Mission:** *First Footprints*: find the targets with the scout helicopter, make three unique science scans and collect two rock samples, then transmit to Earth from anywhere
- **Power:** the rover runs on a radioisotope generator (RTG) with no battery to manage; the scout helicopter has a solar battery

The project is being built milestone by milestone. See the [progress tracker](docs/PROGRESS.md) for details and caveats.

## Get started

1. Open this repository in Unity **6000.6.9f1** or a compatible Unity 6.6 editor.
2. Open `Assets/Scenes/MarsRover_Test.unity`.
3. Enter Play mode. The landing intro plays (`Space` skips it), then the main menu. Start with **Landing Day**, the training level.
4. Press `H` to launch the scout helicopter and fly it to find the targets, then scan and collect them with the rover and press `T` to transmit.

The whole scene can be regenerated from **Resilliance → Build Mars Expedition Blockout** in the Unity editor. It rebuilds the rover's look and rocker-bogie rig on the existing `MarsRover` prefab (so that prefab must be present), regenerates the terrain, textures, rocks, sky and props, and saves `MarsRover_Test`. Generated assets go to `Assets/Generated/`. Building takes a little while because the textures and terrain are computed.

### Building a Windows release

1. In Unity, choose **Resilliance → Build Windows Release** ([`ReleaseBuilder.cs`](Assets/Editor/ReleaseBuilder.cs)). It sets the version (1.1.0), makes the rover logo if it is missing, builds 64-bit Windows into `Builds/Windows`, and removes the debug folders that should not ship. The first build compiles every shader variant and can take over half an hour; later builds are much faster.
2. Package it with [Inno Setup 6](https://jrsoftware.org/isinfo.php):

   ```powershell
   & "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" Installer\Resilliance.iss
   ```

   The installer is written to `Builds/Installer/Resilliance-the-Rover-Setup-<version>.exe`. It installs for the current user without an admin prompt, with a Start menu entry, an optional desktop shortcut and an uninstaller. Change the version in both `ReleaseBuilder.cs` and `Resilliance.iss`, and keep the installer's `AppId` the same so updates replace the old install.

3. Publish a GitHub release with the installer and a zip of `Builds/Windows`, for example:

   ```powershell
   gh release create v1.1.0 --title "Resilliance the Rover v1.1.0" --notes-file <notes.md> Builds\Installer\Resilliance-the-Rover-Setup-1.1.0.exe <portable.zip>
   ```

`Builds/` is not tracked by git.

## Controls

**Rover**

| Input | Action |
| --- | --- |
| `W` / `S` | Drive forward / reverse (top speed 5 km/h) |
| `A` / `D` | Steer; at very low speed, pivot turn |
| `Space` | Brake |
| `E` | Interact with the nearest visible field object (deploys the instrument arm for scans and samples) |
| `H` | Launch the scout helicopter (rover stopped); press again to bring it home |
| `T` | Transmit the science data to Earth (once the objectives are done) |
| `R` | Recover the rover to its last safe position |
| `C` | Change camera view (Mast → Chase → Survey → Free Roam) |
| `Esc` | Pause / resume |
| `1`–`6` | Emotes: Dance, Spin, Bow, Shimmy, Moonwalk, Boomerang (W/A/S/D cancels 1–5) |
| Right mouse drag | Mast: pan and tilt the mast camera · Chase/Survey: orbit · Free Roam: look around |
| Mouse wheel | Mast: zoom · Chase/Survey: distance · Free Roam: flying speed |
| Middle click | Mast: recentre the camera · Free Roam: reset flying speed |
| Arrow keys | Free Roam: fly forward, back and sideways |
| `Page Up` / `Page Down` | Free Roam: rise / sink (hold `Shift` to go faster) |

**Scout helicopter (while you fly it)**

| Input | Action |
| --- | --- |
| `W` / `A` / `S` / `D` | Fly forward, left, back, right |
| `Space` / `Ctrl` | Climb / sink |
| Right mouse drag, arrow keys | Turn and tilt the camera |
| Mouse wheel | Tilt the camera |
| `F` | Thermal camera on / off |
| `V` | Nose camera / chase view |
| `H` | Fly home |

`Space` skips the transmission cutscene. In the Unity editor only, `F9` completes the science objectives and `F10` parks the rover in front of the nearest sample, for testing.

The camera starts at the rover mast; dragging the mouse turns the camera head on top of the mast too. The Free Roam camera flies independently of the rover and passes straight through rocks and terrain. WASD still drives the rover, so you can watch it from anywhere.

## Current mission loop

1. Launch the scout helicopter and fly it with the thermal camera on. Centre a heat signature within 22 m to lock on and mark it. Marked targets are highlighted on screen for the rover, with their distance.
2. Drive to each marked science site and scan it. The instrument arm unfolds, aims its spectrometer at the site, and stows again. A site only counts once.
3. Drive to each marked rock sample and collect it. Park with the sample within about 1.7 m of the front of the rover so the arm can reach it. The arm lifts it over the deck and drops it into the sample hatch. The inventory capacity is two.
4. Press `T` anywhere with a good uplink. The data goes up to the relay orbiter, on to Earth and to mission control, where the results appear on the big screen.
5. Retry the expedition, return to the briefing screen, or quit.

The HUD shows scan and sample counts, the current objective, speed, terrain surface and the rover's RTG power source, plus a panel for the helicopter's battery and status.

## How it is put together

![Rover and mission system overview](docs/images/system-overview.svg)

> The system diagram predates the helicopter and the transmission cutscene.

### Project layout

```text
Assets/
├── Editor/
│   ├── RoverPrototypeBuilder.cs          # Builds the rover prefab and the expedition scene
│   ├── MarsWorldBuilder.cs               # Terrain, textures, rocks, sky, lighting, post-processing
│   └── ReleaseBuilder.cs                 # Windows release build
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
    └── Vehicle/                           # Rover physics, look, arm, emotes, helicopter, cutscenes, camera
Installer/Resilliance.iss                  # Inno Setup installer script
```

The `MissionProgressTracker` is the mission state source. Interactables report scans, samples, and transmission attempts to it; the HUD and menus read the same state. The rover's power is unconstrained to match the RTG design decision; only the helicopter has a battery.

### Key implementations

| System | Source |
| --- | --- |
| Rover physics and driving | [`RoverController.cs`](Assets/Scripts/Vehicle/RoverController.cs) |
| Terrain grip profiles | [`RoverSurface.cs`](Assets/Scripts/Vehicle/RoverSurface.cs) |
| Camera views and controls | [`RoverCameraController.cs`](Assets/Scripts/Vehicle/RoverCameraController.cs) |
| Mission state, HUD, and menus | [`MissionProgressTracker.cs`](Assets/Scripts/Interaction/MissionProgressTracker.cs) |
| Instrument arm and sample hatch | [`RoverInstrumentArm.cs`](Assets/Scripts/Vehicle/RoverInstrumentArm.cs) |
| Scout helicopter, thermal camera, boomerang emote | [`MarsHelicopter.cs`](Assets/Scripts/Vehicle/MarsHelicopter.cs) |
| Transmission cutscene and mission control | [`DataUplinkCutscene.cs`](Assets/Scripts/Vehicle/DataUplinkCutscene.cs) |
| Interactions and scanning | [`RoverInteractor.cs`](Assets/Scripts/Interaction/RoverInteractor.cs), [`ScanSiteInteractable.cs`](Assets/Scripts/Interaction/ScanSiteInteractable.cs) |
| Samples and the landing beacon | [`SamplePickupInteractable.cs`](Assets/Scripts/Interaction/SamplePickupInteractable.cs), [`BaseTransmitterInteractable.cs`](Assets/Scripts/Interaction/BaseTransmitterInteractable.cs) |
| Sound synthesis and playback | [`SoundSynth.cs`](Assets/Scripts/Audio/SoundSynth.cs), [`SoundSynthMusic.cs`](Assets/Scripts/Audio/SoundSynthMusic.cs), [`RoverAudio.cs`](Assets/Scripts/Audio/RoverAudio.cs) |
| Emotes 1–5 | [`RoverEmotes.cs`](Assets/Scripts/Vehicle/RoverEmotes.cs) |
| Map edge and orbiter cutscene | [`CommsRangeMonitor.cs`](Assets/Scripts/Vehicle/CommsRangeMonitor.cs) |
| Scene and prefab generation | [`RoverPrototypeBuilder.cs`](Assets/Editor/RoverPrototypeBuilder.cs) |
| Windows release build and installer | [`ReleaseBuilder.cs`](Assets/Editor/ReleaseBuilder.cs), [`Resilliance.iss`](Installer/Resilliance.iss) |

## Progress and next steps

The [milestone tracker](docs/PROGRESS.md) records completed implementation, intentional scope decisions, and pending checks. **Milestone 10, the scout helicopter, transmit-from-anywhere and the first Windows release**, is in.

**Verification note:** each feature above was tried in Play mode in the Unity editor, mostly with the editor-only test keys. A full mission has not been played start to finish, the transmission and helicopter sounds have not been listened to, and the installer has not been rebuilt since these changes (the last one built predates the helicopter launch bay and the transmission cutscene).

## Keeping this page current

When a milestone changes, update `docs/PROGRESS.md` in the same change. Record what shipped, what was manually checked, what still needs verification, and any deliberate scope decisions. Update the status summary above if the next milestone changes.
