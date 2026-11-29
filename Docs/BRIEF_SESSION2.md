# VEYRA CITY — SESSION 2 BRIEF (continue the car-combat programme)

You are continuing work in the Unity project **D:\VeyraCity**, branch `feature/vehicle-combat`. A previous Claude Code session ran the first part of a larger programme (the "car combat polish" master brief). It stopped in the middle of card P5 **without committing**, and the user's laptop was running out of memory at the end (see 0.3). This brief tells you exactly where things stand, what to finish, and what to do next, in priority order. It was written from a read-only inspection on 2026-11-25 at HEAD `274c6cef` plus the uncommitted working tree.

First action: save this brief verbatim as `Docs/BRIEF_SESSION2.md` (commit it with the P5 close-out) so later sessions can read it.

---------------------------------------------------------------------------------------------------

## 0. Rules for this session

### 0.1 Project rules (unchanged)
Follow `CLAUDE.md`:
- Use library materials only; no runtime `Shader.Find`.
- Keep tuning in versioned ScriptableObjects and bump `TuningVersion` on every change.
- Editor tools must be idempotent.
- Do one card at a time, with evidence for every claim, and commit after each passed card.
- Keep `Docs/PROJECT_STATUS.md` and `Docs/BUG_TRACKER.md` current.
- Never run `CityBuilder.Build` (BUG-045).
- Never edit `roads.json`, the placement CSVs or the design repo.
- No new third-party dependencies.

Also keep these user decisions:
- Pedestrians are knocked down by shots and are never run over.
- The Phoenix 455 '71 is a starter car.
- No real-brand cars or characters.
- No heat meters; the weapon uses its energy cell.

### 0.2 Inspect before you modify
Line numbers below may have drifted. If something here is already done, record it and move on. If the code disagrees with this brief, trust the code and note the difference in your card notes.

### 0.3 Protect the work and the machine
The last session's final runs failed with Windows errors:
- `fork: Resource temporarily unavailable`
- `Win32 error 1455`, which means the paging file is too small (see `Logs/P5/steps4.out`).

The laptop has 16 GB of RAM, an RTX 3050 Laptop GPU with 4 GB, and an i5-12450H. So:
- Run only one heavy process at a time: Editor batch, player build or player run.
- Close each player before starting the next job.
- Before every build, check free memory (PowerShell `Get-CimInstance Win32_OperatingSystem | Select FreePhysicalMemory`).
- If 1455 or fork errors appear, stop, tell the user to enlarge the Windows page file (e.g. 24–32 GB, system-managed off) and restart, and do not retry in a loop.
- Measure performance on AC power only (BUG-185).

### 0.4 Never lose work again
- Commit at the end of every card.
- At every commit, update `Docs/HANDOFF.md`. It holds:
  - the current card;
  - what is done and what is uncommitted;
  - the exact next step;
  - the commands to re-run its checks.
- Keep big logs out of your context: grep/summarise them, never read multi-MB logs whole.
- If you sense you are running low on context, finish the current step, commit, update HANDOFF, and stop cleanly.

### 0.5 Test the real game
After every card that changes behaviour:
1. Build Dev Mono (`Tools\build_dev.cmd`, Editor closed, `Temp/UnityLockfile` absent).
2. Run the relevant QA modes and look at the screenshots yourself.
3. Fix regressions instead of reporting them.

The tools available:
- **QA modes** (`Gameplay/QaScenarios.cs`): `-veyraRaceStartTest N`, `-veyraShuntTest`, `-veyraCameraTour`, plus `-veyraQaDir <dir>`, `-veyraQaStrict` and `-veyraFixedHz 50`.
- **Combat playtest**: `-veyraCombatTest <s> <dir>`.
- **Event log**: `-veyraPhysicsLog`, which prints `[VPhys]` lines from `Core/VehicleEventLog.cs`.
- **Autotest routes**: `Tools\run_autotest.cmd <route> 0` then `Tools\verify_run.ps1`.
- **Combat harness**: `CombatTestHarness.Run`.
- **Unity tests**: EditMode/PlayMode via `-runTests`.

---------------------------------------------------------------------------------------------------

## 1. Where things stand (verified 2026-11-25)

### Committed (P0–P4)
Details in the PROJECT_STATUS rows "P0" to "P4".

**P0 — baseline**
- `Core/VehicleEventLog.cs` and `World/VehicleEventContext.cs` (event log behind `-veyraPhysicsLog`).
- `Gameplay/QaScenarios.cs` (race start, shunt and camera tour modes).
- Baseline logs in `Logs/P0/`.

**P1 — vehicle layers**
- New layers `Vehicle` (8) and `Debris` (9).
- `Core/VeyraLayers.cs` with `WorldMask` and `CombatMask`.
- `VehicleController.WheelMask`.
- Intentional masks on every other cast.
- CLAUDE.md "Physics" updated.

**P2 — suspension damping**
- The damper now uses the body's point velocity plus a road term limited to 1 m/s (`VehicleController.RoadDamperSpeedLimit`).
- Covered by `SuspensionRobustnessTests`.

**P3 — vehicle body settings**
- `VehiclePhysics/VehicleBodySettings.cs` with the asset `Data/Vehicles/VehicleBodySettings.asset`.
- Interpolation and ContinuousDynamic for drawn cars.
- `maxDepenetrationVelocity` 2, 10 solver iterations and 5 velocity iterations for every vehicle body.
- Rivals interpolated.

**P4 — stuck recovery and placement**
- New stuck rule with no nudge.
- "STUCK? HOLD R TO RESET" toast; R is held for 0.6 s.
- Automatic placement after 10 s.
- Shared placement helper in `Racing/VehiclePlacement.cs`; `RoadPath.LaneOffset` added.
- The flip teleport is replaced by an upright assist (`HandlingFeel.UprightAssist*`).
- `ChaseCamera.Cut()` and ghosting after placement.
- Race starts: 0 nudges, 0 airborne events, movement before GO 0.011 m or less.

### Uncommitted: P5, traffic and parked cars as physical bodies
**Working-tree changes:**
- `AI/RollingBody.cs` (new): a four-ray spring/damper wheel model with grip and brake for non-`VehicleController` cars.
- `Tests/EditMode/RollingBodyTests.cs` (new).
- `AI/TrafficCar.cs`: `Promote` / `Demote` / `StepDynamic` (a velocity servo along the lane), yield to merging cars, a ground probe, and panic brake on crash.
- `AI/TrafficSystem.cs`: `UpdateBubble` (promote within 28 m, demote beyond 40 m), `RollingBody` on every car, fallback box collider centre fixed.
- `AI/ParkedCars.cs`: a parked-car bubble (26/38 m, parking brake on), `SpawnQa`.
- `Gameplay/GameFlow.cs`: the stuck-recovery suspension applies only in a real race.
- `Gameplay/StuckRecovery.cs` and its tests: stuck is now judged by net progress (`FreeSpeed` 6 m/s, `ProgressMetres` 3 m), so a wedged car that wiggles back and forth still counts.

**Evidence that already exists:**
- `Logs/P5/editmode_all3.xml`: 168/168.
- `Logs/P5/playmode3.xml`: 22/22.
- Builds OK (`Logs/P5/build*.txt`).
- `Logs/P0/P5_Shunt3/player.log`: all 5 shunt checks pass. Worst player vertical speed 0.667 m/s (limit 1.5), body rise 0.148 m (limit 0.25), 0 wheel contacts on bodies.
- `Logs/P0/P5_RaceStart4`: all race-start checks pass.
- `Logs/P5/Smoke3/verify.txt`: PASS.
- `Logs/P0/P5_Combat4`: 150 shots, frames average 15.2 ms, p99 27 ms.

**Not done:**
- P5 PROJECT_STATUS row.
- BUG_TRACKER updates.
- Commit.

### Still open from the inspection
These are verified in the current code.

**BUG-175: weapon hits are arbitrary impulses.** In `Gameplay/LaserImpact.cs`:
- 2,600 N·s on any dynamic body at the hit point;
- 5,000 N·s levered off-centre on traffic;
- a 6,500 N·s "wreck lift".

This is now the last big source of cars jumping. Since P5 more cars are dynamic, so it matters more.

**BUG-181: combat is one-sided and invisible.**
- Only the player is armed.
- No health, destruction or respawn.
- The bolt is still an 8 cm additive box (`CombatFxPool`).
- The turret sits in the camera's line of sight.
- No combat HUD.
- Weapons are allowed in races (`WeaponsFree` never set).
- The turret does not follow `VehicleBodyLean`.

Confirmed again in `Screenshots/2026-11-24_P5/CombatTest4/*.png`: the bolts are invisible, the turret blocks the centre, and "NEAR MISS +5" is stacked four deep mid-screen.

**BUG-182: camera problems.**
- Look-back (C / right-stick press) is still only wired in `TestTrackDirector`. `GameFlow` never sets `ChaseCamera.LookBack`.
- `Cycle()` is a hard cut.
- The bonnet camera is at `(0, 1.12, 0.35)` for every car and sits inside or under the body on all 31 cars (`Screenshots/2026-11-24_P0/CameraTour/camera_tour_street.png`). Some models (taxi, vans) have real interiors, so a cockpit view is possible for them.

**BUG-183: road width.**
- Collectors are 11 m two-way: 57 roads, 86 km.
- Parked cars stand inside that carriageway.
- The autotest autopilot is "blocked by traffic" on several segments (BUG-154), so R_BRIDGES (10/14) and R_DOWNTOWN_NIGHT (3/5) cannot pass their driving rules.

**BUG-187: a collider ramp on A1.**
- At s ≈ 2041–2050 (Unity (−69, 30, 602)) the drive surface rises about 0.9 m above the road profile and ends abruptly.
- The P2 damper limit masks the hop, but the geometry is still wrong.

**R_BRIDGES C1 segment 3** still logs 1 invisible wall (lateral error 2.7 m) in `Logs/P0/Events_R_BRIDGES/verify.txt`.

**BUG-186:** suspension travel is 0.12–0.15 m on all 31 cars.

**Placeholder cars.** Five catalog cars are procedural box cars without models: strata, volkhart, hammerhead, sovereign and vento (`ProceduralCar`). `GameFlow.StartRace` builds the rival pool from all of `db.Cars`, so blocky placeholder rivals can appear.

**BUG_TRACKER is behind PROJECT_STATUS:**
- BUG-174 is still "Open", although P1 fixed it.
- BUG-178 is still "Open", although P2 addressed it.
- BUG-180 is still "Open", although P3 fixed it.
- BUG-176 and BUG-177 will be fixed by P5.

**CLAUDE.md is out of date.** It still says `E:\VeyraCity`, while the project is on D:. It still states an RTX 4070 target, but the user's machine is an RTX 3050 Laptop.

---------------------------------------------------------------------------------------------------

## 2. This session's work, in priority order

Work down this list and finish each card fully: tests, Dev build, QA run, screenshots checked, docs, commit, HANDOFF. If you run out of room, stop at a card boundary.

### S0 — Close out P5 (do first)

1. **Review the uncommitted diff** (`git diff`, plus the new files) for correctness and allocation in hot paths. Check in particular:
   - **Junctions.** `TrafficCar.StepDynamic` demotes near path ends (s < 20 m from either end) and `Promote` refuses while `turning`. So at junctions a car near the player goes back to infinite mass. Either make the junction Bézier turn dynamic too (servo toward the curve), or prove with a shunt case at a junction that contact there stays within the limits.
   - **Parked cars at rest.** Run 60 s next to them on a sloped street and on flat ground, both with the bubble active. They must not creep, jitter or slide. Check that the parking brake holds on the steepest CO grade.
   - **Stuck rule.** With `FreeSpeed` 6 m/s and `ProgressMetres` 3 m, a player held behind stopped traffic with the throttle pressed must not be auto-reset. Prove it with a QA case: queue behind a stopped car, 50 % throttle, 12 s. Expected: at most the toast, no automatic placement. Adjust the rule if needed (for example, no auto-placement while in contact with another vehicle that is itself stopped by traffic).
   - **Cost.** Measure traffic CPU with the bubble (`FrameCost` "Traffic" / "TrafficPhysics") in a dense street. It must stay within the pre-P5 cost + 0.5 ms.
2. **Re-run the checks:**
   - EditMode, PlayMode and harness.
   - `-veyraShuntTest`, now including the junction case.
   - `-veyraRaceStartTest 20`.
   - R_SMOKE.
   - `-veyraCombatTest 60`.

   Save everything under `Logs/P5/final/`.
3. **Update the docs:**
   - Add the P5 row to PROJECT_STATUS.
   - In BUG_TRACKER, mark BUG-176 and BUG-177 Fixed (P5) with numbers.
   - Bring the BUG_TRACKER statuses in line with PROJECT_STATUS: BUG-174 Fixed (P1), BUG-178 Fixed/improved (P2), BUG-180 Fixed (P3), BUG-179 partly fixed (P4).
   - In CLAUDE.md, change paths from E: to D:, and add the user's hardware as the measurement machine next to the stated target.
   - Create `Docs/HANDOFF.md`.
4. **Commit:** "P5: traffic and parked cars are physical bodies near the driven car; rolling wheels for loose cars".

### S1 — Make the route checks measure the road, not the traffic (BUG-154)

- Find out what "blocked by traffic" actually is in R_BRIDGES and R_DOWNTOWN_NIGHT. It may be moving traffic, parked cars standing in the carriageway (likely on 11 m CO roads), or queues at signals.
- Then fix the test so it judges the road:
  - `VeyraAutoTest` runs the surface/driving rules with traffic and parked cars off (`-veyraNoTraffic` already exists in `GameFlow`; make it the default for the autotest and document it).
  - A separate traffic run reports queues as information, not failure.
- If parked cars stand in a driving lane, that is a world bug. `ParkedCars` slots must leave the lane clear: move them to the kerb line, or skip slots on roads too narrow to park. Record the slots skipped.
- Re-run all three routes with `-veyraPhysicsLog`, on AC.

### S2 — Remaining Phase-1 road defects

- **BUG-187 (A1 ramp).** Inspect the collision at A1 s 2035–2060 with the drive-surface tools. Find which ribbon or patch rises 0.9 m above the profile. Fix it with the existing idempotent tools (`DriveSurface`, `RoadProfileEaser` / `RoadProfileApply`, the C2 ease data). Then confirm the hop is gone with the road term temporarily at 3 m/s: the geometry must be right on its own, not hidden by the damper.
- **R_BRIDGES C1 segment 3 invisible wall.** Reproduce it with traffic off. Use `RoadWallProbe` / `Validate Drivable` at the logged spot, then fix it.
- **Acceptance:** all three routes complete with traffic off; 0 walls; 0 unexplained airborne events (every `airborne_start` is at a logged CREST); `Validate Drivable` ≥ 99.5 %.

### S3 — Combat core (the user's top priority)

**CB12 — bounded hit reactions. Do this first; it removes the last jump source, BUG-175.**
- In `LaserImpacts.Apply` and `TrafficCar.Hit`, replace the impulses:
  - The physical reaction is a small horizontal push along the shot at centre-of-mass height, with no roll lever. It is clamped so a 1,500 kg car gets Δv ≤ 0.4 m/s and Δω ≤ 0.25 rad/s per hit.
  - Traffic reacts through its own driver (swerve/brake via `StepDynamic`'s servo targets), not a lever impulse.
  - Delete `WreckLiftNs`.
  - Wrecks take only the small reaction.
  - Loose props keep a push scaled by their mass.
- New fields go in `CombatFormProfile` (bump `TuningVersion`).
- The event log must show every weapon impulse with dv/dω.
- Tests: `CombatImpactTests` assert the bounds. The harness asserts no hit raises a target's CoM more than 0.3 m.

**CB11 — vehicle health and destruction.**
- New `Gameplay/VehicleHealth.cs` and `Gameplay/VehicleDurabilityProfile.cs` (asset in `Data/Combat/`), each class in its own file.
- Damage comes from weapon hits and from collisions above a Δv threshold (`VehicleController.Collided`).
- States: Healthy → Damaged (smoke) → Critical (heavy smoke, power reduced through the existing `VehicleControls.TorqueScale` path) → Destroyed.
- On destruction:
  - driver off, brakes on, lamps off;
  - a burnt tint via property blocks on library materials;
  - pooled fire and smoke;
  - one bounded explosion (Δv up ≤ 2.5 m/s, spin ≤ 1.5 rad/s, CoM rise ≤ 1.0 m).
- **Player:** destroyed → cinematic death view (or the chase camera if CAM isn't done yet) → respawn through `VehiclePlacement` with 2 s of ghosting/invulnerability → health full.
- **Traffic:** disabled after its configured hits; it panic-brakes on `RollingBody` and smokes, with no lift.
- **Parked cars:** take damage like other vehicles. This also fixes the "spark only" case.
- `CarDamage` dents stay as the visual layer, fed from the same hits.

**CB13 — real projectiles.**
- Replace "hitscan at fire time + homing bolt" with pooled, simulated projectiles. They move at a readable `BoltSpeed` (start at 220 m/s; tune) plus the shooter's velocity.
- Every physics step, sweep from the previous to the new position with `Physics.SphereCast`, radius ≈ 0.1 m, `VeyraLayers.CombatMask`, ignoring the shooter. Walkers are tested with `Pedestrians.Raycast`.
- The auto-aim leads moving targets (intercept).
- Keep the energy cell, the fire rate, the alternating barrels, zero allocations per shot, and the `Fired` / `Impact` events.
- Update `CombatSystemTests` and the harness:
  - ≥ 90 % hits on a car crossing at 60 m/s, 40 m away;
  - no tunnelling through a 0.2 m wall.

**CB14 — weapon rules.**
- Add `RaceDefinition.WeaponsAllowed`, default false.
- `StartRace` sets `VehicleCombatSystem.WeaponsFree` from it and passes the rivals to `Bind` when allowed.
- Menus, garage and pause disarm the weapon.

**CB15 — the turret follows the body lean.**
- Expose the lean from `VehicleBodyLean` and apply it to the turret root, so the turret stays seated on the roof.

### S4 — Make combat visible (presentation quick wins)

**CB16 — turret animation and muzzle flash.**
- Per-barrel recoil: 6–8 cm back in about 0.03 s, return in about 0.09 s.
- A small kick of the turret head.
- Barrel heat glow via a property block on a library material (respect the `_EMISSION` variant rule).
- A soft muzzle flash of about 0.8–1.0 m that lasts at least 3 frames at 60 fps.
- A short light that does not flood the player's own car (keep the CB 5.3 fix).
- Flash, recoil, projectile spawn and sound all happen on the same frame from the same barrel.

**CB17 — tracer and impacts.**
- Replace the box bolt with a camera-facing tracer: a stretched billboard or ribbon with a soft texture generated at start-up like `SoftDot`.
  - HDR core 0.12–0.2 m, glow about 0.5 m.
  - Length = speed × 0.02–0.03 s.
  - A fading trail of about 0.08 s.
  - It must read when flying straight away from the camera.
- Impacts by target:
  - **Vehicle:** metal sparks, flash and a hit sound.
  - **World:** a scorch decal (the URP Decal Renderer Feature is on; use projectors if they render on the VC shaders) plus a dust puff.
  - **Destruction:** fireball, shockwave, pooled debris, fire and smoke.
- Budget: ≤ 0.5 ms CPU and ≤ 0.5 ms GPU during sustained fire on the RTX 3050.

**CAM-Q — camera quick wins.** This is the start of the camera card; the full mode system comes next session.
- Wire `PlayerDriverInput.LookBackHeld` to `ChaseCamera.LookBack` in `GameFlow` (free roam and races).
- **Combat Chase framing.** Used automatically while the assault form is deployed in the chase modes:
  - about 2.2–2.6 m up, 6.5–7.5 m back;
  - look-at about 1.2 m above the car and 8–12 m ahead;
  - this clears the turret, so tracers can be seen in flight.
- Blend mode changes over 0.35–0.5 s instead of cutting.
- **Bonnet fix:**
  - Compute a per-car hood eye point from the body bounds and `Chassis.Dimensions` that is never inside the body.
  - Add optional `Cam_Hood` / `Cam_Bumper` / `Cam_Driver` empties to `Tools/Blender/process_downloaded_car.py` for later imports.
  - Re-run `-veyraCameraTour` and check the contact sheet: 0 frames within 0.2 m of the player's own car's colliders in the hood view.
- Save the chosen mode in `SettingsData`.

**CB19-Q — HUD essentials.**
- Health bar and energy bar next to the nitro bar.
- Weapon state.
- A centre reticle and a lock bracket on the auto-aim target (world → screen), red when the target is in the cone and in line of sight.
- Hit marker, with a distinct kill marker.
- Damage-direction arcs when the player is hit.
- Move toasts out of the screen centre to a top band, and merge repeats ("NEAR MISS ×4 +20").
- Follow the existing push pattern (`GameFlow` passes values/`Func<>` into `HudController`).

**Acceptance for S3 + S4**, checked in `-veyraCombatTest 120` screenshots plus a short recorded clip at 1600×900 on the user's machine:
- The tracer is visible in every frame of flight in the chase and combat views (at least 3 px wide at 60 m).
- The muzzle flash is visible for at least 3 frames.
- Every landed hit shows an impact effect at the real hit point and a HUD hit marker in the same frame.
- Nothing is thrown: the event log's worst weapon dv ≤ 0.4 m/s and dω ≤ 0.25 rad/s, and the destruction rise is ≤ 1 m.
- Health and destruction work for player, traffic and parked cars.
- No centre-screen toast overlaps the reticle.
- Look-back works.
- The camera-tour hood view is clean.
- Frame time stays within the P0 baseline + 1 ms.

### S5 — Road-width decision data (no world rebuild yet)

**RD1 — corridor audit.**
- Build a new idempotent editor tool, `Editor/RoadCorridorAudit.cs` (menu Veyra/World/Road Corridor Audit).
- For every road sample, measure the free corridor each side of the centre line up to the nearest building footprint or collider, landmark, water, parapet or protected prop.
- Report, per road, the maximum carriageway width that still leaves kerb + sidewalk + 0.5 m. Output `Logs/RD1/corridor_report.csv` plus a summary per class.

**RD2 proposal only.**
- Propose per-class widths capped by the audit. Starting targets: CO 11→14, SV 12→14, AR 20→24, HW 18→22, EX 24→28, MW 32→36, MT 7.5→9.5, RU 7→9, GR 5.5→7.
- Also propose where parked cars may stay.
- **Ask the user to approve the widths before any rebuild.** The rebuild (`RoadWidthProfile` asset, `Data/Derived/road_widths.json` applied by `WorldData`, runtime lane consumers via `RoadPath.LaneOffset`, then `RoadRenderBuilder` → `DriveSurface` → `ShoulderSurface` → `RoadDecalBuilder` → `PropRoadClear` → `CellDistributor`, piloted on one district first) is the next session's job.

### S6 — Keep placeholder cars out of fights and races

- Exclude model-less catalog cars (the five `ProceduralCar` boxes: strata, volkhart, hammerhead, sovereign, vento) from the rival pool in `GameFlow.StartRace`, and from any future hostile pool.
- Leave them in the dealer/garage and list them in BUG_TRACKER for an art card.
- Tell the user.

---------------------------------------------------------------------------------------------------

## 3. After this session (do not start unless everything above is committed)

- **Enemies that fight back:**
  - move `UI/RoadGraph.cs` to the World assembly;
  - add `AI/CombatAIDriver.cs` (implements `IDriverIntentSource` and `ICombatIntentSource`): approach via `RoadGraph.Route`, engage at 20–50 m with line of sight, skill-based aim and reaction time, evade, recover;
  - add `Gameplay/CombatEncounterDirector.cs` (free-roam waves, rewards, kills/deaths);
  - add a `-veyraCombatArenaTest` scenario.
- **Full camera system:** Chase Far/Near, Combat, Hood, Bumper, Cockpit (models with interiors), Front-facing, Cinematic, Look-back, driven by a `CameraRigProfile` asset with per-car sockets.
- **Road widening** (RD2–RD4) once the user approves the widths.
- **Performance and visuals:**
  - resolve the MSAA-vs-TAA conflict and stop `ApplySettings` writing to the URP asset (BUG-184);
  - a proper turret model (CB6);
  - the destroyed-car look;
  - the dark road patches;
  - measure arch clearance for suspension travel (BUG-186).

---------------------------------------------------------------------------------------------------

## 4. Definition of done for this session

1. P5 is committed with its PROJECT_STATUS row. BUG_TRACKER statuses match reality. CLAUDE.md paths and hardware are fixed. `Docs/BRIEF_SESSION2.md` and `Docs/HANDOFF.md` exist.
2. The three autotest routes pass their driving rules with traffic off. BUG-187 and the C1 wall are fixed. Every remaining airborne event is a logged crest.
3. No weapon hit throws a car:
   - worst dv ≤ 0.4 m/s and dω ≤ 0.25 rad/s per hit;
   - destruction rise ≤ 1 m;
   - `WreckLiftNs` is gone.
4. Health and destruction work for player, traffic and parked cars; the player can be destroyed and respawns.
5. Shots are visible and readable in the chase/combat view; hits are confirmed on screen and on the HUD.
6. Look-back works in the real game; mode changes blend; the hood view is never inside a car.
7. `Logs/RD1/corridor_report.csv` exists, and the width proposal is put to the user.
8. Zero compiler errors and no new warnings; all EditMode/PlayMode tests pass; the harness passes; frame time is within baseline + 1 ms on the RTX 3050 on AC.
9. A short summary goes to the user with before/after numbers and screenshots, plus a 5-minute manual test script for them to run (what to press, what to look for).
