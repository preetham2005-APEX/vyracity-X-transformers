#!/usr/bin/env bash
# World track card checks (CLAUDE.md "per card" loop), run from Git Bash in the project folder (the folder that holds
# Tools, E:\VeyraCity on the original PC; VEYRA_PROJECT overrides it):
#   Tools/World/card_checks.sh <CARD> [--no-build] [--no-review] [--routes "R_SMOKE R_BRIDGES R_DOWNTOWN_NIGHT"]
# 1. Dev Mono build (VeyraBuild.BuildDevMono; it runs Veyra/World/Distribute To Cells first) -> Logs/<CARD>/build_unity.log
# 2. each route in Builds/DevMono with -veyraMute -veyraNoParked -veyraNoTraffic, then Tools/verify_run.ps1
#    -> Logs/<CARD>/Dev_<route>/{stats.json, player.log, verify.txt}
# 3. review capture -> Screenshots/<date>_<CARD>/ (+ review.txt, contact_sheet.png)
# Refuses to start while Temp/UnityLockfile exists. Prints one summary line per step; exit 1 if any route fails verify.
set -u
CARD="${1:?card name}"; shift
BUILD=1; REVIEW=1; ROUTES="R_SMOKE R_BRIDGES R_DOWNTOWN_NIGHT"
while [ $# -gt 0 ]; do
  case "$1" in
    --no-build) BUILD=0 ;;
    --no-review) REVIEW=0 ;;
    --routes) ROUTES="$2"; shift ;;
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
  UNITY=$(cygpath -u "$VEYRA_UNITY")
  UNITY="${UNITY%/}"
elif [ -n "$_vc_ver" ] && [ -f "/e/Unity/Editors/$_vc_ver/Editor/Unity.exe" ]; then
  UNITY="/e/Unity/Editors/$_vc_ver/Editor/Unity.exe"
elif [ -n "$_vc_ver" ] && [ -n "$_vc_pf" ] && [ -f "$_vc_pf/Unity/Hub/Editor/$_vc_ver/Editor/Unity.exe" ]; then
  UNITY="$_vc_pf/Unity/Hub/Editor/$_vc_ver/Editor/Unity.exe"
else
  UNITY="/e/Unity/Editors/6000.6.8f1/Editor/Unity.exe"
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
EXE="$P/Builds/DevMono/VeyraCity.exe"
OUT="$P/Logs/$CARD"
DAY=$(date +%Y-%m-%d)
SHOTS="$P/Screenshots/${DAY}_$CARD"
mkdir -p "$OUT"
cd "$P" || exit 2
fail=0
if [ "$BUILD" = 1 ]; then
  if [ -f Temp/UnityLockfile ]; then echo "LOCKED: Temp/UnityLockfile exists"; exit 2; fi
  "$UNITY" -batchmode -quit -projectPath "$VC_PROJECT_W" -executeMethod VeyraBuild.BuildDevMono -logFile "$VC_PROJECT_W\\Logs\\$CARD\\build_unity.log"
  rc=$?
  rm -f Temp/UnityLockfile
  errs=$(grep -c "error CS" "$OUT/build_unity.log")
  warns=$(grep "warning CS" "$OUT/build_unity.log" | sort -u | wc -l)
  echo "BUILD rc=$rc compile errors=$errs unique warnings=$warns"
  grep "warning CS" "$OUT/build_unity.log" | sort -u > "$OUT/build_warnings.txt"
  grep -m3 "Distribute To Cells\|moved \|HLOD:" "$OUT/build_unity.log"
  [ "$rc" = 0 ] || { grep "error CS\|Exception\|BuildFailed\|Error building" "$OUT/build_unity.log" | sort -u | head -20; exit 1; }
fi
for R in $ROUTES; do
  D="$OUT/Dev_$R"; mkdir -p "$D"
  rm -f "$D/stats.json"
  "$EXE" -screen-width 2560 -screen-height 1440 -screen-fullscreen 1 -autotest 0 -route "$R" -statsPath "$(cygpath -w "$D/stats.json")" \
    -logFile "$(cygpath -w "$D/player.log")" -veyraSaveDir "$(cygpath -w "$D/save")" -veyraMute -veyraNoParked -veyraNoTraffic ${CARD_EXTRA:-}
  powershell -ExecutionPolicy Bypass -File Tools/verify_run.ps1 -Stats "$(cygpath -w "$D/stats.json")" -PlayerLog "$(cygpath -w "$D/player.log")" > "$D/verify.txt" 2>&1 || fail=1
  echo "$R: $(grep RESULT "$D/verify.txt") | $(grep -E 'segments all|hitches|perf rules' "$D/verify.txt" | tr -s ' ' | tr '\n' ' ')"
  python -c "import json,sys; s=json.load(open(sys.argv[1],encoding='utf-8')); print('   streaming', s.get('streaming'))" "$D/stats.json" 2>/dev/null
done
if [ "$REVIEW" = 1 ]; then
  mkdir -p "$SHOTS"
  "$EXE" -screen-width 2560 -screen-height 1440 -screen-fullscreen 1 -reviewCapture -reviewCard "$CARD" -reviewDir "$(cygpath -w "$SHOTS")" -veyraMute \
    -logFile "$(cygpath -w "$OUT/review_player.log")"
  echo "REVIEW: $(grep -c '^OK' "$SHOTS/review.txt" 2>/dev/null) OK, $(grep -c '^FAIL' "$SHOTS/review.txt" 2>/dev/null) FAIL -> $SHOTS"
fi
exit $fail
