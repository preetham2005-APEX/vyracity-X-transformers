# LANE_COMBAT — the combat lane's notes (veyra-combat)

The combat lane (session "veyra-combat", worktree `D:\VeyraCity-combat`, branch `feature/combat-2b`) writes **only this file** in Docs/.
At each merge, veyra-world folds it into `Docs/HANDOFF.md`, `Docs/PROJECT_STATUS.md` and `Docs/BUG_TRACKER.md`, then empties the
per-card sections below. Coordination rules, file ownership and the heavy slot: `D:\VeyraCoord\BOARD.md`.

## Handover: the combat lane's working state (2026-12-03 20:30, for the next veyra-combat session)
This section is the lane's own state, not a card to fold. The next combat session updates it or removes it.

- **Branch:** `feature/combat-2b` at the commit that adds this section, on top of fc38527e1:
  - T6c (c08d1e0ee), then veyra-world's T7 merged in (c760cf3ac).
  - C3 in six commits (ba1b44a76 to a9ba88ea4), then the C3 notes (fc38527e1).
- **Merge state:** veyra-world merged fc38527e1 into `feature/vehicle-combat` as **de915370c**.
  - Its full regression runs in `D:\VeyraCity\Logs\MERGE_C3`: started 19:51, about 75 min, ends with the line "chain all done".
  - It will fold the C3 and T6c sections below and message the result.
- **The balance decision is made.** The user said **yes** to `VehicleDurability.CarWeaponHitDamage` 4.5 → 3.5 on 2026-12-03. C3's section below still says "proposed" because it was written before that.
  - Why: the lock key lands nearly every shot, so at 4.5 one full energy cell kills a hostile in 2.9-3.8 s; the target is 6-10 s.
  - At 3.5, the balance test's model gives 6.2 s with every shot landing and 8.5 s at 90 % hits.
- **Uncommitted in this worktree: card C3b, the balance cut. Applied but not yet tested or committed:**
  - `Assets/_Veyra/Data/Combat/VehicleDurability.asset`: `TuningVersion` 3 → 4, `CarWeaponHitDamage` 4.5 → 3.5.
  - `Assets/_Veyra/Gameplay/VehicleDurabilityProfile.cs`: the same two code defaults, plus the comment and tooltip.
  - `Assets/_Veyra/Tests/EditMode/CombatEncounterTests.cs`, test `WeaponDamage_DependsOnTheTarget_AndGivesTheBriefsFightLengths`:
    - it now fires at 90 % hits and expects 6-10 s (the model gives 8.5 s);
    - a new check: even with every shot landing a kill takes at least 6 s (6.2 s), so one full cell no longer kills.
  - Nothing else reads this value (traffic, parked cars and the player's own car use other fields).
  - Never commit (local re-saves): `Assets/_Veyra/Scenes/VeyraCity_Boot.unity`, `ProjectSettings/Packages/com.unity.probuilder/Settings.json`.
  - Scripts (git-ignored):
    - `Logs/C3b/run.ps1`: a copy of `Logs/C3/run.ps1`, job "C3b"; players get `-quality PC_Medium -vsync 0`.
    - `Logs/C3b/after_merge.ps1`: waits for MERGE_C3's "chain all done" (at most 90 min), then runs EditMode, the build and the arena into `Logs/C3b/run1`.
- **Next steps, C3b:**
  1. Once MERGE_C3 has ended, start `powershell -ExecutionPolicy Bypass -File D:\VeyraCity-combat\Logs\C3b\after_merge.ps1` in the background. It goes through the heavy slot; never start Unity or the game directly.
  2. Check the results:
     - EditMode 243/243. The balance test logs "[T6] balance: the player destroys a hostile in 8.5 s of fire at 90 % hits (6.2 s with every hit)".
     - Build: 0 errors / 4 warnings.
     - Arena: 0 exceptions, and a kill takes 6 s or more under accurate fire. At 4.5, C3 run2 had 3.5, 5.8, 16.3, 3.8 and 27.8 s.
  3. Merge `feature/vehicle-combat` (with veyra-world's fold of this file) into `feature/combat-2b`.
  4. Write a C3b section below and commit the three files with the notes in one commit.
  5. Update the board row and message veyra-world "C3b ready".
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

## Bugs found or fixed by the combat lane
New IDs from **BUG-250** upwards (the world lane uses BUG-192 to BUG-249). One line each, in the tracker's columns:

    | BUG-250 | <Sev.> | <Status> | <Title: what happens, cause, fix> | <Repro> | <Evidence> | <card> |


_Folded at the merge 0363e6b6a: BUG-250, BUG-182, BUG-251 (now in BUG_TRACKER)._
_Folded at the merge 256c6658a: BUG-252 (now in BUG_TRACKER)._
_Folded at the merge 21edeb4fb: BUG-253 to BUG-258 (now in BUG_TRACKER; BUG-258's director part is still the combat lane's)._
_Folded at the merge de915370c: BUG-257 and BUG-258 fixed (now in BUG_TRACKER)._


