# VEYRA CITY — how to play it and improve it (roadmap)

Written 2026-11-15 after reading a GitHub ZIP copy of the project in OneDrive and checking this PC. Since 2026-11-16
everything for the game is on D: (see "Where everything is" below), and this roadmap lives in `D:\VeyraCity\Docs`.
Each step is small and ends with a **Done when** check. Do them in order; don't skip a check.

### Where everything is (all on D:, 2026-11-16)

| What | Where | Found by |
|---|---|---|
| The project (git clone) | `D:\VeyraCity` | the folder that holds `Tools\` |
| Unity 6000.6.8f1 + Windows Build Support (IL2CPP) | `D:\Unity\Editors\6000.6.8f1` | `VEYRA_UNITY` |
| Unity package cache / Asset Store cache | `D:\Unity\Cache\upm` / `D:\Unity\Cache\AssetStore` | `UPM_CACHE_ROOT` / `ASSETSTORE_CACHE_PATH` (from the next Unity start) |
| Blender 5.2.4 LTS (portable; its settings stay in its `portable` folder) | `D:\Blender\blender-5.2.4-windows-x64` | `VEYRA_BLENDER` |
| Temp files of the project's tools | `D:\Temp` | `veyra_paths.cmd` (`\Temp` on the project's drive) |
| Unity Hub's unneeded 6000.6.9f1 downloads (5.1 GB) | moved to the Recycle Bin (2026-11-16) | empty the Recycle Bin to free the space |

What is still on C:, and why:
- **Unity Hub 4.0.0 and Unity CLI 1.0.0** (0.2 GB): Microsoft Store-style apps in `C:\Program Files\WindowsApps`. If you
  want them on D:, use Settings → Apps → Installed apps → Unity Hub (and Unity CLI) → ⋯ → **Move** (Windows offers it
  for most such apps).
- **Hub settings and your Unity sign-in** (`%APPDATA%\UnityHub`, 0.35 GB) and Unity's licence and small settings
  (`%LOCALAPPDATA%\Unity`): Unity always keeps these in your user profile.
- **Two Unity settings only you can change** (both default to C:): in Unity, Edit → Preferences → GI Cache → tick
  "Custom cache location" and choose `D:\Unity\Cache\GiCache` (it can grow to 10 GB); in Unity Hub, Settings → Installs
  → Downloads location → `D:\Unity\Downloads`.
- **Windows' page file** (`C:\pagefile.sys`) grew to 12.5 GB during the first import; a system-managed page file
  usually shrinks after a restart.
- General tools that other programs use too: Git, Python, Visual Studio 2019 Build Tools.
- The old OneDrive copy and the two ZIPs are in the **Recycle Bin** (A6).

---

## 1. What this project is

- An original open-world driving game in **Unity 6.6 (exact version `6000.6.8f1`)** with URP.
- Fictional Veyra City, 8 × 6 km, 8 districts, streamed in 48 one-km cells.
- Already in the code: car physics at 100 Hz with assists, 29 cars, nitro (3 modes), 16 race routes, AI racers,
  traffic, garage/dealership/upgrades/paint, career, world map, day–night cycle, rain, an in-game Settings menu.
- Its own build and test tools (`Tools\build_dev.cmd`, `Tools\run_autotest.cmd`, `Tools\verify_run.ps1`).
- State on 2026-11-15 (from `Docs/PROJECT_STATUS.md`): playable prototype. Release build passes the correctness
  checks, but **fails performance** (frame hitches, BUG-170) and still has driving blockers (BUG-001, BUG-050).

## 2. Why you can't play it from this folder yet

| # | Problem found | Effect |
|---|---|---|
| 1 | This folder is a **GitHub "Download ZIP"** (no `.git`). The repo stores scenes, textures, models and the generated world in **Git LFS**, and a ZIP only contains ~130-byte pointer files: **27,688 of the ~32,500 files here are such placeholders**. The whole folder is about **52 MB**; a real player build alone is 2.3 GB. | Every scene (`VeyraCity.unity`, `PhysicsTestTrack.unity`, …) is an empty pointer. Unity would open with nothing to play and pink materials. **Fixed 2026-11-15 (A4):** the real project is cloned to `D:\VeyraCity` with all LFS files. |
| 2 | The folder is inside **OneDrive**. | `CLAUDE.md` forbids it. Unity's `Library` folder (tens of GB) would sync to the cloud and lock files. **Fixed (A4):** the clone `D:\VeyraCity` is outside OneDrive. |
| 3 | The build scripts are hard-wired to **`E:\VeyraCity`**, **`E:\Unity\Editors\6000.6.8f1`** and **`E:\Temp`**. This PC has **no E: drive**. | `build_dev.cmd`, `build_release.cmd`, `run_autotest.cmd` and `verify_run.ps1` fail at once. **Fixed by E0.1, E0.1b and E0.1c:** no script in `Tools/` and no game code needs `E:` any more (copied into the clone with step A4b). |
| 4 | **C: has 16 GB free** (4 GB when this roadmap was started). D: has 165 GB free after the clone and Unity. | Unity Hub, Visual Studio and Unity caches install to C: by default and will run out of space. |
| 5 | **Not installed:** Visual Studio 2022, GitHub CLI. **Installed:** Git, Git LFS, Python 3.13, Unity Hub 4.0.0, Unity CLI 1.0.0, **Unity 6000.6.8f1 + IL2CPP** (B2), **Blender 5.2.4 LTS** (on D:), Visual Studio 2019 Build Tools (a C# compiler, without the Unity workload). | **Fixed 2026-11-16 (B1, B2):** the project can be opened in Unity (C1). Visual Studio is only needed for C# debugging and Release IL2CPP builds. |
| 6 | This PC: **RTX 3050 Laptop (4 GB VRAM)**, i5-12450H, 16 GB RAM. The project targets an RTX 4070 at 1440p. | Plan on **1080p, Medium graphics, traffic off** at first. |

---

## 3. Tools you need

| Tool | Why | Status on this PC |
|---|---|---|
| Git for Windows | get the real project | ✅ installed |
| Git LFS | download the scenes and art | ✅ installed and set up (Git for Windows does it) |
| Unity Hub | install Unity, sign in for the free Personal licence | ✅ 4.0.0, signed in, Personal licence active |
| Unity CLI (`unity`) | installs editors from the command line (Hub 4 no longer does) | ✅ 1.0.0 |
| Unity **6000.6.8f1** (revision `237b6593792b`) + **Windows Build Support (IL2CPP)** module | open, play and build the game; the version must match `ProjectSettings/ProjectVersion.txt` | ✅ in `D:\Unity\Editors\6000.6.8f1` (accept its terms on first open) |
| Visual Studio 2022 Community: workloads **"Game development with Unity"** and **"Desktop development with C++"** | C# editing/debugging (`.vsconfig`); C++ is needed for Release IL2CPP builds | ❌ install (JetBrains Rider also works) |
| Python 3 | the scripts in `Tools/` (data, reports, licence gate) | ✅ installed |
| Blender 5.2 LTS | only for making new 3D art (`Tools/Blender/*.py`) | ✅ 5.2.4 LTS, portable, in `D:\Blender` (`VEYRA_BLENDER`) |
| GitHub CLI (`gh`) | pull requests, issues | optional |

The project's own tools (once set up):

| Tool | What it does |
|---|---|
| `Tools\build_dev.cmd` | builds the fast Development player → `Builds\DevMono\VeyraCity.exe` (close the Editor first) |
| `Tools\build_release.cmd` | builds the optimised Release player (IL2CPP) → `Builds\Release\VeyraCity.exe` |
| Editor menu **Veyra › Build** | the same two builds from inside Unity |
| `Tools\run_autotest.cmd [route] [seconds] [build]` | an autopilot drives a route and writes `Logs\stats.json` + `Logs\player.log`. Routes: `R_SMOKE`, `R_BRIDGES`, `R_DOWNTOWN_NIGHT` |
| `Tools\verify_run.ps1` | reads that run and prints PASS/FAIL per rule (crashes, falls, invisible walls, pink materials, FPS) |
| `Tools\veyra_paths.cmd` (E0.1) | finds the project, Unity and the temp folder for the three `.cmd` scripts. Every other script in `Tools/` follows the same rules (E0.1b). Override with the environment variables `VEYRA_PROJECT`, `VEYRA_UNITY`, `VEYRA_TEMP`, `VEYRA_BLENDER` (blender.exe) and `VEYRA_DESIGN_REPO` (the read-only design repo), e.g. `setx VEYRA_UNITY "D:\Unity\Editors\6000.6.8f1\Editor\Unity.exe"` |
| Editor menu **Veyra › Review › Capture All Cameras Now** | 18 screenshots from fixed review cameras + a contact sheet (your before/after evidence) |
| Editor menu **Veyra › World › Distribute To Cells** | regenerates the 48 streaming cell scenes (the build runs it for you) |
| Editor menu **Veyra › Data › Validate Data** | checks the world data |
| **Window › General › Test Runner** | EditMode/PlayMode unit tests |

---

## 4. Phase A — Get the real project onto D: (A3–A6 done; A1 and A2 optional now)

**A1. Free up C:.** Get C: to at least 25 GB free (Disk Cleanup → "Clean up system files", empty Downloads/Recycle Bin,
move big personal files to D:).
*Done when:* File Explorer shows ≥ 25 GB free on C:.

**A2. (Optional, you can skip it.)** The project's own older docs and its `CLAUDE.md` use `E:\VeyraCity`. Since
E0.1–E0.1c nothing in the project needs an `E:` drive, and this roadmap uses `D:\VeyraCity` everywhere. Only if you
want those old `E:\` paths to work, map `E:` to D: in a normal Command Prompt (programs run as administrator, such as
some installers, won't see it):

```bash
subst E: D:\
```

To keep it after a restart, save that line as `map_e.cmd` and put the file in the folder that opens with
`Win + R` → `shell:startup`.

**A3. ✅ Found the original GitHub repo:** https://github.com/preetham2005-APEX/vyracity-X-transformers (public, one
branch, `main`). Both ZIPs on the Desktop were made from its commit `a86607b`, the newest one on 2026-11-15, so this
OneDrive copy is exactly that commit plus the E0.1–E0.1c fixes. A ZIP can never contain the LFS files.

**A4. ✅ Cloned 2026-11-15 to `D:\VeyraCity`**, outside OneDrive. It took about 1 hour: 1 minute for the 123 commits,
then 52 minutes for the LFS files at about 1 MB/s. All 27,688 LFS files are real files now (27,104 unique objects,
3.3 GB) and none is left as a pointer; `Assets\_Veyra\Scenes\VeyraCity.unity` is 178 MB; the clone takes 6.5 GB on D:.
Unity's `Library` folder will add much more on the first open.

Right after cloning, `git status` already shows one modified file, `Assets/_Veyra/World/WorldEnvironment.cs`. That is
only line endings: upstream committed it with mixed line endings and Git normalises them. The content is identical
(`git diff --ignore-cr-at-eol` shows nothing); committing it once (A4b) makes it go away.

To clone it again somewhere else (Git LFS must be set up; Git for Windows does that by default, otherwise run
`git lfs install` once):

```bash
git clone https://github.com/preetham2005-APEX/vyracity-X-transformers.git D:\VeyraCity
```

```bash
git -C D:\VeyraCity lfs pull
```

If you see *"This repository is over its data quota"*, the owner's GitHub LFS storage is full; they must add a data pack
or send you the project another way (for example a zipped copy **of their working folder**, not the GitHub ZIP).

**A4b. ✅ Fixes copied in 2026-11-15 and committed 2026-11-16** on the branch `setup/portable-paths` (local only, not
pushed; `main` is unchanged). The 34 files changed by E0.1, E0.1b and E0.1c (listed in
section 8) and the new `Tools/veyra_paths.cmd` went from the OneDrive copy into `D:\VeyraCity`. Before copying, each
file's committed version in the clone was checked to be byte-identical to the ZIP's original; afterwards `git diff`
showed exactly those changes and nothing else. In the same step this roadmap went into `D:\VeyraCity\Docs`, and the
SEC-002 finding (E0.2) went into `Docs/BUG_TRACKER.md` and `Docs/PROJECT_STATUS.md`. The commit holds 39 files:
- 37 modified: the 34 fixes, the 2 tracker docs and `WorldEnvironment.cs` (line endings only, see A4);
- 2 new: `Tools/veyra_paths.cmd` and `Docs/PLAY_AND_IMPROVE_ROADMAP.md`.

Left out of it on purpose: `AGENTS.md` (the file kept from the OneDrive copy, A6; yours to keep or delete) and the
settings files Unity re-saves by itself while it runs: so far `Assets/Settings/UniversalRenderPipelineGlobalSettings.asset`
(it dropped 18 stale render-pipeline references), `ProjectSettings/VFXManager.asset` and
`ProjectSettings/Packages/com.unity.probuilder/Settings.json`. Commit those separately once you have looked at them.
For reference, the setup commit was made like this (a branch, the same habit as the Phase E loop):

```bash
git -C D:\VeyraCity switch -c setup/portable-paths
```

```bash
git -C D:\VeyraCity add Tools Assets/_Veyra/Editor/CarImportTools.cs Assets/_Veyra/World/Testing/RayDumpDiagnostic.cs Assets/_Veyra/World/WorldEnvironment.cs Docs/BUG_TRACKER.md Docs/PROJECT_STATUS.md Docs/PLAY_AND_IMPROVE_ROADMAP.md
```

```bash
git -C D:\VeyraCity commit -m "Setup: portable paths (E0.1-E0.1c), SEC-002 status, play-and-improve roadmap"
```

*Done when:* `git -C D:\VeyraCity status` lists only `AGENTS.md` and settings files that Unity re-saved itself. ✅

**A5. Create the temp folder** (optional: since E0.1 and E0.1b the scripts create it when it is missing; it is `\Temp`
on the project's drive, so `D:\Temp`):

```bash
mkdir D:\Temp
```

**A6. ✅ OneDrive copy retired 2026-11-16.** A check first confirmed nothing unique was left in it: its 34 changed
files, `Tools/veyra_paths.cmd` and this roadmap were byte-identical in `D:\VeyraCity`, every other file was unchanged
from the ZIP (which the clone has), and the one file found only there, `AGENTS.md`, was copied to `D:\VeyraCity`. Then
the folder's contents and both ZIPs went to the **Recycle Bin** (restorable; empty it when you are sure). Only the empty
folder `OneDrive\Desktop\vyracity-X-transformers-main` is left, because the Claude app had it open; delete it after
closing that Claude session.

## 5. Phase B — Install the tools (B1 and B2 done 2026-11-16)

**B1. ✅ Unity Hub 4.0.0 installed and signed in** (2026-11-15). You installed it as a Microsoft Store-style (MSIX)
app, and `unity license` shows an active **Unity Personal** licence. Its editor install folder is now `D:\Unity\Editors`.
(On the original PC, builds stopped with exit code 198 when the Hub sign-in lapsed; if that happens, sign in again.)

**B2. ✅ Unity 6000.6.8f1 with Windows Build Support (IL2CPP) installed** in `D:\Unity\Editors\6000.6.8f1` (9.4 GB,
2026-11-16). `unity editors verify 6000.6.8f1` reports the editor and the IL2CPP module as ok, and `Unity.exe` reports
version `6000.6.8f1_237b6593792b`. Hub 4 no longer installs editors from the command line, so this used Unity's own
command-line tool, the **Unity CLI** (`unity`, version 1.0.0, installed with `winget install --id Unity.CLI`). On
another PC the same steps are:

```bash
unity install-path --set D:\Unity\Editors
```

```bash
unity install 6000.6.8f1 --changeset 237b6593792b --module windows-il2cpp
```

Lessons from this install:
- Have **at least 12 GB free on C:** before starting. The editor installer is cached on C: (3.7 GB) and unpacks about
  8 GB of temporary files there while it runs; both are removed when it finishes.
- Stay at the PC and click **Yes** on the Windows permission prompts (one for the editor, one for the module).
- Unity Hub started installing **6000.6.9f1** by itself (the "recommended" editor, with WebGL Support and the
  documentation) as soon as an install folder was set. The project needs exactly 6000.6.8f1, and that install failed
  for lack of space. Its 5.1 GB of downloads were moved off C: to `D:\Temp\UnityHub-6.9f1-downloads` during the
  install; delete that folder unless you want 6.9f1, and dismiss the failed 6.9f1 entry in Hub.

`VEYRA_UNITY` is set (with `setx`, so every new Command Prompt sees it) to
`D:\Unity\Editors\6000.6.8f1\Editor\Unity.exe`, because the build scripts only look in `E:\Unity\Editors` and Hub's
default `C:\Program Files\Unity\Hub\Editor` by themselves. Checked: with it, `Tools\veyra_paths.cmd` resolves the
project `D:\VeyraCity`, this `Unity.exe`, version `6000.6.8f1` and the temp folder `D:\Temp`.

**Still yours:** accept Unity's **Editor Software Terms** for 6000.6.8f1 (`unity terms status 6000.6.8f1` says
not-accepted). Unity asks the first time you open the editor, or run `unity terms accept 6000.6.8f1`.

**B3.** Install **Visual Studio 2022 Community** with "Game development with Unity" and "Desktop development with C++".
On the first installer screen, put the download cache and shared components on D:.
*Done when:* Unity › Edit › Preferences › External Tools shows Visual Studio.

**B4.** Laptop setup for every session: charger plugged in; Windows power mode **Best performance** (the project's
logs show a slow power plan halving the frame rate, BUG-120); in NVIDIA Control Panel set `Unity.exe` and
`VeyraCity.exe` to the **high-performance NVIDIA processor**; close the browser and other heavy apps.

## 6. Phase C — Play it (first time)

**C1. ✅ Opened 2026-11-16** with `unity open D:\VeyraCity` (or Unity Hub → Add → `D:\VeyraCity`). The first import took
about 17 minutes (10,700+ assets, `Library` 4.7 GB on D:). The Editor log (`D:\VeyraCity\Logs\Editor.log`; Unity 6.6
writes it into the project) shows **0 compile errors**, so the two C# files changed in E0.1c compile in Unity. It shows
4 warnings, all from existing code: 2 distinct obsolete-API warnings in `Assets/_Veyra/AI/RooftopDetails.cs` line 139
(see E0.5). Your Personal licence was found.
- `unity open` starts the editor with `-acceptSoftwareTermsForThisRunOnly`, so Unity's Editor Software Terms were
  accepted for that run only. If you agree to them, accept them for good: `unity terms accept 6000.6.8f1`.
- Don't share `Editor.log` publicly: Unity writes a sign-in access token into it.

**C2. Small test first:** open `Assets/_Veyra/Scenes/PhysicsTestTrack.unity` and press **Play**.
*Done when:* you can drive the car around the track.

**C3. The city:** open `Assets/_Veyra/Scenes/VeyraCity.unity` and press **Play**. Choose **Free Roam** or a race.
In **Settings**, set Graphics quality to Medium/Low, Resolution 1920×1080, Traffic off.
*Done when:* you can drive downtown for a few minutes.

**C4. Make a real .exe** (close the Editor first):

```bash
D:\VeyraCity\Tools\build_dev.cmd
```

Play `D:\VeyraCity\Builds\DevMono\VeyraCity.exe`. For the best frame rate, later build Release:

```bash
D:\VeyraCity\Tools\build_release.cmd
```

*Done when:* the console prints `BUILD OK`.

✅ **Done 2026-11-16:** `BUILD OK`, `Builds\DevMono\VeyraCity.exe`, 3.2 GB, 0 errors. The **first** build took
**3 h 38 min**, almost all of it compiling about 5,300 shader variants (URP Lit alone has 2,880; the laptop managed
about 20 a minute on the charger and 7 on battery). They are cached in `Library`, so later builds take minutes. For
builds: plug the charger in, set Windows to Best performance, keep the lid open.
- The build's 7 warnings are all in existing content, none from the setup changes: the 2 obsolete-API calls and
  `AIRacerDriver.cs:20` (all fixed in E0.5), the Arden Kite's 3 collision hulls with more than 256 faces (E0.6), and a
  Unity notice about pre-baked collision on 6,882 meshes (E0.7).
- Each build re-saves `Assets/_Veyra/Scenes/VeyraCity_Boot.unity` (and Unity may touch `ProjectSettings/*`); don't
  commit those unless the team agrees. `git checkout -- <file>` undoes one.

**Controls**

| Action | Keyboard | Gamepad |
|---|---|---|
| Throttle / brake (hold to reverse) | W / S or ↑ / ↓ | RT / LT |
| Steer | A / D or ← / → | left stick |
| Handbrake (drift) | Space | A |
| Nitro (tap again in the green window) | Left Shift | B |
| Shift up / down | E / Q | RB / LB |
| Camera / look back | V / C | Y / R3 |
| Reset car | R | View |
| Map (pan W A S D, zoom − / =, V switch view) | M | View |
| Start a race at a marker | Enter | D-pad Up |
| Pause | Esc | Menu |
| Dev builds: environment panel (time, rain, wind) / telemetry / next car / assists / record | F1 / F3 / F5 / F6 / F7 | — |

## 7. Phase D — Measure before you change anything

**D1.** Run the smoke test and check it:

```bash
D:\VeyraCity\Tools\run_autotest.cmd R_SMOKE 60 DevMono -quality PC_Medium
```

```bash
powershell -ExecutionPolicy Bypass -File D:\VeyraCity\Tools\verify_run.ps1
```

✅ **D1 done 2026-11-16 (DevMono, commit `73f44c1`, 1920×1080, PC_Medium): RESULT PASS.** Route complete (2/2
segments, 951 m at 60 km/h), 0 exceptions, 0 errors, 0 falls, 0 invisible walls, no pink or missing materials
(64,290 renderers). Performance (information only for Development builds): **average 90.5 FPS**, 1% low 45 FPS,
p99 22.2 ms, worst frame 54 ms, 2 hitches over 50 ms during cell streaming; GPU p95 10.4 ms, CPU main thread
p95 9.0 ms. Graphics memory rose to **4,429 MB, more than the RTX 3050's 4 GB** (see E0.4). Saved in
`Logs\MyBaseline\verify_R_SMOKE_DevMono_2026-11-16.txt` and `stats_R_SMOKE_DevMono_2026-11-16.json`.

**D2.** Repeat with `R_BRIDGES` and `R_DOWNTOWN_NIGHT`. Save the three `verify` outputs in `Logs\MyBaseline\`.
**D3.** In the Editor run **Veyra › Review › Capture All Cameras Now**. Keep the contact sheet.
*Done when:* you have a baseline for your laptop: FPS, hitches and PASS/FAIL per route. Every later change is compared
against it.

---

## 8. Phase E — Improve it, one small step at a time

Use the same loop for **every** step (this is the project's own rule in `CLAUDE.md`):

1. Make a git branch: `git switch -c fix/<short-name>`.
2. Change one thing.
3. Unity Console: 0 errors, no new warnings. Run the EditMode tests.
4. `build_dev.cmd` → `run_autotest.cmd` on the affected route → `verify_run.ps1`.
5. Capture the review cameras if anything visual changed.
6. Better than the baseline? Commit, and update `Docs/PROJECT_STATUS.md` and `Docs/BUG_TRACKER.md`. Worse? Undo.

### E0 — Housekeeping (do first, all small)
- **E0.1 ✅ Done 2026-11-15** and copied into `D:\VeyraCity` (A4b, not committed yet). The new
  `Tools\veyra_paths.cmd` gives `build_dev.cmd`, `build_release.cmd` and `run_autotest.cmd` their paths, and
  `verify_run.ps1` follows the same rule:
  - project = `VEYRA_PROJECT`, else the folder that holds `Tools\`;
  - Unity = `VEYRA_UNITY`, else `E:\Unity\Editors\<version>\Editor\Unity.exe`, else Unity Hub's default
    `C:\Program Files\Unity\Hub\Editor\<version>\Editor\Unity.exe` (`<version>` is read from `ProjectVersion.txt`);
  - TEMP/TMP = `VEYRA_TEMP`, else `\Temp` on the project's drive (created if missing).

  The build scripts also stop with a clear message when the project is inside OneDrive or when the main scene is a
  Git LFS placeholder. Tested with a stand-in `Unity.exe` (24/24 checks): on the original `E:` layout the new scripts
  start Unity and the game with exactly the same command line, TEMP and exit code as the old ones.
- **E0.1b ✅ Done 2026-11-15** and copied into `D:\VeyraCity` (A4b, not committed yet). The other 28 scripts in
  `Tools/` now follow the E0.1 rules, plus two new variables:
  - `VEYRA_BLENDER` = blender.exe. Default: the old `D:\New folder\blender.exe` if it exists, else `blender` on PATH,
    else the newest `C:\Program Files\Blender Foundation\*\blender.exe`. A `--blender` option still wins.
  - `VEYRA_DESIGN_REPO` = the read-only design repo. Default: `PROJECT BANGERRR` next to the project folder.

  Also: scripts that point TEMP at a folder now create it first, and `disk_audit.py` audits the current user's home
  instead of a fixed `C:\Users\preet`. Changed files:
  - `Tools/Blender/`: build_arden_kite.py, process_all_cars.py, process_city_map.py, process_downloaded_car.py,
    triage_downloads.py, vc_axis_test.py, vc_decals.py, vc_pedestrians.py, vc_tools.py, vc_tree_impostors.py,
    vc_trees.py, vc_trees_preview.py, write_licence_sidecars.py
  - `Tools/Data/build_activities.py`; `Tools/World/`: card_checks.sh, import_veyra_data.py, iterate.sh
  - `Tools/`: d2_bug170_routes.sh, d2_bug170_summary.py, disk_audit.py, download_city_maps.py,
    download_city_maps_fast.py, download_fancy_cars.py, download_sketchfab_all.py, install_best_skills.py,
    move_downloads.ps1, vegetation_kit_assign.py, visual_iteration.sh

  Checked by a 23-agent workflow (two independent reviews per file group, one repair round) and a test on a temporary
  `E:` drive: with no variables set, all ~600 compared values are byte-identical to the old hard-coded ones; on a
  new-PC stand-in (a path with spaces and parentheses) every path resolves inside the project. The tools themselves
  were not run (no Unity or Blender here yet).
- **E0.1c ✅ Done 2026-11-15** and copied into `D:\VeyraCity` (A4b, not committed yet). The last two hard-coded
  `E:/VeyraCity` paths in the game's C# code are gone. Neither file affects normal play:
  - `Assets/_Veyra/Editor/CarImportTools.cs` (re-imports downloaded cars, e.g. `visual_iteration.sh --import`) takes
    the project folder from `Application.dataPath`, like `CityBuilder.cs` and other editor tools already do.
  - `Assets/_Veyra/World/Testing/RayDumpDiagnostic.cs` (only with the `-veyraRayDump` debug option) writes
    `Logs/ITER/raydump.txt` into `VEYRA_PROJECT` if that is set, else into the first folder above the game that holds
    `ProjectSettings/ProjectVersion.txt` (the Editor, or a player in `Builds/<name>/`), else next to the player.

  Checked without Unity, using the C# 9 compiler from the Visual Studio 2019 Build Tools on this PC.
  `RayDumpDiagnostic.cs` compiles against stand-in Unity types with 0 errors and 0 warnings. `CarImportTools.cs` needs
  Unity's own assemblies, so it was compiled alone: it gives the same compiler messages before and after the change,
  and none on the changed lines. A test program then ran the changed code: on a temporary `E:` drive every path is
  exactly the old string, on a new-PC stand-in the paths resolve inside the project, and the ray dump file gets
  written. The real compile check was step C1: ✅ 0 compile errors in Unity (2026-11-16).
- **E0.2 ⚠ Urgent, for the repo owner** (SEC-001/002/003 in `Docs/BUG_TRACKER.md`). Checked 2026-11-15 in the clone:
  - **The SEC-002 Sketchfab API token is public.** The repo is public, and its commit `5c50480` (2026-11-09, "Visual
    upgrade pass…") has the token hard-coded in the 7 scripts named in SEC-002. The next commit, `5cd5920`, removed it
    from the files but not from the history. (The tracker's "`e65856d`, never pushed" describes the local history
    before the project went to GitHub; `e65856d` itself is not on GitHub.) The owner (`preetham2005-APEX`) should
    regenerate that token now: sketchfab.com → Settings → Password & API. Once it is regenerated the old value is
    useless, so the GitHub history doesn't need rewriting.
  - Nothing else leaked: the current files hold no token or key, and the full history (123 commits) holds no GitHub,
    AWS, Slack, Google or private keys. The 144 token-like codes in the docs, licence files and `GameDatabase.asset`
    are Sketchfab model IDs.
  - Also for the owner: regenerate the token of any other Sketchfab account that was used (SEC-003; that one was never
    committed), and revoke the old GitHub token from SEC-001 (it was in the design repo: GitHub → Settings →
    Applications for a `gh` login, or Developer settings → Personal access tokens), then run `gh auth login` again.
- **E0.3** Decide **BUG-066**: `CLAUDE.md` says real-brand cars are never used, but 5 rebadged real-brand cars (Aston Martin,
  Chevrolet, Ferrari, Koenigsegg, Rolls-Royce downloads) are in the roster. Simplest: remove them from the catalogue.
- **E0.4** Laptop graphics tier: make sure the in-game Medium/Low setting really fits 4 GB VRAM at 1080p (check
  `memory_mb.gfx` in `stats.json`). First measurement (D1, 2026-11-16): **PC_Medium at 1080p uses 4,311–4,429 MB of
  graphics memory**, above the 4 GB on this laptop, so part of it spills into shared system memory. Next: run D1 again
  with `-quality PC_Low` and compare `gfx`, FPS and hitches.
- **E0.5 ✅ Done 2026-11-16** (commit `0dec415` on `setup/portable-paths`): the compiler warnings are fixed.
  `Assets/_Veyra/AI/RooftopDetails.cs:139` now calls `FindObjectsByType` without the `FindObjectsSortMode` that Unity
  6.6 marks obsolete, and `AIRacerDriver.Me` is `[NonSerialized]` (it is a run-time link to the racer, assigned in
  code and compared by identity; making `RaceParticipant` `[Serializable]` instead would have turned it into a copy).
  A batch-mode Unity compile now reports **0 errors and 0 warnings** (before: 4 CS0618 lines and UAC1001).
- **E0.6** The 3 build warnings "Couldn't create a Convex Mesh … within the maximum polygons limit (256)" are the Arden
  Kite's collision hulls `UCX_Body_01/02/03`, made by `Tools/Blender/build_arden_kite.py` (lines 1010–1012,
  `hull_from_points`) without a face limit. Unity uses a partial hull, so the car still collides, just less exactly.
  Fix: cap those hulls at 250 faces as `process_downloaded_car.py` already does, rebuild the car in Blender, re-import
  it, and re-check its handling. It changes the team's main car model, so agree it with them first.
- **E0.7** The build notice "Pre-baked collision is disabled on 6,882 meshes" is about future Unity versions: today
  Unity still pre-bakes them automatically, so nothing is broken. Keeping that later means turning on pre-baked
  collision in the import settings of those models (Window → Analysis → Project Auditor → Game Objects lists them),
  a change to thousands of shared files: a team decision.

### E1 — Make it smooth (biggest player-visible problem)
- **E1.1** BUG-170 / BUG-112: frame hitches on cell load. Time-slice the `CellStreamer.CellLoaded` subscribers that are
  still heavy. *Done when:* R_SMOKE release run has 0 hitches > 50 ms.
- **E1.2** BUG-029: hitches on teleport, time-of-day jumps and the first use of effects (pre-warm them at load).
- **E1.3** BUG-113: memory grows ~260 MB in the first minutes. Take two Memory Profiler snapshots and find what grows.

### E2 — Make every road drivable (one bug per step)
- **E2.1** BUG-050 (Critical): the car falls off the Lantern Strait Bridge into the sea.
- **E2.2** BUG-001 (Critical): 4–8 m steps at river-bridge abutments (invisible walls).
- **E2.3** BUG-049: terrain blocks the road at tunnel exits.
- **E2.4** BUG-052: no drivable surface at the start of H2.
- **E2.5** BUG-051: concrete colliders inside the road stop the car at 60–70 km/h.
- **E2.6** BUG-152: a 0.25 m step stops the car dead.
- **E2.7** BUG-026: cars get stuck on RACE-07 (A18).
*Done when:* R_BRIDGES completes 14/14 segments with 0 falls and 0 invisible walls.

### E3 — Make the races fair and fun
- **E3.1** BUG-154: the autopilot/AI waits forever behind stopped traffic; let it change lanes.
- **E3.2** BUG-028: the AI field spreads too wide; tighten its rubber-banding.
- **E3.3** BUG-061: the autopilot drives on the lane divider of 2+2 and 3+3 roads.
- **E3.4** Play all 16 races once and write down anything unfair in `BUG_TRACKER.md`.

### E4 — Make it look better (after it runs well)
- **E4.1** BUG-038: add LOD1/LOD2 to large meshes (helps your 4 GB GPU too).
- **E4.2** BUG-037: split the 1,207 renderers wider than 250 m into chunks.
- **E4.3** BUG-004: continue replacing box buildings with the building kits in `ArtSource/Blender/Buildings`.
- **E4.4** BUG-118 / BUG-058: road decals, and paving instead of grass downtown.

### E5 — Add the missing game parts
- **E5.1** Audio: engine, tyres, impacts and nitro from CC0/CC-BY sounds (licence file for each in `ArtSource/Downloads`).
  Today all audio is synthesised.
- **E5.2** Activities listed as not done: collectibles, delivery and time-trial routes, garage interiors.
- **E5.3** BUG-150: 5 activities the GPS cannot reach.

### E6 — Release
- **E6.1** Release IL2CPP build, all three routes PASS with the performance rules on (`verify_run.ps1` checks them on
  release builds).
- **E6.2** Zip `Builds\Release\` and give it to a friend to play-test on another PC.

---

## 9. Your assignment: Kestrel, the Arden Kite's transformer (card TF1)

- **TF1 ✅ Done 2026-11-20** on the branch `feature/kestrel-transformer` (not pushed). Blockout quality: the model, the
  skeleton and the transformation work and are checked; the look is a first pass (see "Still to do").

**What it is.** Kestrel is an original robot mode for the team's own car, the Arden Kite: a 5 m "sleek street racer"
with the car's paint and headlights on its chest and shoulders and cyan neon accents. It is made of the car's own
panels, so in car mode it *is* the Arden Kite:

| Car part | Robot part |
|---|---|
| Hood | chest plate |
| Nose with the headlights and front indicators | upper chest |
| Front fenders with the front wheels | shoulders |
| Doors with the mirrors | forearm shields |
| Side skirts | thigh plates |
| Roof with the glass | back plate |
| Rear half (quarter panels, boot, tail, tail lights, rear wheels) | lower legs |
| Underbody and interior | shrink away (car only) |
| (new) | frame, helmet head with a cyan visor, hands, feet, neon strips: they grow in |

It has a 31-bone skeleton (hips, spine, chest, neck, head, arms, hands, legs, feet), ready for walk and idle animations
later, and one animation, `Kestrel_CarToRobot`: 72 frames at 24 fps (3 s). Played backwards it is robot → car.

| File | What it is |
|---|---|
| `Tools/Blender/build_kestrel.py` | builds everything from `ArtSource/Vehicles/ArdenKite/ArdenKite_Stock.blend`; same result every run |
| `ArtSource/Vehicles/Kestrel/Kestrel.blend` | the Blender file (open it to look at the rig and the animation) |
| `ArtSource/Vehicles/Kestrel/export/` | `Kestrel.fbx` for Unity and `Kestrel_carmode_reference.txt` (where each car part must be) |
| `ArtSource/Vehicles/Kestrel/build_report.json` | the build's own measurements |
| `Assets/_Veyra/Art/Vehicles/Kestrel/` | the model in Unity and its 4 robot materials (`Materials/`) |
| `Assets/_Veyra/Editor/KestrelImport.cs` | the Unity menu **Veyra → Vehicles → Import Kestrel (Transformer)** |
| `Screenshots/2026-11-20_TF1_Kestrel/` | Blender renders, `kestrel_transform.mp4` (the transformation) and Unity renders |

**Rebuild it** after changing the script (about 2 minutes with the renders; Command Prompt in `D:\VeyraCity`):

    "%VEYRA_BLENDER%" -b --factory-startup --python Tools\Blender\build_kestrel.py -- --render --video --export

Then in Unity: **Veyra → Vehicles → Import Kestrel (Transformer)**. It copies the new export in, sets the import
(animation on, the Arden Kite's own materials on the car parts), checks it and renders car and robot mode. With Unity
closed, the same from a Command Prompt:

    "%VEYRA_UNITY%" -batchmode -projectPath D:\VeyraCity -executeMethod VeyraCity.EditorTools.KestrelImport.Run -logFile Logs\TF1\unity_import.log

*Done when:* `Logs\TF1\kestrel_unity_check.txt` ends with `RESULT: PASS` (exit code 0).

**Checked on 2026-11-20**
- Blender (`build_report.json`): car mode = the Arden Kite within 0.007 mm; robot 4.999 m tall; bone scale 1.0 in every
  frame; the FBX's hide/show curves are right (19 robot parts hidden → shown, 3 car-only parts shown → hidden).
- Unity (`Logs/TF1/kestrel_unity_check.txt`: RESULT: PASS): take `Kestrel_CarToRobot`, 2.958 s at 24 fps; car mode:
  38/38 car parts where they are on the Arden Kite, worst 0.0 mm, all 19 robot parts hidden; robot mode: the 3 car-only
  parts hidden, 4.999 m tall, 3.447 m wide, facing +Z; every part uses a URP project material (13 of the Arden Kite,
  4 of Kestrel); 0 compile errors, 0 warnings, 0 discarded polygons. A second run changes no file.

**One shared file changed (tell the team).** `Assets/_Veyra/Editor/CollisionPrefixPostprocessor.cs` turned animation
off for every model under `Art/Vehicles`. That is right for the cars, but it also threw away Kestrel's transformation.
Now a model whose import settings carry the tag `veyra:animated` (Kestrel's import tool sets it) keeps its animation;
every other car imports exactly as before, and none of them is re-imported.

**Still to do (suggested next cards)**
- **TF2 — Transform in the game** (with the team; it touches their vehicle code): a Transform button that swaps the
  drivable Arden Kite for Kestrel at the same spot, plays `Kestrel_CarToRobot`, and swaps back by playing it
  backwards. Needs an Animator Controller, the swap in Gameplay code (VehiclePhysics must not reference Input or UI)
  and a sound. *Done when:* in a Dev build you can transform and drive off again with no hitch > 50 ms.
- **TF3 — Make it look good**: today the chest is the flat hood, the legs are wide "boots" made of the car's rear half
  and the head is simple. Slimmer limbs, chest detail, real hands; check it at night in Neon Mile.
- **TF4 — LODs and collision** (a `CLAUDE.md` rule): LOD1 (~40 %) and LOD2 (~10 %) for the robot parts and `UCX_`
  hulls for robot mode. Today it has 177,292 triangles, the car's own LOD0 included.
- **TF5 — Walk and idle animations** on the existing skeleton.

---

## 10. Vehicle combat: assault form and laser (cards CB 2.1–2.5, CB 3.1–3.4, CB 4.1–4.4)

Branch `feature/vehicle-combat` (from `feature/kestrel-transformer`, not pushed). The player car can switch to an
**assault form** at any time while driving and fire a **laser** at traffic, cars, people and the world. It is a
car-with-turret form; the full robot (Kestrel) stays a separate card (TF2).

**Cars (CB 4.1).** Every save owns the Arden Kite and the yellow **Phoenix 455 '71** (original CC-BY model, badges
removed) as unlocked starters; a new save drives the Kite. The requested "Bumblebee" cannot ship (a real car brand and a
Hasbro character: `CLAUDE.md` / `AGENTS.md`); the Phoenix is the original stand-in. `SaveData.GrantStarters` also gives
older saves any car that became a starter later.

**Controls** (no existing binding moved, and none of the buttons the game reads directly: Enter / D-pad Up start an
event at a marker; checked by `InputBindingTests`. Also listed on the in-game Controls screen)

| Action | Keyboard / mouse | Gamepad |
|---|---|---|
| Transform (toggle) | X | D-pad down |
| Fire (hold) | F or left mouse button | X / Square (West) |
| Next catalog car, owned or not (free roam; Editor and Development builds only; CB 3.1) | F5 | — |

**How it works**
- `VehicleTransformation` (Gameplay): Normal → Deploying → Assault → Retracting, reversible half-way. A roof turret
  (placeholder art, no colliders) rises and unfolds; the stance drops 4 cm and stiffens through the new generic
  `VehicleController.SetSuspensionTrim` (eased inside the physics step; VehiclePhysics still references only Core).
  CB 4.3: deploying kicks the chase camera (`AddTrauma` 0.35; 0.2 on stow, 0.04 per shot) and plays a flash, a ring of
  sparks, a light pulse and a synthesized power-up hum at the roof.
- `VehicleCombatSystem` (Gameplay): the only reader of `CombatIntent` (Core). Hitscan from alternating barrels at
  8 shots/s, a bounded energy cell (25 shots, recharges after 0.6 s; no heat), a 10 Hz auto-aim on traffic cars and
  rivals inside a 12° cone with line of sight. The hit lands when the visible bolt arrives (420 m/s). With no target
  the barrels dip 1.5° (CB 3.2): the muzzle is 1.45 m up, so a level shot skims over sedan roofs; dipped, it meets a
  car or a person in the first ~40 m and lands on the road ~58 m out (measured by the harness). CB 4.2: while the
  trigger is held and no vehicle is in reach, the auto-aim tracks the walker nearest the centre of an 8° cone within
  60 m (chest height, line of sight); vehicles keep priority; letting go of the trigger lets go of the walker. Each
  landed hit is counted by kind and logged once per car as `[Combat] session: N shots; hits: traffic …, people …`
  (Player.log: playtest evidence).
- `LaserImpacts`:
  - **Traffic cars** (CB 3.3) crash out of their lane and take 5000 N·s levered 0.6 m off the centre line, so they
    swerve and spin; the scorch mark rides with the car; the 4th hit wrecks the car: lifted at the side nearest the
    shot so it tips away, a flash and sparks, smoke from the engine bay until the traffic system clears it (10 s).
  - **Pedestrians** (CB 3.2; the user's decision on 2026-11-23, replacing "panic only"): a walker the shot meets is
    knocked down — thrown along the shot (7 m/s), falls flat in 0.2 s, lies still about 3 s, then sinks back into the
    pool. Non-graphic (sparks only), no colliders (`Pedestrians.Raycast` tests each walker as a 0.4 m cylinder: car
    wheels raycast every layer, so solid walkers would be driven over). Walkers within 10 m of an impact (or 7 m of a
    firing turret) still panic and dive clear (`Pedestrians.Alarm`); cars still never run anyone over. The CB 4
    playtest found that before the auto-aim tracked people, shots rarely met anyone in live play: people walk 3–8 m to
    the side and dive from a car heading at them.
  - Loose bodies are pushed; cars with `CarDamage` take a smaller dent (`ApplyImpact`); roads and walls get scorch marks.
- `CombatFxPool`: pooled bolts, glow, spark and smoke particles, 48 scorch marks, one muzzle light, synthesized sounds.
  All materials come from the library (`FxUnlitAdditive`, `FxUnlitAlpha`, particle copies); nothing allocates per
  frame (tested), the cost shows in `FrameCost` as `Combat`.
- Tuning: `Assets/_Veyra/Data/Combat/CombatForm_Assault.asset` (`CombatFormProfile`), referenced by the game database.

**Check it**
- Menu **Veyra → Combat → Test** (or batch: `"%VEYRA_UNITY%" -batchmode -projectPath D:\VeyraCity -executeMethod
  VeyraCity.EditorTools.CombatTestHarness.Run -logFile Logs\Combat\harness.log`): a scratch range with two traffic
  cars (one pushed, one wrecked), a crate, a wall with a walker beside it (outside the aim cone), a walker in the line
  of fire, one tracked off it, and a rival; 13 checks including the deploy flourish; writes
  `Logs/Combat/combat_check.txt` ending in RESULT: PASS.
- Tests: EditMode `InputBindingTests`, `VehicleTransformationTests`, `CombatSystemTests`, `CombatImpactTests`,
  `TestDriveTests`; PlayMode `CombatPlayModeTests` (the real player loop).
- In the game: Settings → Traffic on, Free Roam, press X, hold F; the garage has the yellow Phoenix; F5 tries the next
  car (Development build). Afterwards `Player.log` holds a `[Combat] session` line per car.

**Still to do (suggested next cards)**
- **CB6 — Turret model** (art card): an original turret and hood panels for the Arden Kite in Blender (LODs, library
  materials), replacing the placeholder.
- **CB7 — HUD**: reticle on the tracked target and an energy bar (UI assembly; Gameplay pushes the numbers).
- **CB8 — Where weapons are allowed**: set `VehicleCombatSystem.WeaponsFree = false` in races and menus (a race rules
  decision for the team).
- **CB9 — Dents on traffic cars**: `CarDamage` only works on readable `Body_LOD*` meshes today (the traffic models are
  imported with Read/Write off).
- **CB10 — Wreck detail**: wheels coming off (a pool of wheel debris, no runtime AddComponent) and broken glass (needs a
  glass material and a swap).
- **Measure in a Dev build**: frame time with sustained fire in Neon Mile at night (p99, hitches), as the other cards do.

---

## 11. Where to read more in this repo

- `Docs/PROJECT_STATUS.md` — what is done, measured and blocked.
- `Docs/BUG_TRACKER.md` — every open bug with repro steps.
- `Docs/VEYRA_CLAUDE_CODE_PROMPTS.md` — the full card playbook (S, V, F, B, C, L, W, A, DS phases).
- `CLAUDE.md` — the project rules (paths, coordinates, materials, physics, quality bar).
