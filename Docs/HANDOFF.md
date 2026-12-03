# HANDOFF — where the car-combat programme stands

Read this first in a new session, then `Docs/BRIEF_SESSION2B.md` (the current brief: cards T1-T7), `Docs/BRIEF_SESSION2.md` (section 0,
the session rules) and `Docs/PROJECT_STATUS.md`.
Session-2 order: S0 (close P5) → S1 (route checks judge the road) → S2 (A1 ramp, C1 wall) → S3 (combat core CB12, CB11, CB13,
CB14 + S6, CB15) → S4 (combat visuals, camera, HUD) → S5 (road corridor audit, width proposal).

## Done
- **P5 / S0 committed** (2026-11-29, a9ceb5a1d). Evidence `Logs/P5/final/`; PROJECT_STATUS row "P5"; BUG-176/177 Fixed.
- **S1 committed** (2026-11-29, commit "S1: route checks judge the road ..."). Evidence `Logs/S1/`; PROJECT_STATUS row "S1"; BUG-154
  Fixed, BUG-188 (street objects on decks) partly fixed. Routes with street life off: R_SMOKE 2/2, R_BRIDGES 14/14, R_DOWNTOWN_NIGHT 5/5,
  0 walls, 0 airborne. `-veyraAutotestTraffic` = traffic run (queues are INFO).

- **S2 diagnosed, fix deferred** (user's choice 2026-11-30: combat first; commit c024decd6). Notes below.
- **CB12 committed** (2026-11-30): bounded hit reactions, BUG-175 Fixed. Evidence `Logs/CB12/`.

- **CB11 committed** (2026-11-30): vehicle health and destruction for the player, rivals, traffic and parked cars. Evidence `Logs/CB11/`.
  `TrafficHitsToWreck` stays only as the fallback for traffic bodies without health (QA / test bodies).

- **CB13 committed** (2026-11-30): real projectiles with a leading auto-aim. Evidence `Logs/CB13/`.

- **CB15, CB14, S6 committed** (2026-11-30): turret leans with the body; weapons only in free roam or races that allow them; no box-car
  rivals (BUG-189). Evidence `Logs/CB14/`.

- **CB16 + CB17 committed** (2026-11-30, 26fe647ce): recoil, flash, heat glow; tracers, impacts by kind, destruction FX. Evidence
  `Logs/CB16/`, `Screenshots/2026-11-30_CB16/` (frame clips `clip_shot_*`, `clip_hit_*`; sheets made with `Tools/contact_sheet.py`).

- **CAM-Q committed** (d409f5b16) and **CB19-Q committed** (c264d78c9), 2026-11-30: camera blends, combat framing, per-car bonnet eye
  (camera tour 0 own-car frames, was 1,240), look-back, saved mode; combat HUD and the toast band. Evidence `Logs/CAMQ/`,
  `Screenshots/2026-11-30_CAMQ/`. Polish left: bigger hit ticks; bonnet eye high over convex hulls; camera collision vs kinematic bodies.

- **S5 committed** (2026-11-30): RD1 audit `Editor/RoadCorridorAudit.cs` (16,556 samples, `Logs/RD1/`) and the RD2 proposal
  `Docs/RD2_WIDTH_PROPOSAL.md` (`Tools/rd2_width_proposal.py`), approved by the user the same day. Re-run: `powershell -ExecutionPolicy Bypass -File Logs\RD1\run.ps1`
  (loads the whole city: alone, ≥ 6 GB free), then `python Tools/rd2_width_proposal.py` from Git Bash (PowerShell has no `python`).

- **RD3 road-width pilot, D1 Crown Downtown, committed** (2026-11-30; PROJECT_STATUS row "RD3"). Evidence `Logs/RD3/`,
  `Screenshots/2026-11-30_RD3/`. 23 roads (5 AR, 18 CO), 36.3 km widened: AR 20→22, CO 11→13.5 m; bridges, the parts outside D1
  and 5 short junction-side stretches keep today's width with 20 m tapers. **Approved by the user** (session 2B): no centre turn lane
  on arterials; rollout D5 next, then the rest.

- **Session 2B, T1 + T1b + T2 committed** (2026-11-30; PROJECT_STATUS rows "T1", "T1b", "T2"). T1: floating / sinking traffic (BUG-191)
  fixed with `AI/GroundFollower.cs`, tipped cars rest on `AI/TippedHull.cs`; BUG-190 re-diagnosed (a 4.3 m embankment across
  D1-Y3200-0 at A1, for T3). T1b: `StreetLifeProfile` halves traffic and parked cars at the default; "Parked cars" setting. T2: the
  "flaky" PlayMode run never started; scripts wait for the last Unity to close (5/5 passes). Evidence `Logs/T1/`, `Logs/T1b/`, `Logs/T2/`.

- **Session 2B, T3 committed** (2026-12-01; PROJECT_STATUS row "T3"): grade-continuous junction blends. `DriveSurface.PlanBlend` plans each
  blend out of a junction box (box grade at the edge, grade change at 1.2 %/4 m, the smallest overshoot that fits, flat onto the road's own
  profile; room shared between neighbouring boxes, never onto a bridge or tunnel); at-grade-in-the-data partners join (BUG-190's side street
  now ramps up to A1); shoulders see other drive surfaces at junction mouths; validators judge the designed surface. Validate Drivable
  99.95 %; **all three routes pass every rule** (BUG-052's H2 spawn included), also with the road damper at 3 m/s (BUG-187). Residuals
  BUG-192 (A27, A5 short junction gaps) and BUG-193 (one promotion settle of 0.059 m). Evidence `Logs/T3/`, `Screenshots/2026-11-30_T3/`.

- **LANES committed** (2026-12-01, 23c857a6f): the heavy slot, the combat worktree `D:\VeyraCity-combat` (`feature/combat-2b`; proved
  with EditMode 211/211, a build and a combat playtest), the board `D:\VeyraCoord\BOARD.md`. **T4 stage 1 (D5 Westhaven) committed**
  (2026-12-01; PROJECT_STATUS row "T4 stage 1"): profile v2 (D1 + D5), every check passed, D5's streets now drivable with traffic
  (39 / 46 km/h, were queued at 5 / 3); BUG-193 fixed in code (`TrafficCar.PromotionVelocity`). Evidence `Logs/RD4/d5/`,
  `Screenshots/2026-11-30_RD4/`.
- **T4 stage 2 (the rest of the city) committed** (2026-12-01; PROJECT_STATUS row "T4 stage 2"): profile v3, all districts, 122.9 km
  widened; every check passed, R_STREETS passes outright (BUG-193 confirmed fixed); BUG-183 Fixed. Residual BUG-194 (A19's edge).
  Evidence `Logs/RD4/rest/`, `Screenshots/2026-11-30_RD4/rest_*`.
- **T5 merged** (2026-12-01, 0363e6b6a = the combat lane's 4383875f4; PROJECT_STATUS row "T5"): combat polish. Capped directional muzzle
  flash, bigger hit / kill markers, car-part debris (pooled), crash damage v2 (tuning `Data/Combat/VehicleDurability.asset`: none up to
  7 m/s, 5 per m/s, cap 60, player x0.8, one window per crash), bonnet eye 0.25 m over the visible body, chase-camera collision static
  only. Re-run its checks: `powershell -ExecutionPolicy Bypass -File Logs\T5\run.ps1 -Stages tests|after|<stage>[,...] -Out <dir>` (stages
  editmode, playmode, build, harness, combat, combatday (13:00), tour). Integration regression `Logs/MERGE_T5/` (`chain.ps1` there):
  everything passes except R_STREETS heights (BUG-195: two single-sample traffic outliers, world lane, not T5). Left: bonnets with a steep
  front slope (v12_goblin, ardente_furia, nordvik_hex) show little bonnet (a `Cam_Hood` empty per model would place them); BUG-251
  (a parked car rammed at speed is lifted over the Kite's low nose; world lane).
- **W1 committed** (2026-12-01; PROJECT_STATUS row "W1"): even less street life, `StreetLifeProfile` v2 (Medium about 12 moving cars, 16 parked;
  own-road share 0.15; 220 m spacing on the player's road, which is what sets the oncoming passes). R_STREETS before -> after: live traffic 51 %,
  traffic within 150 m 41 %, oncoming passes 14 %, parked 48 %. Evidence `Logs/W1/`, `Screenshots/2026-12-01_W1/`. The QA routes and R_STREETS now
  pass `-quality PC_Medium` (an automated run otherwise takes the quality the last run of either build saved).
- **T6 merged** (2026-12-01, 256c6658a = the combat lane's 3e06d03dd; PROJECT_STATUS row "T6"): enemies that fight back. In free roam, the
  pause menu's "Fight hostiles" starts waves of 2, 3, then 4 hostile catalog cars (`Gameplay/CombatEncounterDirector`, tuning
  `Data/Combat/CombatEncounter.asset`); `AI/CombatAIDriver` routes on `RoadGraph` (now in the World assembly), follows the player 24-38 m back,
  makes pass runs and fires only with a clear shot, never at people; weapon damage by target (`VehicleDurability` v3: traffic 25, player 3,
  other drivable cars 4.5). QA: `Logs\QA\run.ps1 -Stage arena` (or the lane's `Logs\T6\run.ps1 -Stages arena`). Integration regression
  `Logs/MERGE_T6/`: everything passes. Left (combat lane notes): hostiles spend most of a fight approaching; the arena's autopilot crashes and
  gets stuck at times; hostiles ram traffic from behind at 20+ m/s and lift it (BUG-251). BUG-252 (world lane): automated runs stall at boot
  without window focus.
- **W2 committed** (2026-12-02; PROJECT_STATUS row "W2"): about 40 % fewer trees (76,122 -> 46,256) and every tree solid. Steps (WorldBuildBatch):
  `streettrees` (bakes the street trees, 23 m apart, into the InstancedPropRenderer; `StreetTrees` stays idle), `treethin` (the seeded
  thinning of the data trees, list `Data/Derived/tree_thinning.csv`), `propcolliders` (a trunk capsule on every tree, sized from its bark).
  Re-run them after a vegetation or road change: `Logs\W2\run.ps1 -Stage world` (not `propclear` alone: without a drive-surface rebuild
  it puts props T3 / T4 re-grounded back at their data heights). Count every tree source: `-Stage census`. QA: `-veyraTreeHitTest 8`
  (`Logs\W2\run.ps1 -Stage treehit`). `WorldData.GroundHeight` now skips trunk and lamp colliders.
- **C1 merged** (2026-12-02, b6cc3e909 = the combat lane's 36ef1d311; PROJECT_STATUS row "C1"): all cars unlocked in free roam. Setting
  `SettingsData.AllCarsUnlocked` (on by default, also for old saves; Settings row "All cars unlocked (free roam)"). `Gameplay/FreeRoamCars`:
  `Picker` (every drivable modelled car plus the owned ones), `CareerCar` (the owned car races use; `SaveData.CareerCar`), `ApplySetting`.
  GameFlow: My cars from the picker, `StartRace` respawns the career car, free roam swaps the picked car back in place after a race (ground
  probe from 3 m above: not the BUG-188 33 m pattern), Upgrades / Paint off for an unowned car. Career prices, levels and rewards unchanged.
  QA: `Logs\QA\run.ps1 -Stage picker` (`-veyraCarPickerTest`, 14 checks). Integration regression `Logs/MERGE_C1/`: everything passes.
- **W3 committed** (2026-12-02; PROJECT_STATUS row "W3"): tunnels that look like tunnels. `Editor/TunnelBuilder.cs`, WorldBuildBatch step
  `tunnels` (idempotent; holes are only ever added, a narrower rule needs the four tiles T_E1 / E3 / F1 / G1 restored from git first): shells,
  portals, terrain holes, `World/TunnelLights` (scene root, 16 pooled point lights). Review: the 24 CAM_T* cameras (`ReviewCameraTools.TunnelCameras`,
  regenerated by `ReviewCameraTools.CreateAll` / step `reviewcameras`: never edit ReviewCameras.asset by hand, an EditMode test rebuilds it),
  `Logs\W3\run.ps1 -Stage look`. Routes R_TUNNELS (all three tunnels both ways) and R_KESTREL (the clip): `Logs\QA\run.ps1 -Stage route|clip -Route <name>`.
- **T6b merged** (2026-12-02, 21edeb4fb = the combat lane's 32880d16a; PROJECT_STATUS row "T6b"): review fixes and hostiles that stop ramming
  traffic. A destroyed hostile stops aiming and firing (BUG-254); the wave clears at its last kill; a restored car stops smoking and burning
  (`VehicleHealth.Restore` -> `CombatFxPool.ReleaseEverywhere`, BUG-255); `CombatFxPool.Active` skips destroyed and `AiOwned` pools, hostile
  shots are full 3D (BUG-256). `CombatAIDriver` reads a kinematic traffic car's lane speed (`Forward * Speed`, not the body's zero velocity),
  checks the next lane as far as an oncoming car closes in before an overtake or pass run, ends either for a car coming at it, and keeps the
  stopping limit while overtaking (BUG-253). The arena holds the player's autopilot to 79 km/h. **The session line changed:** `[Combat] session:
  N shots; hits: traffic N, cars wrecked N, people N, other bodies N, walls/road N` (a kill no longer counts as a traffic hit). Run the lane's
  arena: `Logs\T6b\run.ps1 -Stages arena`. Open: BUG-257 (junctions at chase speed: a design call on chase intensity).
- **BUG-258 hook** (world lane, c184fd6e4): `TrafficSystem.YieldTo` (public `List<VehicleController>`): every traffic car yields to each listed
  car like the player (`TrafficCar.YieldFor`: in-lane gap and the merge check; a null Body reads as zero velocity, so a wreck can stay listed).
  Still to do in the combat lane: `CombatEncounterDirector` adds each hostile on Spawn and removes it on Despawn and clear.
- **Background chains die at a power source change** (2026-12-02): every chain death today lines up with Kernel-Power event 105 (the
  charger unplugged or flickering: 13:11, 13:47, 15:54). A game process that is already running survives; the PowerShell chain around it
  does not. Keep the laptop on AC during chains (CLAUDE.md measures on AC anyway); check `Get-WinEvent` System / Kernel-Power after a death.
- **T7 frame rate** (2026-12-03; PROJECT_STATUS row "T7"). Graphics quality (Settings) selects a quality level: Low / Medium / High /
  Ultra = PC_Low / PC_Medium / PC_High / PC_Ultra (`GameFlow.QualityTiers`). Each level's URP asset holds render scale, shadows, STP and MSAA off;
  `ApplySettings` never writes a URP asset (BUG-184). Prop distance, far clip and street-light count still follow the setting at runtime.
  PC_Low is new (`Editor/QualityTiers.cs`, menu Veyra/Quality/Ensure PC_Low tier, idempotent: render scale 0.67, shadows 70 m, 1024 maps),
  appended as the LAST level so no index moves (a Windows player lists PC_Medium, PC_High, PC_Ultra, PC_Low; the registry key
  UnityGraphicsQuality 0 is still PC_Medium). `-quality <level>` and `-vsync <n>` pin both on any player run (BUG-196); without them a fresh
  save runs Graphics quality High (PC_High) with vsync on. The player car's realtime reflection probe is off on PC_Low and PC_Medium
  (`CarReflectionProbe.OffOnLevels`; the city box probes reflect instead; wet night roads stay dark, the near-car neon streak on a wet
  road is lost on Medium; the user chose to keep it off on Medium, 2026-12-03). `-veyraFrameProfile [warm-up s]` (Core/FrameProfile) logs, at quit, every player-loop step's avg / p95, which
  steps grow in the frames over 20 ms, and the biggest steps of each frame over 50 ms; QA screenshot frames are left out (Dev; a Release
  player has the top-level steps only and no screenshot marker). `Logs\QA\run.ps1` (untracked) passes it on every player run and gained
  `-Res WxH`, `-Build DevMono|Release`, `-Quality`, `-VSync`, `-NoProbes` and the stages `release` (Release IL2CPP), `review` (`-Shots`,
  `-ReviewFilter`, `-ReviewTimes`) and `tiers`. Measuring on this laptop: heat moves the same build by 15-25 % (GPU avg 9.7 against 14.6 ms),
  so cool down 2-4 min before measured runs and compare back-to-back pairs; each QA screenshot costs 120-300 ms (the tests skip those
  frames). The W2 tree-hit PlayMode test no longer asserts damage at 30 km/h (dv 7.0-8.4 m/s sits on CrashDamageDv 7). Release IL2CPP
  builds with Build Tools 2019 in about 9 min (5 warnings: the 4 existing plus IL2CPP's advice to use VS 2022).
- **T6c + C3 merged** (2026-12-03, de915370c = the combat lane's fc38527e1; PROJECT_STATUS rows "T6c" and "C3"). T6c: hostiles slow for
  crossing traffic at junctions (`CombatAIDriver.CrossingLimit`: a crossing car that would come within 4.5 m inside 4 s caps the speed to
  stop 6 m short; an empty red light is still run; BUG-257), and the director's half of BUG-258 (each hostile in `TrafficSystem.YieldTo` from
  spawn to `Despawn`; a wreck stays listed until cleared). C3: a 360-degree roof turret with free aim. Controls: the mouse and the right
  stick aim (the mouse never steers); T / L3 locks the nearest target in any direction (again to release), Z / B and D-pad left / right cycle
  it; the cursor is locked and hidden while driving in free roam (`GameFlow.UpdateCursor`), back in menus, the map and pause. The aim
  returns to the nose 1.5 s after the last aim input without a lock; auto-aim and lead work round the aim; AI never aims. The chase camera
  orbits to the aim (combat form only; look-back wins, the bonnet view stays forward); the HUD reticle sits at the aim point with an amber
  turret tick. QA: `-veyraTurretTest -veyraQaStrict -veyraQaDir <dir>` (`Logs\QA\run.ps1 -Stage turret`, exit 0 = pass). The arena's
  scripted player aims with the lock key, so arena kills and shots are not comparable with T6b or T7. **Open for the user:** the player is
  too strong with the lock (a full cell kills a hostile in 2.9-3.8 s against the 6-10 s target); the combat lane proposes
  `VehicleDurability.CarWeaponHitDamage` 4.5 -> 3.5 (6.2 s with every hit, 8.5 s at 90 %), not applied. Integration regression `Logs/MERGE_C3/`.
- **C3b merged** (2026-12-03, f943db304 = the combat lane's fd210eada; PROJECT_STATUS row "C3b"): the user's balance cut,
  `VehicleDurability.CarWeaponHitDamage` 4.5 -> 3.5 (TuningVersion 4, asset and code default). A hostile or race rival now takes ~29 of the
  player's hits (was ~22): 8.6 s of fire at 90 % hits, 6.3 s with every hit, so one full energy cell no longer kills (new EditMode check). The
  arena's kill clock counts trigger time only (the cell recharges between locks), so a kill there can read under 6.3 s (5.0 s once). The
  player's own survival is `PlayerWeaponHitDamage`, unchanged. Re-run: `Logs\C3b\run.ps1 -Stages editmode,build,arena -Out <dir>`.
  Integration regression `Logs/MERGE_C3b/`: everything passes (arena 4 kills at 28 hits each, 0 exceptions). R_BRIDGES (Dev) had one
  374.6 ms frame among 15 over 50 ms (27 at MERGE_C3), not attributed: the route runs log no frame profile (BUG-197 / BUG-198 work).

## Next
- **LANES (the user's request, 2026-12-01):** two Claude Code sessions in parallel. This one ("veyra-world", `D:\VeyraCity`,
  `feature/vehicle-combat`) keeps the world cards and integrates; "veyra-combat" works in the worktree `D:\VeyraCity-combat`
  (`feature/combat-2b`) on T5 and T6. One heavy process (Unity, build, game) at a time across both: `Tools/heavy_slot.ps1`.
  Coordination: `D:\VeyraCoord\BOARD.md`. Then T4 (D5 rollout, then the rest) here; T7 after T5 and T6 are merged.
- **Next in this lane: the user's W1-W3 (2026-12-01, after playing; before T7)**, one commit each (W1, W2, W3 done; T6, C1 and T6b merged; BUG-258 hook in; T7 committed as a partial pass: BUG-197 / BUG-198 open; T6c + C3 merged as de915370c; the balance cut C3b merged as f943db304; next: BUG-197 / BUG-198): **W1** even less street life
  (`StreetLifeProfile` v2: about 12 moving and 16 parked cars at Medium, own-road share about 15 %; R_STREETS before / after, each
  measure <= 55 %); **W2** about 40 % fewer trees by a seeded, re-runnable thinning rule (no bald patches), and every tree a car can
  reach with a static trunk capsule sized from its trunk (a 60 km/h hit stops the car, no launch); **W3** tunnels that look like
  tunnels (portal cuts in the terrain, headwalls, an inside shell with lights; close BUG-049). The combat lane's **T6** merges at a card
  boundary when reported (board: `D:\VeyraCoord\BOARD.md`), then **T7** (frame rate: MSAA vs TAA/STP, stop `ApplySettings` writing the
  URP asset; ≥ 60 fps, p99 ≤ 20 ms in Release) on the merged branch.
  Road widths after any future data change: `Logs\RD4\rest_all.ps1` (derive, scoped chain, checks, build, routes, streets, looks, tests).
- Deferred S2 (below). The polish items are done in T5 (hit ticks, bonnet eye, camera collision, crash damage); enemies that fight
  back (BUG-181) are the combat lane's T6.

## Closed: S2 — the Phase-1 road defects (T3, 2026-12-01)
"All three routes pass their driving rules" holds since T3: BUG-052 (H2 spawn) and BUG-187 (A1 crest onto R1) are fixed in
`DriveSurface.PlanBlend` and `VeyraAutoTest.Teleport`, proved with `-veyraRoadDamperLimit 3` (`Logs/T3/damper/`). The C1 seg-3 wall is
gone since S1 (it was a signal pole on the deck).

## How to run things (this laptop)
- **One heavy process at a time across both checkouts (LANES):** every stage script and `Tools\build_dev.cmd`, `build_release.cmd`,
  `run_autotest.cmd` take the heavy slot first (`Tools\heavy_slot.ps1`, lock `D:\VeyraCoord\heavy.lock`, log `heavy_slot.log`) and
  release it at the end; a lane that has waited 20 minutes goes next; a lock whose process is gone is taken over. Status:
  `powershell -NoProfile -ExecutionPolicy Bypass -File Tools\heavy_slot.ps1 -Action Status`. Self-test (no Unity):
  `Tools\heavy_slot_test.ps1`. Never start Unity.exe or VeyraCity.exe by hand without it. Board: `D:\VeyraCoord\BOARD.md`.
- QA stages for either checkout: `powershell -ExecutionPolicy Bypass -File Logs\QA\run.ps1 -Stage editmode|playmode|build|harness|routes|regress|streets|combat [-Out <dir>]`
  (the project is the folder above `Logs\QA`; `Logs/` is not in git, so each checkout keeps its own copy).
- Free commit first: `(Get-CimInstance Win32_OperatingSystem).FreeVirtualMemory` (≥ 6 GB for a build, ≥ 4.5 GB for a player; the C: page
  file is system managed and can grow). One heavy process at a time; the laptop runs hot, so the stage script pauses 60 s between runs.
- Tests + harness: `powershell -ExecutionPolicy Bypass -File Logs\P5\final\stage1.ps1` (EditMode, PlayMode, `CombatTestHarness.Run`).
- Build + QA: `powershell -ExecutionPolicy Bypass -File Logs\P5\final\stage2.ps1 [-SkipBuild] [-Only Shunt,Rest,RaceStart,Smoke,Iter,Combat]`.
  Copy and adapt it per card (`Logs/<card>/`). Progress lines go to `progress.txt` next to it.
- QA modes: `-veyraShuntTest` (runway + junction case + junction drives), `-veyraTrafficRestTest`, `-veyraFixedHz 50 -veyraRaceStartTest 20`,
  `-veyraCombatTest 60 <shotdir>`, `-veyraIterShots <dir> -veyraIterAB bubble`; add `-veyraQaDir <dir>`.
- Route: `Tools\run_autotest.cmd R_SMOKE 0 DevMono -veyraMute -veyraPhysicsLog`, then `Tools\verify_run.ps1` (write its output with
  `Out-File -Encoding utf8`; a plain `>` writes UTF-16 that grep cannot read).
- Traffic heights + street-life counts (T1 / T1b): `powershell -ExecutionPolicy Bypass -File Logs\T1\run.ps1 -Stage streets -Out <dir>
  [-Extra '-veyraStreetLifeLegacy']` (R_STREETS, about 10 min; `<dir>\streets\height\summary.txt`); `-Stage smoke` (BUG-190 repro),
  `-Stage regress` (harness + the three routes), `-Stage editmode|playmode|build|routes`. Its `Guard` waits for any closing Unity.
  `Editor/SurfaceProbe.cs` (`-veyraProbe road:s0:s1`) lists what stands above a road's drive surface. When editing files from the Bash
  tool, its `\\` arrives as `\`: use the Edit tool for PowerShell paths.
- Road widths (RD3): `powershell -ExecutionPolicy Bypass -File Logs\RD3\run.ps1 -Stage derive|chain|check` (audit + `road_widths.json`;
  the scoped rebuild chain, saves the scene; audit + Validate Drivable), then `Logs\RD3\game.ps1 -Stage before|tests|build|routes|after`.
  Run the chain only with `-veyraRoadScope` (the script does): a city-wide re-run of the shoulders drifts (each run follows terrain
  the last one raised; measured up to 2.6 m on D5 / A7 embankments in the first, unscoped RD3 run, which was reverted).
- Drive-surface rebuild with every check (T3): `powershell -ExecutionPolicy Bypass -File Logs\T3\all.ps1` (reverts the scene and the
  generated road assets to HEAD first, then chain, validate, probe, build, routes, damper-3 routes, R_STREETS heights, EditMode, PlayMode;
  about 75 min; keeps the previous run in `Logs\T3\run<N>`). Compare a rebuilt drive surface with a commit's from Git Bash:
  `python Tools/ds_profile_diff.py D:/VeyraCity <out.csv> [commit]` (kinks and over-grade rows per road).
- Never commit `Assets/_Veyra/Scenes/VeyraCity_Boot.unity` (every build re-saves it) or the two `ArtSource/Downloads/Freesound_*.licence.json`
  (local Bumblebee sound test). Never print `Logs/Editor.log` (it holds a sign-in token).
