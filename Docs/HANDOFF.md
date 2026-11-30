# HANDOFF — where the car-combat programme stands

Read this first in a new session, then `Docs/BRIEF_SESSION2.md` (the session-2 brief) and `Docs/PROJECT_STATUS.md`.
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
  and 5 short junction-side stretches keep today's width with 20 m tapers. **Waiting for the user's review before any rollout.**

## Next
- **The user reviews the D1 pilot** (`Screenshots/2026-11-30_RD3/`: `review_before_after.png`, `a22_before_after.png`,
  `before|after/sheet_drive_*.png`, `after/taper_sheet.png`). Decisions for the rollout: (1) AR's centre turn lane is not modelled:
  the 2 m goes to the kerb lanes (lanes stay 2 × 3.4 m from the centre line); adding it moves AR traffic 1.7 m outward; (2) the
  rollout order of districts.
- **Rollout, after the user's OK:** in `Resources/World/RoadWidthProfile.asset` empty `Districts` (or add the next district) and bump
  `Version`; then `Logs\RD3\run.ps1 -Stage derive`, `-Stage chain`, `-Stage check`, and `Logs\RD3\game.ps1 -Stage tests`, `build`,
  `routes`, `after` (copy the scripts to `Logs/RD4/` and change the folders). The scope (`-veyraRoadScope`) follows the widened
  roads by itself. Expected keeps: H2/H3/H4 structures and walls, the D5 grid where buildings stand within 4 m of a 13.5 m kerb.
  A15 (RU) is a closed loop: the deriver skips closed roads (no taper across the seam yet).
- Deferred S2 (below), then the polish items: bigger hit ticks, bonnet eye vs convex hulls, camera collision vs kinematic bodies,
  crash-damage tuning for human play (the autopilot wrecked itself at Δv 10-23 m/s in CB11), enemies that fight back (BUG-181).

## Deferred: S2 — remaining Phase-1 road defects
What is left for "all three routes pass their driving rules":
- **BUG-052 / H2 spawn:** R_BRIDGES fails only `spawned_on_road`, segment 4 (H2 0 → 1500) at s≈24, Unity (3128, 166, 2463): 0 wheels
  grounded, 0.1 m above dry asphalt at the settle check (identical in P0). Probe the drive surface at H2 s 0-40.
- **BUG-187 / A1 ramp** (s 2041-2050, Unity (-69, 30, 602)): candidates `World/Generated/Fixes/Patch_A1_2037` (8 m ramp from
  `RoadProfileApply.cs:148-173`) or the `DriveSurface` junction blend with R1 (`DriveSurface.cs:287-326`). Add a strip probe to
  `Editor/RoadWallProbe.cs` (batch `BatchRun`) → `Logs/S2/a1_ramp_probe.csv`; fix at the generator; rebuild only through
  `DriveSurface.BatchBuild` (never `CityBuilder.Build`); prove with `VehicleController.RoadDamperSpeedLimit` made a static field and a
  `-veyraRoadDamperLimit 3` QA flag; `DriveSurface.BatchValidate` ≥ 99.5 %.
- The C1 seg-3 wall is gone since S1 (it was a signal pole on the deck).

## How to run things (this laptop)
- Free commit first: `(Get-CimInstance Win32_OperatingSystem).FreeVirtualMemory` (≥ 6 GB for a build, ≥ 4.5 GB for a player; the C: page
  file is system managed and can grow). One heavy process at a time; the laptop runs hot, so the stage script pauses 60 s between runs.
- Tests + harness: `powershell -ExecutionPolicy Bypass -File Logs\P5\final\stage1.ps1` (EditMode, PlayMode, `CombatTestHarness.Run`).
- Build + QA: `powershell -ExecutionPolicy Bypass -File Logs\P5\final\stage2.ps1 [-SkipBuild] [-Only Shunt,Rest,RaceStart,Smoke,Iter,Combat]`.
  Copy and adapt it per card (`Logs/<card>/`). Progress lines go to `progress.txt` next to it.
- QA modes: `-veyraShuntTest` (runway + junction case + junction drives), `-veyraTrafficRestTest`, `-veyraFixedHz 50 -veyraRaceStartTest 20`,
  `-veyraCombatTest 60 <shotdir>`, `-veyraIterShots <dir> -veyraIterAB bubble`; add `-veyraQaDir <dir>`.
- Route: `Tools\run_autotest.cmd R_SMOKE 0 DevMono -veyraMute -veyraPhysicsLog`, then `Tools\verify_run.ps1` (write its output with
  `Out-File -Encoding utf8`; a plain `>` writes UTF-16 that grep cannot read).
- Road widths (RD3): `powershell -ExecutionPolicy Bypass -File Logs\RD3\run.ps1 -Stage derive|chain|check` (audit + `road_widths.json`;
  the scoped rebuild chain, saves the scene; audit + Validate Drivable), then `Logs\RD3\game.ps1 -Stage before|tests|build|routes|after`.
  Run the chain only with `-veyraRoadScope` (the script does): a city-wide re-run of the shoulders drifts (each run follows terrain
  the last one raised; measured up to 2.6 m on D5 / A7 embankments in the first, unscoped RD3 run, which was reverted).
- Never commit `Assets/_Veyra/Scenes/VeyraCity_Boot.unity` (every build re-saves it) or the two `ArtSource/Downloads/Freesound_*.licence.json`
  (local Bumblebee sound test). Never print `Logs/Editor.log` (it holds a sign-in token).
