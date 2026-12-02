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

### T6b — T6 follow-up: review fixes, hostiles stop ramming traffic, a real fight in the arena (2026-12-02, commits c7aa919c5, 3a2242023, 8ca4031d1, notes in the next commit)
- Result: **pass, with two open bugs: BUG-257 (junctions) and BUG-258 (traffic never yields to hostiles).**
  - Tests: EditMode 236/236 (2 new tests), PlayMode 25/25.
  - Build and harness: DevMono build 0 errors / 4 warnings (the same 4 as T6), harness PASS.
  - Combat: combat check PASS (27 shots); D5 combat playtest 143 shots with 0 exceptions (firing avg 18.0 ms, p99 41.6 ms; MERGE_C1 had 18.7 / 41.6).
  - Arena (`-veyraCombatArenaTest 120`, 3 hostiles at skill 0.55):

    | arena run | engage time | kills | player shots (hits) | hostile shots (hits on the player) | player survives one hostile | hostiles with a crash over 8 m/s (worst) |
    |---|---|---|---|---|---|---|
    | MERGE_T6 | 18 s | 0 | 0 | 62 (9) | 63.8 s | 5 (21.1 m/s) |
    | MERGE_C1 | 46 s | 2 | 52 (36) | 121 (34) | 25.0 s | 4 (27.5 m/s) |
    | T6b first chain | 140 s | 1 | 21 (21) | 320 (87) | 33.3 s | 2 (13.4 m/s) |
    | T6b pass 2 (pass-run fix) | 85 s | 1 | 27 (27) | 168 (50) | 31.8 s | 2 (17.6 m/s) |

  - Every run: 0 hostile shots without a line of sight, 0 exceptions.
  - The engage time counts all three hostiles.
  - In MERGE_T6 and MERGE_C1 the player's autopilot drove at 126–172 km/h, faster than the hostiles' top speed, so they seldom caught up.
  - The hostiles' remaining crashes:
    - First chain: one at a junction (BUG-257, open), one head-on in a pass run (fixed in pass 2), one at 8.4 m/s.
    - Pass 2: two crashes with traffic cars in the hostile's lane, one at 13.8 m/s relative speed and one at 20.1 m/s that destroyed the hostile. Traffic cars never yield to a hostile (BUG-258, TrafficCar, world lane).
- Evidence:
  - `Logs/T6b/final/`: editmode.xml, playmode.xml, build.log, harness.log, combat_check.txt, combat/ and arena/ (player.log, screenshots). Its PlayMode run had one failure, fixed here: a regex still expected the old session line.
  - `Logs/T6b/playmode2/`: PlayMode 25/25 after that fix.
  - `Logs/T6b/pass2/`: EditMode, PlayMode, build and arena after the pass-run fix.
- Status row for PROJECT_STATUS: | T6b T6 follow-up | 2026-12-02 | Pass: wrecks stop firing; restored cars stop smoking; hostiles look along the next lane before pulling out and go back for oncoming cars; the arena is a fight (arena engage 85-140 s against 46 s at the C1 merge; 2 hostiles a run with a crash over 8 m/s against 4-5, worst 13-18 m/s against 21-27) | `Logs/T6b/final`, `Logs/T6b/playmode2`, `Logs/T6b/pass2` | Open: BUG-257 (hostiles take junctions at chase speed), BUG-258 (traffic never yields to hostiles). The arena caps the player's autopilot at 79 km/h |
- HANDOFF notes:
  - **Review fixes.** These come from the read-only T5+T6 review; I re-checked by hand the findings whose verifiers hit the usage limit.
    - **A destroyed hostile stops aiming and firing (BUG-254).** `OnHostileDestroyed` clears its target and `WeaponsFree`, because VehicleHealth only stops its driving.
    - **The wave is cleared at its last kill,** not `WreckClearSeconds` later, when that wreck is cleared away.
    - **The HUD never holds a despawned car for a frame.** The director builds its hostile list after `Replace`.
    - **A restored car stops smoking and burning (BUG-255).** That covers a respawn, a rival reset or a traffic car back from the pool. `VehicleHealth.Restore` calls `CombatFxPool.ReleaseEverywhere`, which frees the car's smoke and fire slots and its scorch marks in every pool.
    - **`CombatFxPool.Active` drops destroyed pools and skips hostile pools (BUG-256).** An edit-mode pool never gets OnDestroy, and domain reload is off. Hostile pools are marked by the new `AiOwned`. A hostile's shots are full 3D sounds; the player's stay at a 0.35 spatial blend.
    - **The session line counts kills apart:** `[Combat] session: N shots; hits: traffic N, cars wrecked N, people N, other bodies N, walls/road N`. Before, a kill also counted as a traffic hit, in the form "traffic N (M wrecked)". **Anything that parses the old form must change**: the CombatImpactTests and CombatPlayModeTests regexes are updated.
    - **The T6 balance test reads the shipped `Data/Combat/CombatEncounter.asset`,** which overrides the code defaults.
  - **Hostiles ramming traffic (BUG-253, `CombatAIDriver`).**
    - Cause: a kinematic traffic car moved by MovePosition reports zero velocity. So every traffic car read as stopped, and hostiles pulled out round moving cars into the oncoming lane. During an overtake they ignored what was ahead until 6 m. Pass runs, where a hostile runs past the player one lane over, pulled out without looking at all. The result was 19–27 m/s crashes into traffic in the MERGE_T6 and MERGE_C1 arenas.
    - Fix, part 1: an obstacle's speed is now `TrafficCar.Forward * Speed` for a kinematic traffic car.
    - Fix, part 2: an overtake or a pass run starts only when a cast along the next lane (`LaneShift` to the left) is clear. The cast reaches as far as an oncoming car at 15 m/s would close in (`LookRange(v + OncomingSpeed)`).
    - Fix, part 3: in the next lane it keeps looking that far. A car coming at it ends the overtake or the pass, and it goes back to its own lane.
    - Fix, part 4: while overtaking, speed stays capped at what stops behind the obstacle, at 5 m/s². The look-ahead is at least the stopping distance. The swerve bias still uses the old look-ahead, so the line is unchanged.
    - New public `CombatAIDriver.Overtaking`, next to `Passing`.
  - **Arena at city speed.** The free-roam autopilot drove the Ring at 126–172 km/h, faster than the hostiles can go, so there was no fight. While the arena runs, it caps the player car at 22 m/s (79 km/h) with a `VehicleDriver.PostProcess` filter. The filter is re-hooked after a respawn and removed at the end. The summary adds "hostiles with a crash over 8 m/s: N (worst X m/s)".
  - **Tests:**
    - `ActivePool_SkipsDestroyedAndHostilePools_AndARestoredCarStopsSmoking` (CombatSystemTests).
    - `Hostile_PullsOutOnlyIntoAClearLane_AndGoesBackForAnOncomingCar` (CombatEncounterTests). In the vehicle harness, outside the city: a car 70 m ahead in the next lane keeps the hostile behind a stopped car; with the lane clear it pulls out; a car coming at it ends the overtake.
  - **Run it:** `powershell -ExecutionPolicy Bypass -File Logs\T6b\run.ps1 -Stages arena` (needs `Builds\DevMono`).
  - **Still open:**
    - **BUG-257:** hostiles take junctions at chase speed into crossing traffic. They have no junction awareness: the side casts only steer. A fix needs a design call on chase intensity.
    - **BUG-258 (world lane, `TrafficCar`):** traffic cars yield only to the player and to other traffic, never to a hostile. Their car-following checks the other traffic cars and `player` only. So a hostile that is stopped in, or pulling into, a traffic lane is driven into at full lane speed. Fix idea: car-following treats the live hostile cars like the player. The director could keep the list.
    - Test quality, from the review: the clear-shot weapon test never exercises its raycast, and the "engaging" assertion cannot fail.
    - The arena kill line can count one hit short: the destroy event comes before the killing hit's impact event.
    - The ai-driver and rules review dimensions were never reviewed (usage limit).

## Bugs found or fixed by the combat lane
New IDs from **BUG-250** upwards (the world lane uses BUG-192 to BUG-249). One line each, in the tracker's columns:

    | BUG-250 | <Sev.> | <Status> | <Title: what happens, cause, fix> | <Repro> | <Evidence> | <card> |


_Folded at the merge 0363e6b6a: BUG-250, BUG-182, BUG-251 (now in BUG_TRACKER)._
_Folded at the merge 256c6658a: BUG-252 (now in BUG_TRACKER)._

| BUG-253 | High | Fixed (T6b, 2026-12-02) | Hostiles ram traffic at 19–27 m/s. Cause: a kinematic traffic car reports zero velocity, so `CombatAIDriver.Avoid` read every traffic car as stopped and overtook into the oncoming lane; during an overtake it ignored what was ahead until 6 m; pass runs pulled out without looking; and the look-ahead was shorter than the stopping distance. Fix: the lane speed from `TrafficCar`; the next lane checked along the road (as far as an oncoming car closes in) before an overtake or a pass run; a car coming at it ends either; the stopping limit kept while overtaking; and a look-ahead of at least the stopping distance | `-veyraCombatArenaTest 120`: "[VPhys] health Hostile_* ... crash 21.1 m/s" with a traffic_crash contact (MERGE_T6 and MERGE_C1 arena logs) | `Logs/T6b/final/arena`, `Logs/T6b/pass2/arena`, EditMode `Hostile_PullsOutOnlyIntoAClearLane_AndGoesBackForAnOncomingCar` | T6b |
| BUG-254 | Medium | Fixed (T6b, 2026-12-02) | A destroyed hostile keeps aiming and firing. Cause: VehicleHealth's Destroyed state stops only its driving, and the director left its target and `WeaponsFree` set. Fix: `OnHostileDestroyed` clears both | Found in the T5+T6 review (code reading): destroy a hostile while it holds the player in its cone | `Logs/T6b/final/arena` | T6b |
| BUG-255 | Medium | Fixed (T6b, 2026-12-02) | A restored car keeps smoking and burning (a respawn, a rival reset, a traffic car back from the pool). Cause: `VehicleHealth.Restore` never freed the car's slot in the wreck-effect pool. Fix: `CombatFxPool.ReleaseEverywhere` in Restore frees its smoke, fire and scorch marks | Wreck a car and Restore it: `Smoking` stays 1 | EditMode `ActivePool_SkipsDestroyedAndHostilePools_AndARestoredCarStopsSmoking` | T6b |
| BUG-256 | Low | Fixed (T6b, 2026-12-02) | `CombatFxPool.Active` could return a destroyed pool (an edit-mode pool never gets OnDestroy, and domain reload is off) or a hostile's pool, so a crash wreck got no smoke, and hostile shots played with the player's mostly 2D shot sound. Fix: `Active` drops destroyed pools and skips `AiOwned` ones; hostile shots are full 3D | EditMode tests after a pool was destroyed in edit mode | EditMode (same test) | T6b |
| BUG-257 | Medium | Open | Hostiles take junctions at chase speed into crossing traffic. Seen in the T6b arena: Hostile_2 hit a hatchback crossing on D5-X2600-0 at 13.4 m/s (29.8 m/s relative speed). Cause: `CombatAIDriver` has no junction awareness: it casts straight ahead (and 22° to each side only to choose a swerve side), so a crossing car is seen only once it is in front. Fix idea: near a junction, slow for a side-cast car that would reach its path first (a design call on chase intensity) | `-veyraCombatArenaTest 120`, D5 Y2150 × X2600 | `Logs/T6b/final/arena/player.log` (t=39.22) | T6b |
| BUG-258 | Medium | Open (world lane: `TrafficCar`) | Traffic cars yield only to the player and to other traffic cars, never to a hostile car. Cause: the car-following in `TrafficCar` checks the other traffic cars and `player` only. So a hostile that is stopped in, or pulling into, a traffic lane is driven into at full lane speed. Seen in the T6b pass-2 arena: riverside_88 and Hostile_3 at 20.1 m/s relative speed in the same lane, which destroyed the hostile. Fix idea: car-following treats the live hostile cars like the player (a list the encounter director keeps) | `-veyraCombatArenaTest 120`; code: the car-following block in TrafficCar.cs | `Logs/T6b/pass2/arena/player.log` (t=127.60) | T6b |
