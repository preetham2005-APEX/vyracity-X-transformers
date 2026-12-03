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

### C3 — A 360° roof turret with free aim, and a camera that follows the aim (2026-12-03, commits ba1b44a76, 727af7eb9, c17307ad6 (controls JSON), f2faf9754 (PlayerDriverInput), 517e41fcd (GameFlow), a9ba88ea4, on the T7 merge c760cf3ac, notes in the next commit)
- Result: **pass. The player is now too strong in the arena (see Balance); a tuning fix is proposed, not applied.**
  - Before (checked): `CombatFormProfile.MaxYawDeg` 35, `AutoAimConeDeg` 12 round the car's nose, no aim input. You aimed by steering.
  - `Logs/C3/run2` (C3 on e473e1c00 + T6c):
    - EditMode 242/242 (4 new tests), PlayMode 25/25.
    - DevMono build 0 errors / 4 warnings (the same 4 as T6).
    - Harness PASS: weapon tick avg 0.0097 ms (T6b 0.0098; run1's 0.0163 was noise), 0 bytes allocated over 200 ticks. Combat check PASS (27 shots).
  - `Logs/C3/run3` (after merging T7, c760cf3ac; players pinned with `-quality PC_Medium -vsync 0`): EditMode 243/243 (with T7's QualityTierTests), PlayMode 25/25, DevMono build 0 errors / 4 warnings, turret QA PASS on every check (within a shot of run2; the player log shows PC_Medium, vSync 0 as pinned), 0 exceptions.
  - Turret QA (`-veyraTurretTest`, run2):
    - Targets at 0/90/180/270°, 25 m out: each PASS. The turret settles within 1.6° of the bearing. 7-12 hits on each target, 0 on the others, 0 on the car itself, 0 shots through the hull, camera 0° off the aim.
    - Lock key, next-target key and release: PASS.
    - Driving clip: 211 frames at 30 fps, at about 50 km/h. It fires sideways in 27 frames and backwards in 85. 28 of 29 shots hit the targets.
    - 0 exceptions.
  - Camera tour (run1): 0 frames within 0.2 m of the own car (20 per view).
  - Frame time, combat playtest (D5, 140-150 shots per run):

    | run | firing avg / p99 | not firing avg / p99 |
    |---|---|---|
    | T6b final | 18.0 / 41.6 ms | 17.8 / 34.7 ms |
    | C3 run1 | 14.4 / 26.9 ms | 14.6 / 28.9 ms |
    | C3 run2 | 16.2 / 34.7 ms | 16.0 / 27.8 ms |

    Firing costs at most 0.2 ms on average within a run. Runs differ by up to 2 ms either way, with the laptop's state.
  - Arena (`-veyraCombatArenaTest 120`, run2; the scripted player now aims with the lock key):
    - 5 hostiles destroyed in 120 s (T6b and T6c runs: 1).
    - Time under fire per kill: 3.5, 5.8, 16.3, 3.8 and 27.8 s (19-22 hits each).
    - The player: 197 shots at hostiles, 62 % hits. By turret bearing: 50 ahead, 4 beside, 143 behind (before C3 a hostile behind could not be shot).
    - The player died twice (T6b and T6c runs: 1-2).
    - Hostiles: 21 % hits, 0 shots without a line of sight. 1 hostile crash over 8 m/s (9.1 m/s). 20.0 s held back for crossing traffic.
    - Frames avg 18.5 ms, p99 34.7 ms. 0 exceptions.
  - **Balance: the player became too strong.**
    - C3 changed no damage, fire rate or energy cell. The balance test still gives 7.0 s to kill a hostile at 75 % hits.
    - But the lock key lands 9-10 shots in 10 while a hostile is in sight. A full cell (25 shots) then kills in 2.9-3.8 s, about half the 6-10 s target.
    - Proposed fix (needs the user's yes): `VehicleDurability.CarWeaponHitDamage` 4.5 → 3.5. A full cell then no longer kills a hostile.
    - Kill times with the cell model (the balance test's `FireUntil`):

      | CarWeaponHitDamage | all hits | 90 % hits | 75 % hits |
      |---|---|---|---|
      | 4.5 (now) | 2.9 s | 3.1 s | 7.0 s |
      | 4.0 | 3.1 s | 5.4 s | 10.1 s |
      | 3.5 | 6.2 s | 8.5 s | 13.9 s |
      | 3.0 | 10.1 s | 13.2 s | 18.6 s |

      With 3.5, the balance test would measure accurate fire at 90 % hits instead of 75 %.
- Evidence:
  - `Logs/C3/run1/`: build, turret QA, camera tour, combat playtest, harness.
  - `Logs/C3/run2/`: every stage before T7 (EditMode, PlayMode, build, harness, combat, arena, turret).
  - `Logs/C3/run3/`: after merging T7 (EditMode, PlayMode, build, turret).
  - `Screenshots/2026-12-02_C3/`: turret_000/090/180/270.png, clip_f060_side.png, clip_f120_behind.png, turret_drive_and_shoot.gif (the clip, 211 frames), camera_tour_street.png, camera_tour_pad.png.
  - `Screenshots/2026-12-03_C3/`: the four bearing shots from run3.
- Status row for PROJECT_STATUS: | C3 360° roof turret with free aim + aim camera | 2026-12-03 | Pass: shots at 0/90/180/270° hit with 0 self-hits; sideways and backwards fire while driving; camera tour 0 own-car frames; frame time unchanged. Player too strong in the arena (kills in 3-4 s with the lock): damage cut proposed | `Logs/C3/run1`, `run2`, `run3`; `Screenshots/2026-12-02_C3`, `Screenshots/2026-12-03_C3` | weapon tick unchanged (0.0097 ms) |
- HANDOFF notes:
  - **Controls** (controls JSON and the controls help screen):
    - The mouse aims and never steers. The right stick aims.
    - T or L3 locks the nearest target in any direction; press it again to release.
    - Z / B (D-pad left / right) cycle the lock round the car.
    - The cursor is locked and hidden while you drive in free roam (`GameFlow.UpdateCursor`, the user's choice). It comes back in menus, the map and pause.
  - **Aim** (`VehicleCombatSystem`): the aim is a world heading plus a raise.
    - It returns to the nose 1.5 s (`AimHoldSeconds`) after the last aim input, with the trigger released and no lock.
    - A lock makes the aim follow the target.
    - Auto-aim and lead aim work in the cone round the aim (`AimDirection`), not round the nose.
    - AI never aims, so a hostile's aim stays its nose and its own cone (`CombatEncounterProfile`) is unchanged.
    - `CombatIntent` (Core) gained `AimDelta`, `LockNearest` and `CycleTarget`.
  - **Turret**:
    - `MaxYawDeg` 180 means all the way round. Traverse and elevation run at `SlewDegPerSec` 220°/s. `CombatForm_Assault` is now tuning v5.
    - Hull guard: `HullBlocks` casts each barrel's ray against the car's own colliders over 8 m. `ClearPitch` raises the barrels in 2° steps where the hull is in the way. A shot is held while a barrel still crosses the hull.
    - Recoil and the muzzle flash follow the barrel (`CombatTurretRig.BarrelRay`).
  - **Camera** (`ChaseCamera.Aiming` / `AimDirection`, combat form only):
    - It orbits to the aim's heading in 0.3 s and eases back in 0.8 s.
    - Look-back wins. The bonnet view stays forward. Camera collision is unchanged (static geometry only).
  - **HUD**: the reticle and the hit and kill markers sit at the aim point. An amber tick round the speedometer shows the turret's direction.
  - **QA**:
    - `-veyraTurretTest` (`TurretScenario`): the runway pad, 4 kinematic targets 25 m out at 0/90/180/270°, the lock keys, then a 7 s driving clip.
    - It writes `turret_test.txt`, `turret_*.png` and `clip_f*.png` to `-veyraQaDir`, and exits 0 (pass), 1 (a failed check) or 2.
    - The arena's scripted player aims with the lock key: the nearest hostile, taken again every 0.5 s. Its "passes" line adds the player's shots at hostiles by turret bearing.
  - **Left**:
    - The balance decision above.
    - BUG-198, the combat lane's part: a hostile spawning costs 34-41 ms in Update (Dev). Instantiating the wave's cars ahead of time would remove it.

### T6c — Hostiles slow for crossing traffic at junctions (BUG-257); traffic yields to hostiles (BUG-258, the director's part) (2026-12-03, commit c08d1e0ee, notes with C3's)
- Result: **pass.**
  - T6c's own runs, on 32880d16a:
    - EditMode 237/237 (1 new test), PlayMode 25/25.
    - DevMono build 0 errors / 4 warnings. Run 1 had a fifth: UAC1009 for the new MonoBehaviour field `Traffic`. It is a property now.
  - On the merged base e473e1c00 with C3 on top (`Logs/C3/run2`): EditMode 242/242, PlayMode 25/25, build 0 errors / 4 warnings, 0 exceptions. Its arena is the last row below; that player also aims with C3's lock key, so it fights more.
  - Arena (`-veyraCombatArenaTest 120`, 3 hostiles at skill 0.55, the player held to 79 km/h):

    | arena run | engage time | held back for crossing traffic | hostiles with a crash over 8 m/s (worst) | HostileAI avg |
    |---|---|---|---|---|
    | T6b final | 140 s | (none) | 2 (13.4 m/s) | 0.37 ms |
    | T6b pass 2 | 85 s | (none) | 2 (17.6 m/s) | 0.35 ms |
    | T6c run 1 | 77 s | 22.4 s | 1 (9.3 m/s, into a tree trunk 9 m off the road) | 0.44 ms |
    | T6c run 2 | 38 s | 32.1 s | 1 (9.8 m/s) | 0.45 ms |
    | T6c + C3 (C3 run2) | 51 s | 20.0 s | 1 (9.1 m/s) | 0.32 ms |

  - Every run: 0 exceptions, 0 hostile shots without a line of sight.
  - Engage time swings with the autopilot's route and stops (38-140 s over these four runs). The crash count is the measure.
- Evidence:
  - `Logs/T6c/run1/`: EditMode, PlayMode, build (with the UAC1009 warning), arena.
  - `Logs/T6c/run2/`: after the fix, EditMode, PlayMode, build, arena.
  - `Logs/C3/run2/`: the merged base with BUG-258's director part.
- Status row for PROJECT_STATUS: | T6c Hostiles yield at junctions (BUG-257) + traffic yields to hostiles (BUG-258 director part) | 2026-12-03 | Pass: 1 hostile crash over 8 m/s per arena, down from 2 in T6b and 4-5 before; hostiles hold back 22-32 s a run for crossing traffic | `Logs/T6c/run1`, `Logs/T6c/run2`, `Logs/C3/run2` | HostileAI +0.08 ms |
- HANDOFF notes:
  - **`CombatAIDriver.CrossingLimit` (public static, pure)** takes each traffic car at its heading and speed. If it and the hostile would come within 4.5 m of each other inside 4 s, the hostile's speed is capped so it stops 6 m short of where that happens (at 5 m/s²).
  - It ignores:
    - cars within 30° of the hostile's line, in its own lane or the next (`Avoid`'s job);
    - cars behind or over 150 m away;
    - cars that pass clear.

    So a hostile still runs an empty red light; it yields only when a crossing car would meet it.
  - **Wiring:** `CombatAIDriver.Traffic` (`TrafficSystem.Cars`) is set by the director at spawn. `YieldingToCrossing` is exposed per step. The arena's "passes" line adds "N s held back for crossing traffic".
  - **Cost:** HostileAI averages 0.44-0.45 ms in T6c's own runs, against 0.35-0.37 in T6b (0.32 ms in C3 run2, where hostiles die sooner). Each hostile reads about 64 traffic cars per physics step; far and behind cars are rejected before any square root.
  - **Known limit:** a hostile turning through a junction may slow for traffic on the road it turns into. The prediction assumes it drives straight on.
  - **BUG-258, the director's part** (the world lane's hook is c184fd6e4):
    - Each hostile goes into `TrafficSystem.YieldTo` at spawn and leaves it in `Despawn`. Every exit comes through `Despawn`: a cleared wreck, too far, a failed placement, the end of the fight.
    - A wreck stays listed until it is cleared, so traffic stops behind it instead of driving into it.
    - A car destroyed from outside is swept out (`RemoveAll(null)`).

## Bugs found or fixed by the combat lane
New IDs from **BUG-250** upwards (the world lane uses BUG-192 to BUG-249). One line each, in the tracker's columns:

    | BUG-250 | <Sev.> | <Status> | <Title: what happens, cause, fix> | <Repro> | <Evidence> | <card> |


_Folded at the merge 0363e6b6a: BUG-250, BUG-182, BUG-251 (now in BUG_TRACKER)._
_Folded at the merge 256c6658a: BUG-252 (now in BUG_TRACKER)._
_Folded at the merge 21edeb4fb: BUG-253 to BUG-258 (now in BUG_TRACKER; BUG-258's director part is still the combat lane's)._

| BUG-257 | Medium | Fixed (T6c, 2026-12-03) | Hostiles take junctions at chase speed into crossing traffic. Seen in the T6b arena: Hostile_2 hit a hatchback crossing on D5-X2600-0 at 13.4 m/s (29.8 m/s relative speed). Cause: `CombatAIDriver` has no junction awareness: it casts straight ahead (and 22° to each side only to choose a swerve side), so a crossing car is seen only once it is in front. Fix idea: near a junction, slow for a side-cast car that would reach its path first (a design call on chase intensity). Fix (T6c): `CombatAIDriver.CrossingLimit` takes each traffic car at its heading and speed; if it and the hostile would come within 4.5 m inside 4 s, the hostile slows to stop 6 m short. Cars in its own lane or the next stay `Avoid`'s job, so an empty red light is still run. Arenas since: 1 hostile crash over 8 m/s each (9.1-9.8 m/s), from 2 in T6b | `-veyraCombatArenaTest 120`, D5 Y2150 × X2600 | `Logs/T6b/final/arena/player.log` (t=39.22); the fix: `Logs/T6c/run1`, `Logs/T6c/run2`, `Logs/C3/run2` | T6b |
| BUG-258 | Medium | Fixed (2026-12-03: the world lane's `TrafficSystem.YieldTo`, c184fd6e4; the combat lane's part in T6c: the encounter director adds each hostile at spawn and removes it in `Despawn`, which every exit goes through; a wreck stays listed until it is cleared) | Traffic cars yield only to the player and to other traffic cars, never to a hostile car. Cause: the car-following in `TrafficCar` checks the other traffic cars and `player` only. So a hostile that is stopped in, or pulling into, a traffic lane is driven into at full lane speed. Seen in the T6b pass-2 arena: riverside_88 and Hostile_3 at 20.1 m/s relative speed in the same lane, which destroyed the hostile. Fix idea: car-following treats the live hostile cars like the player (a list the encounter director keeps) | `-veyraCombatArenaTest 120`; code: the car-following block in TrafficCar.cs | `Logs/T6b/pass2/arena/player.log` (t=127.60); the fix: `Logs/C3/run2` (arena, 0 exceptions) | T6b |

