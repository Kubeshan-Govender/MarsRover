# Development progress

**Last updated:** 2026-11-18  
**Current milestone:** 8 — UI and menus (implemented; gameplay verification pending)  
**Next milestone:** 9 — Audio, effects, and visual pass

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
| 9 | Audio, effects, and visual pass | **Not started** | Dust system hook exists from rover work; no milestone-level audio/visual pass is recorded | Add and tune audio, scan/pickup feedback, lighting/material detail, and environment polish |
| 10 | Testing, balancing, and build | **Not started** | No release build or acceptance run is recorded | Run full-mission checks, tune, verify clean launch, and create a distributable build |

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

### 2026-11-18

- Documented the current prototype, controls, project structure, and mission loop.
- Corrected the crater ramp direction and aligned the plateau entrance with the ramp in the scene and scene builder. The access route still needs an in-game drive-through check.
- Recorded Milestones 0–8 as implemented, with play-testing clearly tracked as outstanding.
- Recorded the RTG decision: no battery drain or battery limit.

## Progress update convention

For each future milestone, update the table and add a dated note here. Keep implementation and verification status separate. Mark acceptance checks complete only after they are actually performed; avoid treating a successful script compile or scene generation as a gameplay test.
