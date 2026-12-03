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


