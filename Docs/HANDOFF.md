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

## Current card: CB14 — weapon rules (+ S6 right after, its own commit)
Nothing started. `RaceDefinition.WeaponsAllowed` (default false); `GameFlow` keeps a `rivalCars` list bound to the weapon, a static
`WeaponsLive(state, paused, menuOpen, race)` (true only in free roam, or in a race that allows weapons) and `SyncWeapons()` writing
`VehicleCombatSystem.WeaponsFree` in `Update` and at the end of `StartRace`; test `WeaponsLive_OnlyInFreeRoamOrAllowedRaces`. Then S6:
the rival pool in `StartRace` filters `c.Model != null` (strata, volkhart, hammerhead, sovereign, vento stay in the dealer), BUG_TRACKER
entry for an art card. Then CB15 (turret follows `VehicleBodyLean`), S4, S5 (see the session-2 plan).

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
- Never commit `Assets/_Veyra/Scenes/VeyraCity_Boot.unity` (every build re-saves it) or the two `ArtSource/Downloads/Freesound_*.licence.json`
  (local Bumblebee sound test). Never print `Logs/Editor.log` (it holds a sign-in token).
