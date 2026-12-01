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

### T6 — Enemies that fight back (2026-12-01, commits see the merge message; BUG-181)
- Result: **pass** (AI1-AI4). Final chain (`Logs/T6/final/`): EditMode 223/223, PlayMode 24/24, combat harness 14/14 PASS, Dev Mono
  build 0 errors / 4 warnings (the same 4); combat playtest (no hostiles) 143 shots, frames firing avg 20.2 / p99 33.3 / max 59.7 ms =
  idle 20.1 / 34.5 / 44.2 ms. Tested on today's D5 (T4 widths, before W1/W2).
  - **AI1 Routing**: `RoadGraph` moved from UI to the World assembly (`VeyraCity.World`, same GUID); its users already had the namespace,
    only `ActivityDataTests` gained the using. The graph is built during loading (`CombatEncounterDirector.Install`: 426 junction nodes),
    not at the first route (a 0.4 s hitch).
  - **AI2 `AI/CombatAIDriver`** (IDriverIntentSource + ICombatIntentSource, through `VehicleDriver` and the AI assist preset like every
    racer): approach on a `RoadGraph.Route` with pure pursuit and a curvature speed profile (at most one route search per frame across
    hostiles); engage on the player's own trail, holding 24-38 m behind (skill), turret out within 140 m, firing only with a line of sight
    and the player inside 24 deg, after a 0.25-0.9 s reaction, in bursts the cell pays for, with a 0.9-3.2 deg aim error (skill, applied
    by the weapon); every 8-14 s a pass run one lane over, alongside and past the player, then it eases off ahead so the player gets its
    turn; below 30 % health it breaks away once on nitro; stuck, it reverses with the wheel turned; forward sphere casts on Vehicle + world
    slow it to traffic and steer to the freer side, and it pulls out round queued cars only, slowly; throttle, brake and steering move
    smoothly. It knows only its target: hostile weapons are bound with no traffic and no walkers (never targets people; their bolts pass
    through walkers).
  - **AI3 `Gameplay/CombatEncounterDirector`**: pause menu "Fight hostiles" / "Stop the hostile fight" (free roam). Waves of 2, 3, then 4
    catalog cars with models (no S6 box cars), skill 0.35 + 0.15 a wave (max 0.95), spawned 140-260 m out (never under 120 m), out of the
    camera's view, on non-motorway roads, 9 m clear of any car, through GameFlow's `SpawnCar` with `VehicleTransformation`,
    `VehicleCombatSystem`, `VehicleHealth`, `CombatAIDriver`, nitro, dark or red paint and real headlights. Far hostiles (450 m for 6 s)
    are sent in again; stuck (4.5 s) or upside-down ones are put back on a lane when out of view; wrecks clear after 8 s. Kills pay $300 and
    40 XP x wave, a cleared wave $500 and 80 XP x wave, through the save (`SaveData.HostileKills`, `HostileDeaths`). The player's auto-aim
    gets the hostiles (`VehicleCombatSystem.ExtraTargets`, ahead of traffic, never a wreck). HUD: a health bar over each hostile in view, a
    chevron at the screen edge for each one out of view, and WAVE / KILLS / HOSTILES under the wallet. A race, the garage or the main menu
    ends the fight. Tuning: `Data/Combat/CombatEncounter.asset` v2 (in the GameDatabase).
  - **Weapon damage by target** (`VehicleDurability` v3): traffic and parked cars 25 a hit (as before), the player 3, other drivable cars
    (hostiles, race rivals) 4.5. `CombatEncounterTests.WeaponDamage_DependsOnTheTarget_AndGivesTheBriefsFightLengths` (the weapon's cell
    model): the player destroys a hostile in 7.0 s of fire at 75 % hits; the player survives 20.5 s of one hostile's fire at 50 % hits.
  - **AI4 `-veyraCombatArenaTest <s> <dir>`**: the player on the autopilot with a scripted trigger (fires while its auto-aim holds a hostile in its cone) against 3
    hostiles at skill 0.55 for 120 s, combat-test street life. Final run: hostiles 89 shots, 44 % hits, **0 without a line of sight**; the
    player **survives 23.2 s of one hostile's focused fire** (target 15-25: weapon damage over the time a hostile had a clear shot, cell
    pauses included); the player 32 shots at hostiles, 63 % hits (77 % in iteration 3); body rise at most 0.12 m (no flips or launches);
    worst AI stuck 3.8 s (limit 6); frames avg 17.2 / p99 27.4 / max 51.3 ms; 0 exceptions. Kill time: no full-health hostile fell to the
    player's fire alone in a 120 s run (hostiles approach most of the time, and some die in crashes); the weapon model gives 7.0 s at 75 %
    hits, so 6-11 s at the 63-77 % the player measured. Iterations, each with its evidence: run 1 (`Logs/T6/after/`) hostiles never
    caught up, 0 player shots, a 0.4 s first-route hitch -> graph built at load, catch-up, pass runs (`iter2/`) -> hostiles hit traffic
    at up to 49 m/s relative and one spawned on a traffic car, and the asset still held the first tuning -> spawn clearance, city top
    speed 31 m/s, 2 s look-ahead, overtaking only queued cars, asset v2 (`iter3/`: 3 shots without a line of sight from the 10 Hz sight
    check) -> the weapon itself needs a clear shot from the muzzle, spawns 125-200 m (`final/`).
- Evidence: `Logs/T6/` (`tests/`, `after/` (first build: harness, combat playtest, arena 1), `iter2/`, `iter3/`, `final/`), `Screenshots/2026-12-01_T6/`.
- Status row for PROJECT_STATUS: | T6 Enemies that fight back (BUG-181) | 2026-12-01 | ✅ Passed (EditMode 223/223, PlayMode 24/24, harness PASS, build 0 errors / 4 existing warnings; arena: 0 shots without sight, survive 23.2 s, stuck at most 3.8 s, rise at most 0.12 m) | `Logs/T6/`, `Screenshots/2026-12-01_T6/` | hostile waves in free roam (pause menu), CombatAIDriver, RoadGraph in World, weapon damage by target, hostile HUD, arena QA |
- HANDOFF notes: start a fight from the pause menu in free roam. QA: `powershell -ExecutionPolicy Bypass -File Logs\T6\run.ps1 -Stages arena`
  (or `tests`, `after`, `card`). Left: hostiles still spend most of a fight approaching (219 of 278 hostile-seconds in the final run) - spawning ahead of the
  player behind cover would start fights sooner; the arena's own autopilot gets stuck against parked cars at times; BUG-252 (world lane).

_Folded into HANDOFF, PROJECT_STATUS and BUG_TRACKER at the merge 0363e6b6a (2026-12-01): T5._

## Bugs found or fixed by the combat lane
New IDs from **BUG-250** upwards (the world lane uses BUG-192 to BUG-249). One line each, in the tracker's columns:

    | BUG-250 | <Sev.> | <Status> | <Title: what happens, cause, fix> | <Repro> | <Evidence> | <card> |

| BUG-252 | Medium | Open (world lane: ProjectSettings) | Automated player runs can sit idle at startup for minutes: Player Settings `runInBackground: 0`, and GameFlow only turns it on once the main scene runs, so a player window that opens without focus (Windows keeps focus with the app the user is in) pauses in the boot scene until it is focused. Seen 3 times on 2026-12-01 ("cells loaded in 532 s"; a 10-minute stall at the PSO warm-up line with CPU and disk idle, resumed the moment the window was activated). Fix: `runInBackground: 1`, or set it before the first scene loads when an automated flag is on the command line. Workaround in `Logs/T6/run.ps1`: focus the window for 36 s after launch | Start any QA player run while working in another app | `Logs/T5/before/combatday_hung1/`, `Logs/T6/final/combat/player.log` | T6 |

_Folded at the merge 0363e6b6a: BUG-250, BUG-182, BUG-251 (now in BUG_TRACKER)._
