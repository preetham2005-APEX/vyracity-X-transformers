#!/usr/bin/env bash
# World visual iteration loop (user request 2026-11-11: >= 20 check / fix / re-run rounds towards a GTA V day and
# Cyberpunk-style wet neon night). From Git Bash in the project folder (the folder that holds Tools, E:\VeyraCity on
# the original PC; VEYRA_PROJECT overrides it):
#   Tools/World/iterate.sh <N> [--no-build] [--steps roads,trees,...] [--routes "R_SMOKE ..."] [--filter CAM_05,CAM_06] [--extra "NAME:px,py,pz:lx,ly,lz;..."]
# 1. optional world builders (WorldBuildBatch steps) on the authoring scene
# 2. Dev Mono build (runs Distribute To Cells)                                  -> Logs/ITER/<N>/build_unity.log
# 3. review capture of the cameras at noon and at 22:00 wet/rain                 -> Screenshots/<date>_iter<N>/ (2 contact sheets)
# 4. optional autotest routes + verify                                            -> Logs/ITER/<N>/Dev_<route>/
# Prints one line per step. The critique and the change list go to Docs/WORLD_ITERATION_LOG.md (written by hand).
set -u
N="${1:?iteration number}"; shift
BUILD=1; STEPS=""; ROUTES=""; FILTER=""; EXTRA=""
while [ $# -gt 0 ]; do
  case "$1" in
    --no-build) BUILD=0 ;;
    --steps) STEPS="$2"; shift ;;
    --routes) ROUTES="$2"; shift ;;
    --filter) FILTER="$2"; shift ;;
    --extra) EXTRA="$2"; shift ;;   # iteration 30: -reviewExtra NAME:px,py,pz:lx,ly,lz;...
  esac
  shift
done
# --- E0.1b paths ---
# Project P: VEYRA_PROJECT, else the folder that holds Tools, two levels above this script (E:\VeyraCity on the original
# PC). Unity: VEYRA_UNITY, else E:/Unity/Editors/<version>/Editor/Unity.exe, else Unity Hub's default folder
# <Program Files>/Unity/Hub/Editor/<version>/Editor/Unity.exe; <version> is read from ProjectSettings/ProjectVersion.txt.
# Temp root (TEMP and TMP): VEYRA_TEMP, else Temp on the project's drive (E:/Temp on the original PC).
_vc_src="${BASH_SOURCE[0]:-}"
_vc_src="${_vc_src//\\//}"
if [ -n "${VEYRA_PROJECT:-}" ]; then
  P=$(cygpath -a -u "$VEYRA_PROJECT")
  P="${P%/}"
elif _vc_p=$(CDPATH= cd -- "$(dirname -- "$_vc_src")/../.." 2>/dev/null && pwd) && [ -f "$_vc_p/ProjectSettings/ProjectVersion.txt" ]; then
  P="$_vc_p"
elif [ -f "$PWD/ProjectSettings/ProjectVersion.txt" ]; then
  P="$PWD"
else
  P=/e/VeyraCity
fi
VC_PROJECT_W=$(cygpath -w "$P")
_vc_pf=""
if [ -n "${PROGRAMFILES:-}" ]; then
  _vc_pf=$(cygpath -u "$PROGRAMFILES")
  _vc_pf="${_vc_pf%/}"
fi
_vc_ver=""
if [ -f "$P/ProjectSettings/ProjectVersion.txt" ]; then
  _vc_ver=$(sed -n 's/^m_EditorVersion:[[:blank:]]*//p' "$P/ProjectSettings/ProjectVersion.txt" | tr -d '\r')
fi
if [ -n "${VEYRA_UNITY:-}" ]; then
  U=$(cygpath -u "$VEYRA_UNITY")
  U="${U%/}"
elif [ -n "$_vc_ver" ] && [ -f "/e/Unity/Editors/$_vc_ver/Editor/Unity.exe" ]; then
  U="/e/Unity/Editors/$_vc_ver/Editor/Unity.exe"
elif [ -n "$_vc_ver" ] && [ -n "$_vc_pf" ] && [ -f "$_vc_pf/Unity/Hub/Editor/$_vc_ver/Editor/Unity.exe" ]; then
  U="$_vc_pf/Unity/Hub/Editor/$_vc_ver/Editor/Unity.exe"
else
  U="/e/Unity/Editors/6000.6.8f1/Editor/Unity.exe"
fi
if [ -n "${VEYRA_TEMP:-}" ]; then
  VC_TEMP=$(cygpath -a -m "$VEYRA_TEMP")
  VC_TEMP="${VC_TEMP%/}"
elif [[ "$VC_PROJECT_W" == [A-Za-z]:* ]]; then
  VC_TEMP="${VC_PROJECT_W:0:2}/Temp"
else
  VC_TEMP="E:/Temp"
fi
export TEMP="$VC_TEMP" TMP="$VC_TEMP"
# --- end E0.1b paths ---
mkdir -p "$TEMP"  # E0.1b: the temp folder may not exist yet on a new PC (veyra_paths.cmd creates its own too)
cd "$P" || exit 2
EXE="$P/Builds/DevMono/VeyraCity.exe"
OUT="$P/Logs/ITER/$N"; SHOTS="$P/Screenshots/$(date +%Y-%m-%d)_iter$N"
mkdir -p "$OUT" "$SHOTS"
rm -f Temp/UnityLockfile
if [ -n "$STEPS" ]; then
  "$U" -batchmode -quit -projectPath "$VC_PROJECT_W" -executeMethod VeyraCity.EditorTools.WorldBuildBatch.Run -veyraSteps "$STEPS" -logFile "$(cygpath -w "$OUT/steps_unity.log")"
  echo "STEPS $STEPS rc=$? errors=$(grep -c 'error CS' "$OUT/steps_unity.log")"
  cp Logs/B1/world_build.txt "$OUT/world_build.txt"
  rm -f Temp/UnityLockfile
fi
if [ "$BUILD" = 1 ]; then
  "$U" -batchmode -quit -projectPath "$VC_PROJECT_W" -executeMethod VeyraBuild.BuildDevMono -logFile "$(cygpath -w "$OUT/build_unity.log")"
  rc=$?; rm -f Temp/UnityLockfile
  echo "BUILD rc=$rc errors=$(grep -c 'error CS' "$OUT/build_unity.log") warnings=$(grep 'warning CS' "$OUT/build_unity.log" | sort -u | wc -l)"
  [ "$rc" = 0 ] || { grep "error CS" "$OUT/build_unity.log" | sort -u | head; exit 1; }
fi
FARG=""; [ -n "$FILTER" ] && FARG="-reviewFilter $FILTER"
XARG=(); [ -n "$EXTRA" ] && XARG=(-reviewExtra "$EXTRA")
"$EXE" -screen-width 2560 -screen-height 1440 -screen-fullscreen 1 -reviewCapture -reviewCard "iter$N" -reviewDir "$(cygpath -w "$SHOTS")" \
  -reviewTimes 12,22w $FARG "${XARG[@]}" -veyraMute -logFile "$(cygpath -w "$OUT/review_player.log")"
echo "REVIEW: $(grep -c '^OK' "$SHOTS/review.txt" 2>/dev/null) OK, $(grep -c '^FAIL' "$SHOTS/review.txt" 2>/dev/null) FAIL; $(grep -o 'materials:.*' "$SHOTS/review.txt" | head -1) -> $SHOTS"
for R in $ROUTES; do
  D="$OUT/Dev_$R"; mkdir -p "$D"
  "$EXE" -screen-width 2560 -screen-height 1440 -screen-fullscreen 1 -autotest 0 -route "$R" -statsPath "$(cygpath -w "$D/stats.json")" \
    -logFile "$(cygpath -w "$D/player.log")" -veyraSaveDir "$(cygpath -w "$D/save")" -veyraMute -veyraNoParked -veyraNoTraffic
  powershell -ExecutionPolicy Bypass -File Tools/verify_run.ps1 -Stats "$(cygpath -w "$D/stats.json")" -PlayerLog "$(cygpath -w "$D/player.log")" > "$D/verify.txt" 2>&1
  echo "$R: $(grep RESULT "$D/verify.txt") | $(grep -E 'segments all|perf rules' "$D/verify.txt" | tr -s ' ' | cut -c1-200 | tr '\n' ' ')"
done
