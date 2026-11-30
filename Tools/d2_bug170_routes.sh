#!/usr/bin/env bash
# D2 / BUG-170: Release IL2CPP build, then the three V1 routes WITH traffic (vsync off, muted), each run twice back to back:
# the D2 trims ("new") and the same build with -veyraD2Legacy ("legacy" = pre-trim behaviour), alternating the order per
# route so drift in machine state does not favour one side. Then short R_SMOKE runs at 50 and 120 Hz (-veyraFixedHz).
# Results: Logs/D2_BUG170/Release_<route>_<mode>. Refuses to run while another Unity editor or VeyraCity player is up.
# Usage: bash Tools/d2_bug170_routes.sh [--nobuild]
set -u
# --- E0.1b paths ---
# Project: VEYRA_PROJECT, else the folder that holds this Tools folder (E:\VeyraCity on the original PC).
# Temp root: VEYRA_TEMP, else Temp on the project's drive (E:/Temp); TEMP and TMP are <temp root>/VeyraCity.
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
_vc_pm=$(cygpath -m "$VC_PROJECT_U")
if [ -n "${VEYRA_TEMP:-}" ]; then
  VC_TEMP=$(cygpath -a -m "$VEYRA_TEMP")
  VC_TEMP="${VC_TEMP%/}"
elif [[ "$_vc_pm" == [A-Za-z]:* ]]; then
  VC_TEMP="${_vc_pm:0:2}/Temp"
else
  VC_TEMP="E:/Temp"
fi
export TEMP="$VC_TEMP/VeyraCity" TMP="$VC_TEMP/VeyraCity"
# --- end E0.1b paths ---
mkdir -p "$TEMP"  # E0.1b: the temp folder may not exist yet on a new PC (veyra_paths.cmd creates its own too)
cd "$VC_PROJECT_U" || exit 1
# LANES: hold the heavy slot (one Unity / build / game at a time across checkouts) for this whole script
SLOT_PS1="$(cygpath -w "$PWD/Tools/heavy_slot.ps1")"
powershell -NoProfile -ExecutionPolicy Bypass -File "$SLOT_PS1" -Action Acquire -Job d2_bug170_routes -HolderParent
trap 'powershell -NoProfile -ExecutionPolicy Bypass -File "$SLOT_PS1" -Action Release -HolderParent' EXIT
OUT=${D2_OUT:-Logs/D2_BUG170}
mkdir -p "$OUT"
busy() { tasklist 2>/dev/null | grep -qiE "^VeyraCity\.exe" && return 0; powershell -NoProfile -Command "@(Get-CimInstance Win32_Process -Filter \"Name='Unity.exe'\" | Where-Object { \$_.CommandLine -match 'VeyraCity' }).Count" | grep -qv '^0'; }
if busy; then echo "another Unity editor or VeyraCity player is running: not starting (quiet machine needed)"; exit 3; fi
if [ "${1:-}" != "--nobuild" ]; then
  [ -f Temp/UnityLockfile ] && { echo "Unity lock is held: not building"; exit 3; }
  cmd //c "Tools\\build_release.cmd" > "$OUT/build_release.txt" 2>&1
  rc=$?
  cp -f Logs/unity_build_release.log "$OUT/unity_build_release.log" 2>/dev/null
  echo "build exit $rc"; grep -E "error CS|BUILD OK|BUILD FAILED" "$OUT/build_release.txt" | head
  [ $rc -ne 0 ] && exit 4
fi
run() { # <route> <tag> [extra args]
  local R=$1 TAG=$2; shift 2
  local D="$OUT/Release_${R}_${TAG}"
  mkdir -p "$D"
  if busy; then echo "skipping $R $TAG: machine busy"; return; fi
  cmd //c "Tools\\run_autotest.cmd $R 0 Release -vsync 0 -veyraMute $*" > "$D/run.txt" 2>&1
  cp -f Logs/stats.json "$D/stats.json"; cp -f Logs/player.log "$D/player.log"
  powershell -NoProfile -ExecutionPolicy Bypass -File Tools/verify_run.ps1 > "$D/verify.txt" 2>&1
  echo "== $R $TAG"; grep -E "segments|CPU main|hitches|p99" "$D/verify.txt" | head -5
  grep -E "\[AutoTest\] segment" "$D/player.log" | sed 's/^.*segment/  segment/' | cut -c1-220
  grep -E "physics steps per frame" "$D/player.log" | sed 's/^.*physics/  physics/'
}
if [ "${D2_NEW_ONLY:-0}" = "1" ]; then
  # after fdd2014c the -veyraD2Legacy switch is gone: current behaviour only
  run R_SMOKE new; run R_BRIDGES new; run R_DOWNTOWN_NIGHT new
else
  run R_SMOKE new;              run R_SMOKE legacy -veyraD2Legacy
  run R_BRIDGES legacy -veyraD2Legacy; run R_BRIDGES new
  run R_DOWNTOWN_NIGHT new;     run R_DOWNTOWN_NIGHT legacy -veyraD2Legacy
  run R_SMOKE hz50 -veyraFixedHz 50
  run R_SMOKE hz120 -veyraFixedHz 120
fi
python -I Tools/d2_bug170_summary.py "$OUT" | tee "$OUT/summary.txt"
