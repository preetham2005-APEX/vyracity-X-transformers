# HANDOFF — where the car-combat programme stands

Read this first in a new session, then `Docs/BRIEF_SESSION2.md` (the session-2 brief) and `Docs/PROJECT_STATUS.md`.
Session-2 order: S0 (close P5) → S1 (route checks judge the road) → S2 (A1 ramp, C1 wall) → S3 (combat core CB12, CB11, CB13,
CB14 + S6, CB15) → S4 (combat visuals, camera, HUD) → S5 (road corridor audit, width proposal).

## Done
- **P5 / S0 committed** (2026-11-29, commit "P5: traffic and parked cars are physical bodies near the driven car; rolling wheels for
  loose cars"). Evidence: `Logs/P5/final/`; PROJECT_STATUS row "P5"; BUG-176 and BUG-177 Fixed; BUG-174/178/180 statuses brought in
  line; CLAUDE.md paths (D:) and measurement machine; `Docs/BRIEF_SESSION2.md`.

## Current card: S1 — route checks measure the road, not the traffic (BUG-154)
Nothing started. Findings from the read-only review (2026-11-25):
- Autotests already run with moving traffic off (`GameFlow.BeginAutomatedFreeRoam`). "Blocked by traffic"
  (`World/Testing/VeyraAutoTest.cs:245-246`) comes from parked cars: `RouteAutopilot.VehicleAhead` sees any collider with a Rigidbody.
- **World bug:** `WorldData.GroundHeight` casts from `p.y + 30 m`, so `ParkedCars.Spawn` (+3 m) and `TrafficLights.Place` (+4 m) put
  street-level parked cars and signal poles on raised decks (R1 runs 10.5 m above 12 streets; C1 crosses the A5/A9/A12 junction). The
  R_BRIDGES C1 seg-3 "invisible wall" contacts are `TrafficSignal` (`Logs/P0/Events_R_BRIDGES/player.log:1506`): a pole on the deck.
- The autopilot drives 2.75 m off centre on 11 m collectors (`ClassInfo.WidthM·0.25`), traffic 1.7 m (`RoadPath.LaneOffset`); parked
  cars stand 1 m clear of the traffic lane but in the autopilot's path. Leave the autopilot offset (a test asserts it; MW/EX medians).

### Exact next steps (S1)
1. `WorldData.GroundHeight(p, fallback, mask, float above = 30f)`; `ParkedCars.Spawn` and `TrafficLights.Place` pass `above: 0f` (cast from
   just above their own street). Log how many signals moved > 1.5 m.
2. `ParkedCars` slot build: guard + log "slots skipped: no room beside the lane" (expected 0).
3. `GameFlow.SetStreetLife(bool)` (traffic + parked cars); `VeyraAutoTest` calls it with false by default; `-veyraAutotestTraffic` turns
   both on, records `traffic_mode` and `segments_queued` in stats.json, and a 30 s wait becomes `queued (info)`. `Tools/verify_run.ps1`
   treats queued segments as INFO in traffic mode. Document it in `run_autotest.cmd` and PROJECT_STATUS.
4. Build; run R_SMOKE, R_BRIDGES, R_DOWNTOWN_NIGHT with `-veyraPhysicsLog` (+ verify), one `-veyraAutotestTraffic` run; look at R1/C1 decks.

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
