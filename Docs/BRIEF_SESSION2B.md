# VEYRA CITY — SESSION 2B BRIEF: traffic height bug, less traffic, road rollout, combat polish, enemies that fight back

You are continuing in **D:\VeyraCity** (branch `feature/vehicle-combat`, HEAD `e6ff22127` "RD3: road-width pilot in D1"). Save this
brief as `Docs/BRIEF_SESSION2B.md`.

Before you start, read `Docs/HANDOFF.md`, `Docs/BRIEF_SESSION2.md` (section 0: session rules) and `Docs/PROJECT_STATUS.md` (rows P5 to RD3).

The rules from before still apply:
- Inspect the code before you modify it.
- One heavy process at a time, check free memory first, run on AC power, stop on Win32 error 1455.
- Commit every card and update `Docs/HANDOFF.md`.
- Gather evidence for every claim and look at every screenshot yourself.
- Fix regressions; don't just report them.
- Tuning goes in versioned ScriptableObjects.
- Never run `CityBuilder.Build`. Never edit `roads.json`. No runtime `Shader.Find`.

Work the cards below **in order**. Stop only at a card boundary, with everything committed.

---------------------------------------------------------------------------------------------------

## 0. The user's decisions (2026-11-30)

1. **The D1 road-width pilot is approved.**
2. **No centre turn lane on arterials.** The extra width stays in the kerb lanes, with lanes 3.4 m from the centre line as built in RD3. Record this in BUG-183 and `Docs/RD2_WIDTH_PROPOSAL.md`.
3. **Rollout order:** D5 Westhaven next, on its own. If its checks pass, do all remaining districts in one go. Commit per stage.
4. **New bug reported by the user, playing the game:** oncoming traffic (moving cars, not parked ones) floats in the air when it is far away. When the player gets closer, it drops onto the road and starts driving. Fix this first (card T1).
5. **Much less street traffic (user request):**
   - There are too many parked cars and too much moving traffic cutting in between.
   - Bring **both** down to **50 % of today or less** at the default settings (card T1b, right after T1).

---------------------------------------------------------------------------------------------------

## T1 — Traffic floats when far away and drops when near (new BUG-191; likely cause of BUG-190)

**Root cause.** This comes from a read-only inspection of `AI/TrafficCar.cs`; verify it before changing anything.

- Kinematic traffic is placed at the road polyline height + `0.02 + groundOffset` (`Place`).
- `ProbeGround` runs every 0.3 s:

  ```csharp
  Vector3 p = Pos;                                        // = polyline + 0.02 + groundOffset
  float off = hit.point.y - (p.y - 0.02f - groundOffset); // = surface - polyline: the ABSOLUTE offset needed
  if (Mathf.Abs(off) < 1.5f) groundOffset = Mathf.Lerp(groundOffset, groundOffset + off, 0.7f);  // = groundOffset + 0.7*off
  ```

  `off` is the absolute offset the car should have, not the error between where it is and where it should be. So every probe **adds** 70 % of the full offset again. `groundOffset` never converges; it ramps up by `0.7*off` every 0.3 s.
- **Where the drive surface sits above the polyline** (it is the eased profile + 3.2 cm, and up to about 1 m higher at junction blends), far cars climb steadily. They stop at about 3.5 m up, because from there the probe ray (origin +2.5 m, length 6 m) no longer reaches the road, so the offset freezes in mid-air.
- **Where the surface is below the polyline**, cars sink into the road instead.
- **When the player comes within the 28 m bubble**, `Promote()` makes the car dynamic. A floating car then falls onto the road: "drops down and starts running". A sunk car is pushed out of the colliders it is buried in.
- **Bigger mismatches are skipped entirely.** Where the eased drive surface differs from the raw polyline by more than 1.5 m (bridge abutment approaches: the BUG-001 history), the `< 1.5` guard skips the correction, and kinematic cars drive inside the ramp or terrain.
- **BUG-190 is probably this bug.** Its traffic crashes at the Crown Bridge south approach (A1 s≈1578, "contact with Terrain_E3 / Collider_asphalt") are most likely buried or floating cars being promoted. Evidence of floating: `Screenshots/2026-11-30_RD3/after/crash_zoom.png` (the white box truck in the distance hangs above the road) and `taper_sheet.png` shots 017–018.
- **`StepTurn` ignores `groundOffset`.** Its Bézier points come from `Place`/`PositionAt` + 0.02, so the height also pops at every junction turn.

**Fix:**
- **Absolute target.** Kinematic traffic must stand on the actual drive surface under its lane point at every distance. Compute an **absolute** target height from a ground probe whose origin does not depend on the current offset, e.g. a ray from the lane point's polyline height + 3 m down through a window of about ±4 m.
  - Choose the `VeyraLayers.WorldMask` hit nearest the expected road height, never an overpass deck above.
  - Converge to the target with a rate limit (about 1–2 m/s), so there are no visible pops.
- **No silent skips.** Remove the 1.5 m guard that silently skips large differences. Handle them with the wider window and nearest-height choice.
- **Junction turns.** Apply the same height in `StepTurn`.
- **Pitch.** Optionally take the car's pitch from front and rear ground samples rather than the polyline tangent, so it sits flat on eased ramps.
- **Clean promotion.** Promotion must hand over a car that already stands on the surface (vertical drop ≤ 0.05 m).
- **Reset.** Reset the height state in `Begin`, and keep it correct through `Demote`.

**Tests and QA:**
- **EditMode tests:**
  - A kinematic car driving 60 s on a surface +0.05 m above its polyline: wheel-bottom-to-ground gap within ±0.03 m the whole time.
  - The same at −0.05 m.
  - The same across a 1 m junction blend.
  - The same across a 3 m eased abutment ramp.
  - A junction turn: no height jump greater than 0.03 m per step.
  - Promotion: vertical speed after promotion ≤ 0.3 m/s.
- **New QA mode `-veyraTrafficHeightTest`:**
  - 10 minutes of free roam on the autopilot with traffic on, through D1, D5 and the A1 Crown Bridge approach.
  - Every 0.5 s, log for each traffic car its state (kinematic or dynamic), distance to the player, and the gap between its wheel bottoms and the ground under it.
  - At every promotion, log the vertical drop.
- **Pass:**
  - All gaps within ±0.05 m at every distance.
  - Promotion drops ≤ 0.05 m.
  - 0 `traffic_crash` events at A1 s 1560–1640.
- **Visual check.** Screenshots of oncoming traffic at 50, 100 and 200 m on a straight D1 road and on the A1 bridge approach.
- **Re-run BUG-190's own repro.** `-autotest 0 -route R_SMOKE -veyraAutotestTraffic -veyraPhysicsLog` should show no `traffic_crash` at A1 s≈1578 or 1789. If crashes remain, investigate the terrain / `Collider_asphalt` there, as BUG-190 suggests.
- **Docs.** Add BUG-191 to BUG_TRACKER with the root cause, and update BUG-190.

**Also in T1: wrecked cars sinking into the road.**
- In `crash_zoom.png` the tipped-over car looks half sunk into the asphalt. Re-check this after the height fix.
- If cars on their side still clip into the road, the cause is collider coverage:
  - traffic and parked models only have `UBX_Chassis`, from 0.22 m above the body bottom, and `UCX_Body`, clamped above the wheel zone;
  - so a car on its side has no collider over its lower body and wheels.
- If so, give pooled traffic and parked cars a pre-created full-body "tipped hull" collider: disabled while upright, enabled when the car's up-axis drops below about 0.5 or when it is wrecked. No runtime `AddComponent`.
- Test: a car tipped onto its side or roof rests with no part of its mesh more than 0.02 m below the surface.

---------------------------------------------------------------------------------------------------

## T1b — Less traffic and fewer parked cars (user request: 50 % of today or less)

**Today** (verify in the code):
- `AI/TrafficSystem.cs`: `MaxCars` 64 × `Density`.
  - The Settings "Traffic" level maps `{Off 0, Low 0.45, Medium 0.8, High 1.2}` (`GameFlow.ApplySettings`).
  - The default is `SettingsData.TrafficDensity = 2` (Medium), so about 51 live cars.
  - `TrySpawn` sends half its attempts onto the player's own road ("Iteration 2"). That is why so many oncoming cars keep coming between the player and the road ahead.
- `AI/ParkedCars.cs`: `MaxCars` 70 and `Occupancy` 0.42 of the kerbside slots (about 7,000 slots, `Spacing` 10.5 m), with no setting at all.

**Measure the baseline first**, so the "50 %" is a real number:
- A 5-minute free-roam drive with street life on, at today's defaults, through D1 and D5 (a new QA mode or an extension of `-veyraTrafficHeightTest`).
- Log every second:
  - live traffic cars;
  - traffic within 150 m;
  - oncoming cars passing the player per minute;
  - live parked cars;
  - parked cars within 100 m.
- Save it as `Logs/T1b/before/`.

**Change:**
- **Tuning asset.** Move these values into a new versioned ScriptableObject, `World/StreetLifeProfile.cs` (asset `Data/World/StreetLifeProfile.asset`, read by `GameFlow`, `TrafficSystem` and `ParkedCars`; CLAUDE.md requires tuning in versioned assets). It holds:
  - traffic density per Settings level;
  - the share of spawn attempts on the player's own road;
  - a minimum spacing between spawned cars;
  - parked occupancy and max parked cars per level.
- **New defaults:**
  - Traffic at the default level is ≤ 50 % of today (e.g. Medium 0.8 → 0.35–0.4, i.e. about 22–26 live cars). Scale Low and High down to match.
  - The own-road spawn share drops from 50 % to about 25 %, and the minimum spacing on the player's road increases, so oncoming cars come in noticeably fewer, more spread-out groups.
  - Parked occupancy 0.42 → about 0.18–0.2 and `MaxCars` 70 → about 30–35 (≤ 50 % of today).
- **Parked Cars setting.** Add a "Parked Cars" level (Off / Low / Medium / High) to the Settings menu next to "Traffic", saved in `SettingsData`. Medium = the new halved default. Existing saves migrate to the new defaults automatically: keep the saved level index; the values behind it change.
- **QA modes and tests.** Make sure every QA mode, the combat harness and the route autotests still set their own street life explicitly. Their checks must not silently change because the defaults dropped. The combat playtest needs enough targets: give it an explicit density, and say what it is in its log.

**Acceptance (same drive as the baseline → `Logs/T1b/after/`):**
- Average live traffic, traffic within 150 m, oncoming cars per minute, live parked cars and parked cars within 100 m are each **≤ 50 % of the baseline**.
- Traffic still looks alive: no empty city.
- Screenshots of the same D1 and D5 streets before and after.
- Note the frame-time change (it should improve).
- All tests, the harness and the routes pass.
- Committed.

---------------------------------------------------------------------------------------------------

## T2 — Flaky PlayMode test

- In RD3 the PlayMode suite failed once (`Logs/RD3/progress.txt` 14:37:44, "passed False") and passed on retry.
- Find the failing test in `Logs/RD3/playmode.xml` / `playmode.log` and the earlier run's output, and find the cause (timing, frame-rate dependence, ordering, leftover state).
- Fix it so it passes 5/5 consecutive runs. Do not just add retries.

---------------------------------------------------------------------------------------------------

## T3 — Deferred S2: grade-continuous junction blends (BUG-187, BUG-052; drivable-road score ≥ 99.5 %)

Do this **before** the city-wide road rollout, so every later drive-surface rebuild includes it. If it grows beyond about one working day, do T4's D5 stage first and come back to it.

**Diagnosis already done** (`Logs/S2/wall_probe.txt`, BUG-187 and BUG-052 rows):
- `DriveSurface.Height`'s junction ramp-out matches the stronger road's **height** but not its **grade**.
- On A1, the ribbon climbs about 10.5 % onto R1 and goes flat: a crest.
- On H2, it is held flat in the junction box while H2 climbs 9 %, then climbs about 12 %: a sag.
- The city-wide 8,789 "off profile" samples (Validate Drivable 99.19 %; the 99.5 % target has never been met) are mostly eased junction and bridge blends.

**Fix:**
- A grade-continuous (Hermite) blend in `DriveSurface.Height`. Its length must respect each class's grade limit (MW 5 %, EX 8.5 %, HW 9 %, AR 8 %, CO 10 %, MT/GR 15 %, SV 5 %) and the 1.2 %/4 m grade-change rule.
- Rebuild through `DriveSurface.BatchBuild` / `WorldBuildBatch` only.
- Also fix the **37 road-end samples** RD3 left: on widened roads the new ribbon stops short at road ends, and the probe ray lands on grass.

**Proof:**
- Make `VehicleController.RoadDamperSpeedLimit` a static field with a `-veyraRoadDamperLimit 3` QA flag. Show that A1 s 2041–2066 and H2 s 0–40 no longer hop with the damper limit at 3 m/s.
- R_BRIDGES passes all rules, including `spawned_on_road` at H2.
- `DriveSurface.BatchValidate` ≥ 99.5 %.
- No new steps > 0.05 m.
- The three routes pass with 0 walls and 0 airborne events.

---------------------------------------------------------------------------------------------------

## T4 — Road-width rollout: D5 Westhaven, then the rest (BUG-183)

Follow the HANDOFF "Rollout" plan: copy `Logs/RD3/run.ps1` and `game.ps1` to `Logs/RD4/` and adapt the folders. Then `RoadWidthProfile.asset` `Districts` + `Version`, then `-Stage derive`, `chain`, `check`, `tests`, `build`, `routes`, `before|after` looks.

**Stage 1: D5 Westhaven alone.** It has the tightest grid (CO 13.5 m, with buildings within 4 m of the kerb in parts) and most of the 727 kerbside props baked 0.6–0.7 m behind today's kerb.
- `PropRoadClear` must move them.
- Parked-car, furniture, tree and signal placement must follow `HalfWidthAt(s)`.
- Keep today's width where the RD1 fixed room says so.
- The combat playtest runs in D5: add a before/after combat playtest (`-veyraCombatTest 60`) to this stage's evidence.

**Stage 2: every remaining district in one go**, if D5 passes.
- Expected keeps: H2/H3/H4 structures and walls; MW/EX unchanged.
- A15 (RU) is a closed loop that the deriver skips: add taper handling across the seam, or keep A15 at 7 m and document it.

**Acceptance per stage:**
- RD1 audit re-run: no widened sample exceeds its fixed room.
- 0 samples blocked in any carriageway.
- The drivable-road score is not lower than before the stage.
- The three routes pass.
- With street life on, parked cars sit outside the edge line.
- `-veyraTrafficHeightTest` still passes.
- Before/after screenshots exist, including an aerial and a D5 street contact sheet.
- Committed.

---------------------------------------------------------------------------------------------------

## T5 — Combat polish (from the CB/CAM-Q notes and the user's review)

1. **Muzzle flash hides the target.**
   - In the chase and combat views, the roof flash sits at the middle of the screen and its glare covers the road ahead on every shot (`Screenshots/2026-11-30_CAMQ/CombatTest/01_burst.png`, `clip_shot_f02.png`).
   - Make the flash directional: bright along the barrel and forward, much dimmer seen from behind.
   - Limit its screen-space size and brightness from the player's own camera, and keep the light out of the camera's view.
   - Re-check in a 60 fps clip that the target and tracer stay readable through the flash.
2. **Hit markers.** Make them bigger and clearer: thicker ticks, a short pulse, kill markers distinct.
3. **Debris.** Replace the plain grey box debris with pieces that read as car parts: panel-shaped pooled meshes using the wrecked car's own paint by property block, plus a few dark mechanical bits. No runtime `AddComponent`.
4. **Crash damage for human play.**
   - `VehicleDurability` takes 6 HP per m/s above 4 m/s Δv. The autopilot wrecked itself, and a human gets wrecked by ordinary bumps.
   - Retune with evidence (e.g. a higher threshold, lower slope, a cap per collision, and less for the player than for AI). Target: a player can scrape walls and bump traffic at city speeds without losing more than a few percent per contact, while 60+ km/h head-on hits still hurt a lot.
   - Bump `TuningVersion`.
5. **Bonnet camera too high.**
   - Over convex-hull colliders the eye sits high (Kite 1.55 m up), so most bonnets are out of frame.
   - Compute it from the `Body_LOD0` render-mesh top surface at that point (ray against the mesh bounds/triangles) instead of the colliders, with a small clearance.
   - Re-run the camera tour: the bonnet is visible at the bottom of the frame for most cars, and there are still 0 own-car frames.
6. **Camera collision against kinematic bodies** (rest of BUG-182). Make sure far traffic and parked cars never pull the camera in, and that only static world geometry does.
7. **Destroyed-car readability.** Check at night and in daylight that a destroyed car reads clearly (fire, smoke, burnt paint) from the combat camera.

Acceptance: before/after clips and screenshots for each item, the camera tour, the combat playtest, frame time unchanged.

---------------------------------------------------------------------------------------------------

## T6 — Enemies that fight back (BUG-181: the biggest gameplay gap)

Combat is still one-sided: nothing shoots at the player. Build this:

1. **AI1 — Routing.** Move `UI/RoadGraph.cs` to the World assembly (namespace `VeyraCity.World`) and update its users (`UI/WorldMap`, `Gameplay/ActivityHooks`, `Tests/EditMode/ActivityDataTests`, `GameFlow`).
2. **AI2 — `AI/CombatAIDriver.cs`.** It implements `IDriverIntentSource` and `ICombatIntentSource` (Core), and drives through `VehicleDriver` + an AI `AssistPreset` exactly like the player.
   - **Approach:** `RoadGraph.Route` to the player, with pure pursuit on the polyline, as `AIRacerDriver` does.
   - **Engage:** hold 20–50 m behind or beside the player; deploy the turret; fire only with line of sight and the player inside the weapon cone; aim error and reaction time come from a skill value.
   - **Evade:** at low health, break away and use nitro.
   - **Recover:** when stuck, reverse and turn.
   - **Driving:** avoid traffic and obstacles with forward casts on `Vehicle` + world; smooth throttle and brake (no bang-bang).
   - **Never target pedestrians.**
3. **AI3 — `Gameplay/CombatEncounterDirector.cs`.** A free-roam combat mode (a menu entry and/or a toggle):
   - Spawn 2–4 hostile catalog cars with models (never the S6 box cars) on roads outside the view, at least 120 m away. Use the same `SpawnCar` path, with `VehicleTransformation`, `VehicleCombatSystem`, `VehicleHealth` and `CombatAIDriver`. Give them distinct paint and lights.
   - Run waves with rising skill and count. Despawn far hostiles.
   - Reward kills with cash and XP through the save. Track kills and deaths.
   - Give the player's auto-aim the hostile list (`Bind(... rivalCars ...)`); hostiles target the player.
   - HUD: health bars over hostiles, a wave and kill counter, and an off-screen indicator for hostiles behind the player.
4. **AI4 — Balance and QA.**
   - New `-veyraCombatArenaTest`: the player on autopilot with a scripted trigger against 3 hostiles for 120 s. It logs hits given and taken, accuracy, deaths and respawns, maximum body rise, AI stuck time and frame times.
   - Targets:
     - the player vs one hostile: about 6–10 s of accurate fire to destroy it;
     - the player survives about 15–25 s of focused fire from one hostile;
     - hostiles fire only with line of sight;
     - no AI stuck for more than 6 s;
     - no flips or launches except the bounded destruction hop.

---------------------------------------------------------------------------------------------------

## T7 — Frame rate on the user's machine (PERF1, BUG-184)

The machine is an RTX 3050 Laptop GPU (4 GB) with an i5-12450H, on AC power.
- Profile the arena test and the D5 combat playtest in Dev and Release IL2CPP.
- Resolve the MSAA-vs-TAA/STP conflict per quality level.
- Stop `GameFlow.ApplySettings` from writing into the shared URP asset.
- Fix the biggest costs first.
- Target, at 1600×900 and 1920×1080 PC_Medium in Release, during combat: ≥ 60 fps average, p99 ≤ 20 ms, no hitch > 50 ms.

---------------------------------------------------------------------------------------------------

## Not in this brief

The user's personal Bumblebee transformer is a separate brief (`BRIEF_SESSION3_PERSONAL`), and the user will give it next. Do not start it here.

The following stay open unless they block a card above:
- BUG-189 (box-car art);
- BUG-186 (suspension travel);
- TF2–TF5 (Kestrel).

## Definition of done (for the whole brief)

- **T1:** no floating or sinking traffic at any distance (QA log + screenshots); BUG-190 closed or re-diagnosed with evidence.
- **T1b:** traffic and parked cars at ≤ 50 % of today at the default settings (measured before and after); a Parked Cars setting exists.
- **T2:** the flaky test passes 5/5.
- **T3:** drivable-road score ≥ 99.5 %; R_BRIDGES passes every rule.
- **T4:** every approved width is in place; the three routes pass; parked cars are out of the lanes city-wide.
- **T5:** the flash no longer hides the target; damage is fair for human play; the bonnet view shows the bonnet.
- **T6:** hostile cars hunt and shoot the player in free roam; the player can win and lose fights; HUD support is in.
- **T7:** frame-rate targets met.
- **Throughout:** all tests green; 0 compiler errors and no new warnings; HANDOFF, PROJECT_STATUS and BUG_TRACKER current; committed per card.

At the end, send the user:
- a summary with before/after numbers and screenshots;
- a 10-minute manual test script for their machine (what to press, what to look for: distant traffic, D5 streets, a fight with hostiles).
