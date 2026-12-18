# Development progress

**Last updated:** 2026-12-18  
**Current milestone:** 9 — Audio, effects, and visual pass (in progress)  
**Next milestone:** 10 — Testing, balancing, and build

This tracker follows the milestones in `Mars_Rover_Unity_Coding_AI_Build_Spec.md`. “Implemented” means project files and scene assets contain the feature; it does **not** imply that its acceptance criteria have been fully play-tested.

## Milestone status

| # | Milestone | Status | What is in the project | Remaining verification / notes |
| --- | --- | --- | --- | --- |
| 0 | Project setup | **Implemented** | Unity 6.6 URP project, packages, settings, and Unity `.gitignore` | Confirm a clean clone opens on another machine |
| 1 | Basic rover prototype | **Implemented** | Six-wheel rover prefab, WASD movement, brake, recovery, speed limit, visible wheel meshes | Play-test drive, reverse, recovery, and reset behavior |
| 2 | Vehicle handling and terrain response | **Implemented** | Six driven wheels, front and rear steering, low-speed pivot turn, terrain grip profiles, impact momentum damping, dust hook | Tune handling across the complete route in Play mode |
| 3 | Camera and player controls | **Implemented** | Mast camera, alternate chase/survey views, orbit and zoom, Esc pause handling | Check camera obstruction and controls in Play mode |
| 4 | Environment blockout | **Implemented** | Landing zone, rock field, packed route, sandy basin, crater ramp and plateau, scan/sample markers, boundaries, distant hills | Drive the route end-to-end; specifically confirm the crater rim approach |
| 5 | Interaction framework | **Implemented** | Nearest visible target selection, range prompt, `E` interaction, feedback, reusable interface/base class | Check range and overlapping interactables in Play mode |
| 6 | Scanning and sample collection | **Implemented** | Three unique scan sites, scan progress, duplicate prevention, two sample pickups, capacity limit, HUD counts | Play-test all sites, interruption/cancel behavior, and full inventory |
| 7 | Mission and battery systems | **Implemented with an intentional scope change** | `First Footprints` mission asset, objective tracking, return transmitter validation, completion state and retry | Complete and restart a full mission in Play mode. Battery drain is intentionally omitted: the rover uses an RTG. |
| 8 | UI and menus | **Implemented** | Briefing/start screen, mission HUD, contextual prompts, pause menu, results screen, retry and return to briefing | Check menu flow and readability at common desktop resolutions |
| 9 | Audio, effects, and visual pass | **In progress** | Perseverance-style rover, generated Mars landscape, synthesised audio for every sound, camera boot-up effect, five emotes with music, comms-range warning and orbiter recovery cutscene | Play-test the cutscene, all emotes and audio balance; tune the mix and remaining effects |
| 10 | Scout helicopter, transmission and first build | **In progress** | Flyable solar-powered scout helicopter with a thermal camera that finds and marks targets (survey flags removed), launch bay with mid-air unfold, transmit-from-anywhere cutscene ending in mission control, sample hatch, boomerang emote, Windows release build script and Inno Setup installer | Play a full mission start to finish; listen to the new sounds; rebuild the installer with the latest changes and test installing it |
| 11 | Front end: landing intro, levels, tutorial, flight HUD | **Implemented** | EDL/sky-crane intro cinematic, main menu with three unlockable levels and saved best times, timed dust-storm level, 14-step tutorial, flight-style HUD for the rover and the helicopter, on-screen help text removed | Checked in Play mode: the full intro, the menu, starting Landing Day, its first three steps, and the rover and helicopter HUDs. Still to play: the whole tutorial, Storm Front to time-out, and Next Mission after a win |

## Current mission acceptance checklist

The checked items below confirm that the feature exists in the scene/code; they do not claim that the corresponding runtime behavior has been exercised.

- [x] Three scan sites are represented in the generated scene.
- [x] Scan IDs prevent the same site from increasing progress twice.
- [x] Two sample pickups and a two-sample limit are represented.
- [x] Mission data cannot be transmitted until scan and sample objectives are complete.
- [x] Mission completion, retry, and return-to-briefing paths are implemented.
- [x] RTG power is described in the HUD; no battery drain is implemented.
- [ ] Play the entire expedition from briefing through successful transmission.
- [ ] Confirm early transmission is rejected in-game and all progress resets on retry.
- [ ] Verify interaction and menu layout at common desktop resolutions.
- [ ] Run a clean-clone/editor-open check and create a build.

## Update log

### 2026-12-16

- **Rename:** the game is now **Resilliance the Rover** (briefing title, product name, editor menu, README).
- **Scout helicopter** (`MarsHelicopter`): travels folded in a launch bay in the rear deck. `H` opens the lid, a gas charge pops it out with a puff of smoke, and it unfolds its legs and blades in mid-air. The player flies it (`W`/`A`/`S`/`D`, `Space`/`Ctrl`, `F` thermal, `V` view). Centring a heat signature within 22 m locks on and marks the target; marked targets stay highlighted for the rover. It has a solar battery (charges while stowed, needs 30% to fly, comes home on its own when the charge only covers the trip back). Returning, it folds up over the bay and drops in.
- **Survey flags removed** from the scene builder, prefabs and scene; the helicopter is how targets are found.
- **Transmit from anywhere** (`DataUplinkCutscene`): `T` sends the data via the relay orbiter. The cutscene shows packets leaving the rover's antenna, the orbiter receiving, then turning with its attitude thrusters and transmitting from the same dish, the signal reaching Earth, and mission control decoding it. The game ends in mission control with the results on the big screen and Retry / Main Menu / Quit buttons. The return-to-base rule is gone; the beacon still transmits too.
- **Instrument arm:** fixed the arm floating in front of the body (the prefab saved its base 0.4 m beyond its bracket). Samples are now lifted high, swung over the deck and lowered into a sample hatch.
- **Emote 6, Boomerang:** the arm catches the helicopter, throws it on a spinning loop and catches it again.
- **Audio:** synthesised rotor loop, thruster hiss, and droid chatter for the comms-range orbiter (replacing its "hmm?" voice).
- **Release build:** `Resilliance → Build Windows Release` (`ReleaseBuilder`) and an Inno Setup script (`Installer/Resilliance.iss`). Added a Quit button to the briefing and pause menus.
- **Editor-only test keys:** `F9` completes the science objectives, `F10` parks the rover in front of the nearest sample.
- **Verification:** each feature was tried in Play mode in the editor and seen working on screen: launch and unfold, flying and lock-on, return and stow, the boomerang, the arm's hatch route (from a distance), the whole transmission cutscene including the thruster burn and the results screen, and Retry. Not yet done: a full mission played start to finish, listening to the new sounds (including the comms-range chatter, whose cutscene was not triggered), and rebuilding and installing the installer with these changes. A Windows build was made and launched once earlier in the day, before the launch bay and transmission cutscene.

### 2026-12-14

- **Audio:** added `SoundSynth`/`SoundSynthMusic`, which synthesise every sound in code (ambience, motors, wheel crunch, arm servos, beam, static, interface and mission stingers), rendered on a worker thread at start-up. `RoverAudio` drives the loops from the rover state and mutes them while paused. Recorded samples in `Assets/Resources/Audio/` override the synthesised ones they map to. WAV previews of every sound are in `docs/audio-preview/`.
- **Camera boot-up:** `CameraBootEffect` shows scan-line static and an "acquiring signal" readout as the mission starts, then clears to the live feed with a chime.
- **Emotes:** `RoverEmotes` adds Dance, Spin, Bow, Shimmy and Moonwalk on keys `1`–`5`, each with its own synthesised four-bar track. Only visual meshes move; W/A/S/D cancels.
- **Soft map edge:** `CommsRangeMonitor` weakens the uplink near the edge of the survey area (beeps, static, warning). Past it, a cutscene shows the relay orbiter towing the rover back to its last good position. The invisible walls remain as a failsafe.
- **Meshes:** `ProceduralMeshKit` combines simple shapes into one mesh per part and generates the faceted rocks.
- **Screenshots:** added Play-mode captures to the README (briefing, camera boot, mast HUD, chase and survey views, Dance emote).
- **Verification:** the briefing, mission start, boot effect, camera switching and the Dance emote were seen working in Play mode while taking the screenshots. The comms cutscene, the other emotes and the full mission are not yet play-tested.

### 2026-12-08

- Replaced the WheelCollider rover with an articulated rocker-bogie rig: hinged rockers and bogies, a differential bar, steering knuckles, and speed-controlled wheel motors.
- Added drive ramping, wheel-slip limits, a stall cut-out, and tilt protection.
- Reduced the rover's top speed from 8 km/h to 5 km/h.
- Increased traction: higher tyre grip on every surface and more wheel motor torque.
- Added a robotic instrument arm (`RoverInstrumentArm`): a kinematic five-joint arm with a tool turret, solved with two-link inverse kinematics. Scans now deploy the arm's spectrometer, and samples are scooped up by the arm and stowed. Driving is paused while the arm is out. Samples must be within the arm's reach (about 1.7 m ahead of the front of the rover).
- Visual overhaul (Milestone 9 work started):
  - **Rover:** the rover is now Perseverance-style (`RoverLook`), with a white body, MMRTG, high-gain antenna, remote-sensing mast and camera head, gold-foil instruments, and detailed wheels.
  - **World:** the box blockout is replaced by a generated Mars landscape (`MarsWorldBuilder`): sculpted terrain with craters and a crater-rim ramp, procedural ground textures, scattered rocks, a Mars sky, fog, lighting and post-processing. Wheel grip now follows the terrain's painted surface.
  - **Clean-up:** the test ground, box ramps, bumps, sphere hills and visible boundary walls are removed. Rebuilding the scene moves the old blockout materials to the Recycle Bin.
  - **Verification:** the builder was run in a scratch copy of the project and the result checked from rendered screenshots. It has not yet been checked by driving in Play mode.
- Camera: added a Free Roam view that flies without collision, and mouse pan/tilt/zoom for the mast camera, which also turns the camera head on the mast. Fixed the chase and survey cameras jumping in close because they were colliding with the rover's own wheels and suspension.
- Fixed the middle wheels lifting under drive: lowered the bogie pivot, added pivot damping, and eased the trailing wheel's torque whenever a bogie's leading wheel leaves the ground.
- Rebuilt the crater rim ramp so it sits flush with the ground and meets the plateau.
- Added a screenshot of the new rover model to the README. Driving the full route on the new rig still needs a play-test.

### 2026-11-18

- Documented the current prototype, controls, project structure, and mission loop.
- Corrected the crater ramp direction and aligned the plateau entrance with the ramp in the scene and scene builder. The access route still needs an in-game drive-through check.
- Recorded Milestones 0–8 as implemented, with play-testing clearly tracked as outstanding.
- Recorded the RTG decision: no battery drain or battery limit.

## Progress update convention

For each future milestone, update the table and add a dated note here. Keep implementation and verification status separate. Mark acceptance checks complete only after they are actually performed; avoid treating a successful script compile or scene generation as a gameplay test.
