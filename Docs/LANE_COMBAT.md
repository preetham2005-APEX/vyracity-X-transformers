# LANE_COMBAT — the combat lane's notes (veyra-combat)

The combat lane (session "veyra-combat", worktree `D:\VeyraCity-combat`, branch `feature/combat-2b`) writes **only this file** in Docs/.
At each merge, veyra-world folds it into `Docs/HANDOFF.md`, `Docs/PROJECT_STATUS.md` and `Docs/BUG_TRACKER.md`, then empties the
per-card sections below. Coordination rules, file ownership and the heavy slot: `D:\VeyraCoord\BOARD.md`.

## Handover: the combat lane's working state (2026-12-03 21:50, for the next veyra-combat session)
This section is the lane's own state, not a card to fold. The next combat session updates it or removes it.

- **Branch:** `feature/combat-2b` = veyra-world's `feature/vehicle-combat` at 3fa34872f (merged in as 1ebe7c17b), then C3b (the commit that writes this).
- **C3b is ready to merge** (section below); veyra-world has been told. Nothing else is uncommitted except the local re-saves that never get committed:
  `Assets/_Veyra/Scenes/VeyraCity_Boot.unity`, `ProjectSettings/Packages/com.unity.probuilder/Settings.json`.
- Scripts (git-ignored): `Logs/C3b/run.ps1` (a copy of `Logs/C3/run.ps1`, job "C3b"; players get `-quality PC_Medium -vsync 0`).
- **Other open items (combat lane):**
  - BUG-198, the combat lane's part: a hostile spawning costs 34-41 ms in Update (Dev; `D:\VeyraCity\Logs\T7\profile2\arena\player.log`, the "frames over 50 ms" line). Fix: instantiate the wave's cars ahead of time. Not started.
  - The user's next card after C3 is C2 (walkers).
  - Test gaps left from T6b:
    - the clear-shot weapon test never exercises its raycast;
    - the arena's "engaging" assertion cannot fail;
    - the arena's kill line can count one hit short.
- **Since T7:**
  - Player runs pin quality only with `-quality PC_Medium` (and `-vsync 0` for uncapped numbers). The registry pin no longer works.
  - `-veyraFrameProfile 15` logs each player-loop step's average and p95 at quit.

## Cards (T5 combat polish, T6 enemies that fight back: `Docs/BRIEF_SESSION2B.md`)
One section per card, newest first:

    ### <card> — <title> (<date>, commit <sha>)
    - Result: <pass / partial>, with the numbers (fps, hits, frame times ...).
    - Evidence: `Logs/<card>/...`, `Screenshots/<date>_<card>/...` (copied into D:\VeyraCity at the merge).
    - Status row for PROJECT_STATUS: | <card> <title> | <date> | <result> | <evidence> | <notes> |
    - HANDOFF notes: what changed, how to run it, what is left.

_Folded into HANDOFF, PROJECT_STATUS and BUG_TRACKER at the merge 0363e6b6a (2026-12-01): T5._
_Folded into HANDOFF, PROJECT_STATUS and BUG_TRACKER at the merge 256c6658a (2026-12-01): T6._
_Folded into HANDOFF, PROJECT_STATUS and BUG_TRACKER at the merge b6cc3e909 (2026-12-02): C1._
_Folded into HANDOFF, PROJECT_STATUS and BUG_TRACKER at the merge 21edeb4fb (2026-12-02): T6b._
_Folded into HANDOFF, PROJECT_STATUS and BUG_TRACKER at the merge de915370c (2026-12-03): T6c, C3._

### C3b — Balance cut: a hostile takes ~29 of the player's hits, not ~22 (2026-12-03, the commit that adds this section, on the merge 1ebe7c17b)
- Result: **pass.**
  - The change (the user's yes, 2026-12-03): `VehicleDurability.CarWeaponHitDamage` 4.5 → 3.5 and `TuningVersion` 3 → 4, in the asset and the code defaults.
    Nothing else reads the value (traffic, parked cars and the player's own car have their own fields).
  - Why: the C3 lock key lands nearly every shot, so at 4.5 one full energy cell killed a hostile in 2.9-3.8 s; the brief asks 6-10 s.
  - `Logs/C3b/run1` (on 1ebe7c17b, players `-quality PC_Medium -vsync 0`):
    - EditMode 243/243. The balance test now fires at 90 % hits and logs "[T6] balance: the player destroys a hostile in 8.6 s of fire at 90 % hits
      (6.3 s with every hit); the player survives 20.5 s of one hostile's fire at 50 %". New check: with every shot landing a kill still takes ≥ 6 s,
      so one full cell no longer kills.
    - DevMono build 0 errors / 4 warnings (the same 4).
    - Arena (`-veyraCombatArenaTest 120`), against C3 run2 at 4.5:

      | | C3 run2 (4.5) | C3b run1 (3.5) |
      |---|---|---|
      | hostiles destroyed in 120 s | 5 | 3 |
      | hits per kill | 19-22 | 28 |
      | trigger time per kill | 3.5, 5.8, 16.3, 3.8, 27.8 s | 5.0, 16.2, 7.7 s |
      | player: shots at hostiles, accuracy | 197, 62 % | 108, 80 % |
      | player deaths | 2 | 0 |
      | hostiles: hits on the player | 21 % | 30 % |
      | the player survives one hostile's focused fire | 39.4 s | 28.1 s |

    - The fastest kill (5.0 s) sits under the model's 6.3 s. The arena's clock (`UnderFire`) counts only the time the trigger is held on a locked
      hostile in the cone; the energy cell recharges in the gaps between locks, while the model fires without a break. 28 is the arena's known
      one-short count (29 hits are needed).
    - 0 shots without a line of sight, max AI stuck 1.0 s, 1 hostile crash over 8 m/s (13.7 m/s), 0 exceptions.
    - Frames avg 13.8 ms, p99 24.5 ms, max 63 ms. The frames over 50 ms are at boot (63 ms) and at the wave-2 spawn (53, 54 ms: BUG-198).
- Evidence: `Logs/C3b/run1/` (editmode.xml, build.log, arena/player.log), `Screenshots/2026-12-03_C3b/` (the arena's 8 shots).
- Status row for PROJECT_STATUS: | C3b Balance cut: CarWeaponHitDamage 4.5 → 3.5 | 2026-12-03 | Pass: EditMode 243/243 (a kill takes 8.6 s at 90 % hits, 6.3 s with every hit), build 0 errors / 4 warnings, arena 3 kills at 28 hits (5.0 / 16.2 / 7.7 s of trigger; was 19-22 hits, 3.5-27.8 s), 0 exceptions | `Logs/C3b/run1`, `Screenshots/2026-12-03_C3b` | VehicleDurability v4 |
- HANDOFF notes: a hostile or race rival now takes ~29 of the player's hits (was ~22); one full cell no longer kills. The player's survival
  (28.1 s in the arena, 20.5 s in the model) is `PlayerWeaponHitDamage`, unchanged. Re-run: `Logs\C3b\run.ps1 -Stages editmode,build,arena -Out <dir>`.

## Bugs found or fixed by the combat lane
New IDs from **BUG-250** upwards (the world lane uses BUG-192 to BUG-249). One line each, in the tracker's columns:

    | BUG-250 | <Sev.> | <Status> | <Title: what happens, cause, fix> | <Repro> | <Evidence> | <card> |


_Folded at the merge 0363e6b6a: BUG-250, BUG-182, BUG-251 (now in BUG_TRACKER)._
_Folded at the merge 256c6658a: BUG-252 (now in BUG_TRACKER)._
_Folded at the merge 21edeb4fb: BUG-253 to BUG-258 (now in BUG_TRACKER; BUG-258's director part is still the combat lane's)._
_Folded at the merge de915370c: BUG-257 and BUG-258 fixed (now in BUG_TRACKER)._


