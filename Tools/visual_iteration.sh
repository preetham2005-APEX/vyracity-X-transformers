#!/usr/bin/env bash
# Visual iteration capture (Docs/VISUAL_ITERATION_LOG.md): optional car reimport and Dev Mono build, then the scripted
# scenes (GameFlow.IterationShots) into Screenshots/<date>_iterNN, a contact sheet and the [Iter]/[IterPerf] lines.
#
#   Tools/visual_iteration.sh <NN> [--import] [--method Ns.Class.Method]... [--build] [--ab "trees;probe,parked"] [--tests]
#
# --method runs an editor method in batch mode before the build (e.g. VeyraCity.EditorTools.SkyDomeMaterial.Build).
# --ab runs extra captures with -veyraIterOff <list> (one per ';' entry) for frame-time A/B tests. Sequential runs
#   heat the laptop GPU (later runs are 15-30 % slower), so prefer --abin.
# --abin runs extra captures with -veyraIterAB <feature> (one per ';' entry): the feature toggles every 0.8 s inside
#   each scene and the [IterAB] line splits the frame times (thermal-neutral).
# --tests runs the EditMode tests after the captures (never in parallel with a player run: it skews the frame times).
# Waits until no Unity editor holds Temp/UnityLockfile (shared project). Outputs and temp files stay on the
#   project's drive (E: on the original PC); VEYRA_TEMP moves the temp root.
set -u
# --- E0.1b paths ---
# Project: VEYRA_PROJECT, else the folder that holds this Tools folder (E:\VeyraCity on the original PC).
# Temp root: VEYRA_TEMP, else Temp on the project's drive (E:/Temp); TEMP and TMP are <temp root>/VeyraCity.
# Unity: VEYRA_UNITY, else E:/Unity/Editors/<version>/Editor/Unity.exe, else Unity Hub's default folder
#   <Program Files>/Unity/Hub/Editor/<version>/Editor/Unity.exe; <version> is read from ProjectSettings/ProjectVersion.txt.
# Blender: VEYRA_BLENDER, else D:/New folder/blender.exe, else blender on PATH, else the newest
#   <Program Files>/Blender Foundation/*/blender.exe.
_vc_src="${BASH_SOURCE[0]:-}"
_vc_src="${_vc_src//\\//}"
if [ -n "${VEYRA_PROJECT:-}" ]; then
  VC_PROJECT_U=$(cygpath -a -u "$VEYRA_PROJECT")
  VC_PROJECT_U="${VC_PROJECT_U%/}"
elif _vc_p=$(CDPATH= cd -- "$(dirname -- "$_vc_src")/.." 2>/dev/null && pwd) && [ -f "$_vc_p/ProjectSettings/ProjectVersion.txt" ]; then
  VC_PROJECT_U="$_vc_p"
elif [ -f "$PWD/ProjectSettings/ProjectVersion.txt" ]; then
  VC_PROJECT_U="$PWD"
else
  VC_PROJECT_U="/e/VeyraCity"
fi
VC_PROJECT_M=$(cygpath -m "$VC_PROJECT_U")
if [ -n "${VEYRA_TEMP:-}" ]; then
  VC_TEMP=$(cygpath -a -m "$VEYRA_TEMP")
  VC_TEMP="${VC_TEMP%/}"
elif [[ "$VC_PROJECT_M" == [A-Za-z]:* ]]; then
  VC_TEMP="${VC_PROJECT_M:0:2}/Temp"
else
  VC_TEMP="E:/Temp"
fi
export TEMP="$VC_TEMP/VeyraCity" TMP="$VC_TEMP/VeyraCity"
_vc_pf=""
if [ -n "${PROGRAMFILES:-}" ]; then
  _vc_pf=$(cygpath -u "$PROGRAMFILES")
  _vc_pf="${_vc_pf%/}"
fi
_vc_ver=""
if [ -f "$VC_PROJECT_U/ProjectSettings/ProjectVersion.txt" ]; then
  _vc_ver=$(sed -n 's/^m_EditorVersion:[[:blank:]]*//p' "$VC_PROJECT_U/ProjectSettings/ProjectVersion.txt" | tr -d '\r')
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
if [ -n "${VEYRA_BLENDER:-}" ]; then
  BLENDER=$(cygpath -u "$VEYRA_BLENDER")
  BLENDER="${BLENDER%/}"
elif [ -f "/d/New folder/blender.exe" ]; then
  BLENDER="/d/New folder/blender.exe"
elif _vc_b=$(type -P blender) && [ -n "$_vc_b" ]; then
  BLENDER="$_vc_b"
elif [ -n "$_vc_pf" ] && _vc_b=$(printf '%s\n' "$_vc_pf/Blender Foundation/"*/blender.exe | sort -V | tail -n 1) && [ -f "$_vc_b" ]; then
  BLENDER="$_vc_b"
else
  BLENDER="/d/New folder/blender.exe"
fi
# --- end E0.1b paths ---
mkdir -p "$TEMP"  # E0.1b: the temp folder may not exist yet on a new PC (veyra_paths.cmd creates its own too)
cd "$VC_PROJECT_U" || exit 1
# iteration builds go to their own folder (another session's players run from Builds/DevMono)
BUILD_DIR="Builds/IterMono"
BUILD_METHOD="IterationBuild.BuildIterMono"
N=$1; shift
IMPORT=0; BUILD=0; AB=""; ABIN=""; TESTS=0; METHODS=()
while [ $# -gt 0 ]; do
  case "$1" in
    --import) IMPORT=1 ;;
    --build) BUILD=1 ;;
    --ab) AB=$2; shift ;;
    --abin) ABIN=$2; shift ;;
    --method) METHODS+=("$2"); shift ;;
    --tests) TESTS=1 ;;
  esac
  shift
done
DIR="Screenshots/$(date +%Y-%m-%d)_iter$N"
mkdir -p Logs/A8 "$DIR"
# LANES: hold the heavy slot (one Unity / build / game at a time across checkouts) for this whole script
SLOT_PS1="$(cygpath -w "$PWD/Tools/heavy_slot.ps1")"
powershell -NoProfile -ExecutionPolicy Bypass -File "$SLOT_PS1" -Action Acquire -Job "visual_iteration_$N" -HolderParent
trap 'powershell -NoProfile -ExecutionPolicy Bypass -File "$SLOT_PS1" -Action Release -HolderParent' EXIT

if [ $IMPORT -eq 1 ] || [ $BUILD -eq 1 ] || [ ${#METHODS[@]} -gt 0 ]; then
  while [ -f Temp/UnityLockfile ]; do sleep 20; done
  sleep 30
  [ -f Temp/UnityLockfile ] && { echo "LOCK RETAKEN"; exit 3; }
fi
if [ $IMPORT -eq 1 ]; then
  "$U" -batchmode -nographics -projectPath "$VC_PROJECT_M" -executeMethod VeyraCity.EditorTools.CarImportTools.ImportBatch -logFile "$VC_PROJECT_M/Logs/A8/unity_import.log"
  echo "import exit $?"; grep -E "error CS|\[CarImport\] done" Logs/A8/unity_import.log | head -20
fi
for meth in "${METHODS[@]}"; do
  "$U" -batchmode -nographics -projectPath "$VC_PROJECT_M" -executeMethod "$meth" -quit -logFile "$VC_PROJECT_M/Logs/A8/iter${N}_method.log"
  echo "method $meth exit $?"; grep -E "error CS|\[SkyDome\]|Exception" "Logs/A8/iter${N}_method.log" | head -10
done
if [ $BUILD -eq 1 ]; then
  "$U" -batchmode -nographics -projectPath "$VC_PROJECT_M" -executeMethod "$BUILD_METHOD" -logFile "$VC_PROJECT_M/Logs/A8/iter${N}_build.log"
  rc=$?
  echo "build exit $rc"; grep -E "error CS|Build Finished|Shader error|shader error" "Logs/A8/iter${N}_build.log" | head -20
  [ $rc -ne 0 ] && exit 4
fi

run() { # <outdir> <log> [off-list] [in-run A/B feature]
  if [ -n "${4:-}" ]; then
    "$BUILD_DIR/VeyraCity.exe" -veyraMute -veyraIterShots "$VC_PROJECT_M/$1" -veyraIterAB "$4" -logFile "$VC_PROJECT_M/$2" >/dev/null 2>&1
  elif [ -n "${3:-}" ]; then
    "$BUILD_DIR/VeyraCity.exe" -veyraMute -veyraIterShots "$VC_PROJECT_M/$1" -veyraIterOff "$3" -logFile "$VC_PROJECT_M/$2" >/dev/null 2>&1
  else
    "$BUILD_DIR/VeyraCity.exe" -veyraMute -veyraIterShots "$VC_PROJECT_M/$1" -logFile "$VC_PROJECT_M/$2" >/dev/null 2>&1
  fi
  grep -E "^\[Iter|Frame stats|Exception" "$2" | head -14
}
run "$DIR" "Logs/A8/iter${N}_player.log"
S="$VC_PROJECT_M/$DIR"
"$BLENDER" -b --factory-startup -P "$VC_PROJECT_M/Tools/Blender/contact_sheet.py" -- "$S/sheet.png" 4 4 \
  "$S/it1_noon_city.png" "$S/it2_golden_hour.png" "$S/it3_neon_night.png" "$S/it4_rain_night.png" \
  "$S/it5_nitro_speed.png" "$S/it6_drift.png" "$S/it7_traffic_evening.png" "$S/it8_car_closeup.png" 2>&1 | grep SHEET
"$BLENDER" -b --factory-startup -P "$VC_PROJECT_M/Tools/Blender/contact_sheet.py" -- "$S/sheet_crash.png" 2 1280x720 \
  "$S/it9_crash.png" "$S/it9_crash_closeup.png" 2>&1 | grep SHEET
[ -f "$S/it14_skyline_golden.png" ] && "$BLENDER" -b --factory-startup -P "$VC_PROJECT_M/Tools/Blender/contact_sheet.py" -- "$S/sheet_world.png" 4 1280x720   "$S/it14_skyline_golden.png" "$S/it15_riverfront.png" "$S/it16_skyline_night.png" "$S/it20_road.png" "$S/it15b_river_night.png" "$S/it20b_road_top.png" "$S/it20c_road_hidden.png" 2>&1 | grep SHEET
[ -f "$S/it17_brake.png" ] && "$BLENDER" -b --factory-startup -P "$VC_PROJECT_M/Tools/Blender/contact_sheet.py" -- "$S/sheet_car.png" 3 1280x720 "$S/it17_brake.png" "$S/it17_brake_disc.png" "$S/it18_gps.png" "$S/it19_nitro_fx.png" "$S/it21_speedtrap.png" 2>&1 | grep SHEET
[ -f "$S/it12_map.png" ] && "$BLENDER" -b --factory-startup -P "$VC_PROJECT_M/Tools/Blender/contact_sheet.py" -- "$S/sheet_map.png" 3 1280x720   "$S/it12_map.png" "$S/it13_map_route.png" "$S/it13b_map_atlas.png" 2>&1 | grep SHEET

if [ -n "$AB" ]; then
  IFS=';' read -ra SETS <<< "$AB"
  for k in "${SETS[@]}"; do
    tag=$(echo "$k" | tr ',' '+')
    echo "== A/B off=$k"
    run "$DIR/ab_$tag" "Logs/A8/iter${N}_ab_${tag}.log" "$k"
  done
fi
if [ -n "$ABIN" ]; then
  IFS=';' read -ra SETS <<< "$ABIN"
  for k in "${SETS[@]}"; do
    echo "== in-run A/B $k"
    run "$DIR/abin_$k" "Logs/A8/iter${N}_abin_${k}.log" "" "$k"
  done
fi
if [ $TESTS -eq 1 ]; then
  while [ -f Temp/UnityLockfile ]; do sleep 20; done
  "$U" -batchmode -nographics -projectPath "$VC_PROJECT_M" -runTests -testPlatform EditMode -testResults "$VC_PROJECT_M/Logs/A8/editmode_results.xml" -logFile "$VC_PROJECT_M/Logs/A8/editmode.log"
  echo "tests exit $?"
  python -I -c "
import sys, xml.etree.ElementTree as E
r=E.parse(sys.argv[1]).getroot()
print(r.get('result'),r.get('total'),'passed',r.get('passed'),'failed',r.get('failed'))
for t in r.iter('test-case'):
    if t.get('result')!='Passed':
        m=t.find('.//message'); print('FAIL',t.get('fullname'),(m.text or '')[:2500] if m is not None else '')
" "$VC_PROJECT_M/Logs/A8/editmode_results.xml"
  cat Logs/A8/handling_benchmark.txt 2>/dev/null
fi
echo "iteration $N done $(date +%H:%M:%S)"
