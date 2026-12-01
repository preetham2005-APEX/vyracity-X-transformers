# LANE_COMBAT — the combat lane's notes (veyra-combat)

The combat lane (session "veyra-combat", worktree `D:\VeyraCity-combat`, branch `feature/combat-2b`) writes **only this file** in Docs/.
At each merge, veyra-world folds it into `Docs/HANDOFF.md`, `Docs/PROJECT_STATUS.md` and `Docs/BUG_TRACKER.md`, then empties the
per-card sections below. Coordination rules, file ownership and the heavy slot: `D:\VeyraCoord\BOARD.md`.

## Cards (T5 combat polish, T6 enemies that fight back: `Docs/BRIEF_SESSION2B.md`)
One section per card, newest first:

    ### <card> — <title> (<date>, commit <sha>)
    - Result: <pass / partial>, with the numbers (fps, hits, frame times ...).
    - Evidence: `Logs/<card>/...`, `Screenshots/<date>_<card>/...` (copied into D:\VeyraCity at the merge).
    - Status row for PROJECT_STATUS: | <card> <title> | <date> | <result> | <evidence> | <notes> |
    - HANDOFF notes: what changed, how to run it, what is left.

### T5 — Combat polish (2026-12-01, commit see the merge message)
- Result: **pass**, items 1-7. Final chain (`Logs/T5/final/`): EditMode 217/217, PlayMode 24/24, combat harness 14/14 PASS,
  Dev Mono build 0 errors / 4 warnings (the same 4 as CAM-Q). Tested on today's D5 with the T4 widths (this checkout's first build with
  T4: the before-runs used its old build from 23c857a6f).
  1. **Muzzle flash** (`CombatFxPool.FlashLook`, `Muzzle`): directional (seen from straight behind the barrel 0.22 of its strength, full from
     the side or the front, so an enemy's shot still reads), capped at 4.5 % of the screen height (chase view: 0.44 m instead of 0.9 m), most
     of it pushed out along the barrel as a tongue; the muzzle light dims with it; a fresh bolt starts at 40 % of its width and forms over
     its first 10 m (its head was a second flash over the turret). 60 fps clip: the target and tracer stay readable in every frame
     (`Logs/T5/sheets/flash_clip_before.png` / `_after.png`; at a hit: `hitmarker_before.png` / `_after.png`, before the glare hid the target
     and the lock bracket).
  2. **Hit markers** (`HudController`): ticks 15 x 4.5 px (were 10 x 2.5) on a dark outline, a pulse (1.45x, back in 0.09 s) on every
     hit; kills: red, 25 x 6.5 px, 0.7 s, with a ring that swells out.
  3. **Debris**: 10 body panels (bent, curved wing, stiffened door skin) in the wreck's own paint by property block (scuffed 5-30 %
     darker; the paint is read before it burns) and 6 dark mechanical bits (a wheel, an L bracket, an exhaust), all made once in the pool:
     no runtime AddComponent per wreck. 5 panels and 3 parts per wreck, thrown from 0.75 m above the wreck's highest collider: the first
     final run failed `CombatImpactTests.TrafficCar_IsDisabledAfterEnoughHits_SmokesAndIsNotLifted` (`Logs/T5/final_attempt1/`) because a
     bigger panel thrown from inside the roof shoved the wreck past the bounded push of a hit (everything collides with everything,
     Debris with Vehicle too).
  4. **Crash damage** (`VehicleDurability` v2): no damage up to 7 m/s (was 4), 5 per m/s above it (was 6), at most 60 per collision
     (cap), the player takes 0.8 of it; BUG-250: contacts within 0.25 s of a damaging one are the same crash (only the excess counts).
     Measured in the real physics loop (`CrashDamagePlayModeTests`, player car): wall scrape 15 deg at 50 km/h 0 %, wall 30 deg at
     50 km/h 0 %, parked car at 25 km/h 0 %, head-on wall at 30 km/h 5.3 % (v1 25.9), 60 km/h 38.7 % (v1 76), 80 km/h 48 % (v1 109: an
     instant wreck). Combat playtest on the autopilot: before, the player was wrecked at 27 s (a 16.9 m/s hit -77, then 7.3 -20, 4.5 -3);
     after, the night run ended at 33/100 (Damaged) after five crashes of 8.0-12.9 m/s (-4 to -24 each), the day run at 69/100 after one 14.8 m/s crash (-31).
  5. **Bonnet eye** (`ChaseCamera.HoodEyeFor`, `BodyTopAt`): 0.25 m over the visible body (a ray against the readable Body render meshes)
     instead of 0.35 m over the convex hull (Kite 1.00 m, was 1.55 m). Camera tour (`Logs/T5/after/tour/`): 372 shots, 0 static frames,
     0 own-car frames; the bonnet shows at the bottom of the frame for about 24 of 31 cars (low sloping sports bonnets show a sliver):
     `Logs/T5/before/tour/bonnet_before_grid.png` vs `Logs/T5/after/tour/bonnet_after_grid.png`; every car's eye in
     `camera_tour_hood_eyes.csv`. The tour's bonnet "own car" rule is now "under 0.1 m over its visible body" (the eye sits inside the
     convex hull by design; the chase views keep the 0.2 m collider rule). `ArdenKite_Stock.fbx.meta` Read/Write on (the only catalog
     car whose body mesh was not CPU-readable; veyra-world agreed): the Kite now takes CarDamage dents like every other drivable car; its
     extra CPU memory is not measured (at most about the FBX's 6.8 MB).
  6. **Camera collision** (rest of BUG-182): only static world geometry pulls the chase camera in; any rigidbody (kinematic far traffic,
     parked cars, props) is skipped (`CameraHudTests.CameraCollision_OnlyStaticGeometryPullsTheCameraIn`).
  7. **Destroyed cars**: burnt paint and fire read at night and by day; the smoke did not show against a daylight sky, so while a wreck
     burns its smoke is a denser, darker column (26 puffs/s, 1.7-2.9 m, 3-4.2 s) of noise-textured puffs (a plain round dot read as black
     discs close up), then it smoulders thinner with embers (`Logs/T5/sheets/wreck_*`).
  - Frame time: night (`final/combat`) firing avg 17.4 / p99 27.9 / max 43.8 ms, idle 17.4 / 27.3 / 39.4 ms; before (this checkout's old build, the world before T4) firing 16.1 / 26.2 / 45.2, idle 16.2 / 26.2 / 55.6. Firing costs the same as idle in both runs, so the combat effects did not change the frame time; the +1.3 ms on both is the newer world in this build. Day (`final/combatday`) firing 15.5 / 27.2 / 64.1 ms (one 3-frame burst of 53-64 ms at t=39.3 s, while the player car hit a hatchback at 10 km/h), idle 15.7 / 27.9 / 43.4; the day before-run is skewed by disk contention (its cells loaded in 532 s instead of 7-9 s): 17.2 / 34.7 / 104.1.
- Evidence: `Logs/T5/` (`before/`, `after/` (camera tour), `final/`, `tests/`, `sheets/`), `Screenshots/2026-12-01_T5/`.
- Status row for PROJECT_STATUS: | T5 Combat polish (BUG-182 done, BUG-250) | 2026-12-01 | ✅ Passed (EditMode 217/217, PlayMode 24/24, harness PASS, build 0 errors / 4 existing warnings; camera tour 0 failed checks) | `Logs/T5/`, `Screenshots/2026-12-01_T5/` | directional capped flash, bigger pulsing hit markers, car-part debris, fair crash damage (v2), bonnet eye over the visible body, camera collision static-only, readable wreck smoke |
- HANDOFF notes: tuning in `Data/Combat/VehicleDurability.asset` v2 (CrashDamageDv 7, PerDv 5, Cap 60, PlayerCrashScale 0.8). Re-run:
  `powershell -ExecutionPolicy Bypass -File Logs\T5\run.ps1 -Stages tests|after|<stage>[,...] -Out <dir>` (stages editmode, playmode, build,
  harness, combat, combatday (13:00 via `Logs\T5\template_day\profile.json`), tour). Left: bonnets with a steep front slope (v12_goblin,
  ardente_furia, nordvik_hex) show little bonnet; a `Cam_Hood` empty per model would place them exactly.

## Bugs found or fixed by the combat lane
New IDs from **BUG-250** upwards (the world lane uses BUG-192 to BUG-249). One line each, in the tracker's columns:

    | BUG-250 | <Sev.> | <Status> | <Title: what happens, cause, fix> | <Repro> | <Evidence> | <card> |

| BUG-250 | Low | Fixed (T5) | One bump took crash damage twice: a collision raises one OnCollisionEnter per collider in the same physics step (the T5 playtest's 8.3 m/s contact at t=57.00 s cost 5 % twice). Fix: `VehicleHealth.TakeCrash` treats contacts within `CrashWindowSeconds` (0.25 s) of a damaging one as the same crash and takes only the part above what it already took | Combat playtest on the autopilot, `-veyraPhysicsLog`: two `health ... crash 8.3 m/s` lines at the same t | `Logs/T5/after/combat/player.log`; `VehicleHealthTests.Crashes_DamageOnlyAboveTheThreshold` | T5 |
| BUG-182 | Medium | Fixed (T5) | (rest of CAM-Q) the chase-camera collision pulled in for kinematic bodies (far traffic, parked cars); over a convex hull the bonnet eye sat high (Kite 1.55 m), so most bonnets were out of frame. Fix: only static geometry pulls the camera in; the bonnet eye is 0.25 m over the visible body | `-veyraCameraTour` | `Logs/T5/after/tour/` | T5 |
| BUG-251 | Medium | Open (world lane: parked / traffic colliders) | A car rammed at speed is lifted and flipped: the Kite's low nose wedges under a parked car's UCX_Body (it starts above the wheel zone; UBX_Chassis from 0.22 m), so the hit has a large vertical share and the parked car goes up and over (seen once, a wreck rammed at 61 km/h relative). Not caused by T5 (the explosion hop stayed bounded) | `-veyraCombatTest 60` by day: VPhys `collision Arden Kite ... with doutrive_78(Clone)/UCX_Body dv 3.16 m/s (vertical share 0.60), relative speed 17.1 m/s` at t=33.35 s | `Logs/T5/final/combatday/player.log`, `Screenshots/2026-12-01_T5/BUG-251_rammed_wreck_launched.png` | T5 |
