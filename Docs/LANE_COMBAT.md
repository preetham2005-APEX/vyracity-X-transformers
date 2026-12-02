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

_Folded into HANDOFF, PROJECT_STATUS and BUG_TRACKER at the merge 0363e6b6a (2026-12-01): T5._
_Folded into HANDOFF, PROJECT_STATUS and BUG_TRACKER at the merge 256c6658a (2026-12-01): T6._

### C1 — All cars unlocked in free roam (2026-12-02, commits b0b76b9a4, c36d2836a, 20d73675c, QA + notes in the next commit)
- Result: **pass.** EditMode 229/229 (5 new `FreeRoamCarsTests`), PlayMode 24/24, harness PASS, DevMono build 0 errors / 4 warnings (the same 4 as T6), combat playtest 140 shots, 0 exceptions.
  Picker QA (`-veyraCarPickerTest -veyraQaStrict`, 0 failed checks, 0 exceptions):
  - My cars lists **26 cars**: every drivable catalog car with a real model, and **none of the 5 box cars** (strata, volkhart, hammerhead, sovereign, vento).
  - Three cars the save does not own each drove 30 s on the autopilot with **0 errors, exceptions or asserts**: kite_r 443 m, lct_3000_95 667 m, stanton_sidewinder 632 m.
  - A race (RACE-11) starts in the owned career car (phoenix_455) while the picked car stays current. "Retire to free roam" puts the picked car back where the race car stood: 0.00 m along, +0.02 m up.
  - PC_Medium re-run: the same 14 checks pass at PC_Medium (`Logs/C1/medium/picker`, 0 exceptions): 26 cars; kite_r 470 m; lct_3000_95 204 m (it touched a traffic pickup and needed one automatic stuck respawn, 9 m back to the road); stanton_sidewinder 616 m (on the Ring autopilot it hit a parked car hard enough to destroy it). A truck and a supercar on the free-roam autopilot in traffic show the autopilot's limits, not C1's.
- Evidence:
  - `Logs/C1/final/`: editmode.xml, playmode.xml, build.log, harness.log, combat_check.txt, combat/, and picker/ (qa_summary.txt, player.log, screenshots). These player runs ran at **PC_Ultra** (see the quality note below).
  - `Logs/C1/medium/picker/`: the picker re-run at PC_Medium.
  - Screenshots: `Screenshots/2026-12-02_C1/` (car_picker.png, drive_<car>.png).
- Status row for PROJECT_STATUS: | C1 All cars unlocked (free roam) | 2026-12-02 | Pass: My cars offers all 26 drivable modelled cars and no box car; 3 unowned cars × 30 s with 0 errors; races keep the owned career car | `Logs/C1/final`, `Logs/C1/medium`, `Screenshots/2026-12-02_C1` | Setting ON by default; unowned cars drive in their default paint with no upgrades |
- HANDOFF notes:
  - **Setting.** `SettingsData.AllCarsUnlocked` is ON by default, also for old saves. The Settings row is "All cars unlocked (free roam)".
  - **`FreeRoamCars` (Gameplay)** has three helpers:
    - `Picker`: with the setting ON, every drivable catalog car with a real model plus every owned car, in catalog order. An owned box car stays listed. With it OFF, only the owned cars, as before.
    - `CareerCar`: the owned car races use. That is the current car if the save owns it, else `SaveData.CareerCar` (the last owned car picked), else the first owned car.
    - `ApplySetting`: with the setting OFF, an unowned current car goes back to the career car. Called by `EnterFreeRoam` and by the settings toggle.
  - **GameFlow:**
    - My cars is built from `FreeRoamCars.Picker`, with CURRENT and OWNED tags and the subtitle "N CARS, M OWNED".
    - `PickCar` remembers the career car.
    - `StartRace` always respawns the career car.
    - After a race, free roam swaps back to the picked car in place (`SwapPlayerCar`, shared with F5). It probes the ground from 3 m above the car, not from 33 m (the BUG-188 pattern), so the car never lands on a deck or the hill over the Kestrel Tunnel.
    - Upgrades and Paint are disabled for an unowned car (dimmed, with a Dealership hint). An unowned car drives in its default paint with no upgrades.
    - `-veyraCarPickerTest` is in Awake's list of automated-run flags.
    - QA hooks: `QaOpenCarPicker`, `QaPickAndDrive`, `PlayerCarId`, `QaEndRace`.
  - **Career unchanged:** Dealership prices and unlock levels, and race rules and rewards. Hostile-fight rewards still go to the career, because they are a free-roam activity.
  - **Run it:** `powershell -ExecutionPolicy Bypass -File Logs\C1\run.ps1 -Stages picker` (needs `Builds\DevMono`), or the EditMode `FreeRoamCarsTests`.
  - **Review:** two read-only adversarial review workflows ran, one for C1 and one for T5+T6. All 11 confirmed C1 findings are fixed here:
    - the BUG-188 swap after a race;
    - owned box cars hidden while the setting is ON;
    - Upgrades and Paint dead-ending on an unowned car;
    - the setting turned OFF not reaching the garage;
    - a career-car test and a QA check that could not fail.
    Many verifiers hit the usage limit, so I re-checked their findings by hand. The T5+T6 findings come in a separate T6 follow-up.
  - **For the world lane:**
    - `VehiclePlacement.StandingOn` still probes from 33 m (the open BUG-188 follow-up for race respawns, StuckRecovery and hostile placement).
    - **QA player quality:** `-quality` only works in autotest runs. A player otherwise starts at the level saved in `HKCU\Software\DefaultCompany\VEYRA CITY\UnityGraphicsQuality_h1669003810`. That value indexes the **Windows player's own list (PC_Medium, PC_High, PC_Ultra)**, because Mobile_Low and Mobile_Mid exclude Standalone. So **0 = PC_Medium**, which is what it held. The C1 run script now sets 0 before every player stage. My first chain wrote 2 (PC_Ultra) from 08:32 to 08:52. No world-lane player ran in that window: the last one ended at 08:32 at PC_Medium.

## Bugs found or fixed by the combat lane
New IDs from **BUG-250** upwards (the world lane uses BUG-192 to BUG-249). One line each, in the tracker's columns:

    | BUG-250 | <Sev.> | <Status> | <Title: what happens, cause, fix> | <Repro> | <Evidence> | <card> |


_Folded at the merge 0363e6b6a: BUG-250, BUG-182, BUG-251 (now in BUG_TRACKER)._
_Folded at the merge 256c6658a: BUG-252 (now in BUG_TRACKER)._
