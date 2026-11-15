"""
Run process_downloaded_car.py in headless Blender for every car in ArtSource/Vehicles/car_map.json.

  python -I Tools/Blender/process_all_cars.py [--only id1,id2] [--jobs 3] [--blender "D:/New folder/blender.exe"]

Each car writes ArtSource/Vehicles/<id>/{<id>.fbx, materials.json, textures/, process_report.json, <id>_preview.png};
Blender's log goes to Logs/A8/blender_<id>.log. A summary table is printed and saved to Logs/A8/process_summary.json.
These folders are in the project: $VEYRA_PROJECT, else the folder that holds Tools/ (E:/VeyraCity on the original PC).
Without --blender, Blender is $VEYRA_BLENDER, else D:/New folder/blender.exe if it exists (the original PC), else
blender on PATH, else the newest <Program Files>/Blender Foundation/*/blender.exe. Blender runs with TEMP and TMP set
to <temp>/VeyraCity, where <temp> is $VEYRA_TEMP, else Temp on the project's drive (E:/Temp on the original PC).
"""
import json
import os
import subprocess
import sys
from concurrent.futures import ThreadPoolExecutor

# --- E0.1b paths ---
# ROOT: $VEYRA_PROJECT, else the Unity project that holds this Tools/Blender folder, else the current folder if it is
# one, else E:/VeyraCity. process_downloaded_car.py finds the same ROOT (same rules, run from SCRIPT, same environment).
# VC_BLENDER_TEMP (Blender's TEMP/TMP): <temp>/VeyraCity, where <temp> is $VEYRA_TEMP, else Temp on the project's drive.
# VC_BLENDER (default of --blender): $VEYRA_BLENDER, else D:/New folder/blender.exe if it exists, else blender on PATH,
# else the newest <Program Files>/Blender Foundation/*/blender.exe, else D:/New folder/blender.exe (fails as before).
import glob as _vc_glob
import os
import shutil as _vc_shutil
_vc_file = globals().get("__file__")
_vc_dirs = []
if isinstance(_vc_file, str) and _vc_file:
    _vc_dirs.append(os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(_vc_file)))))  # Tools/Blender/x -> project
try:
    _vc_dirs.append(os.getcwd())
except OSError:
    pass
ROOT = os.environ.get("VEYRA_PROJECT", "").strip().strip('"')
if ROOT:
    ROOT = os.path.abspath(ROOT).replace("\\", "/")
else:
    ROOT = "E:/VeyraCity"
    for _vc_dir in _vc_dirs:
        if os.path.isfile(os.path.join(_vc_dir, "ProjectSettings", "ProjectVersion.txt")):
            ROOT = _vc_dir.replace("\\", "/")
            break
MAP = ROOT + "/ArtSource/Vehicles/car_map.json"
DL = ROOT + "/ArtSource/Downloads"
SCRIPT = ROOT + "/Tools/Blender/process_downloaded_car.py"
LOGS = ROOT + "/Logs/A8"
_vc_temp = os.environ.get("VEYRA_TEMP", "").strip().strip('"')
_vc_temp = os.path.abspath(_vc_temp).replace("\\", "/") if _vc_temp else os.path.splitdrive(ROOT)[0] + "/Temp"
VC_BLENDER_TEMP = _vc_temp + "/VeyraCity"
VC_BLENDER = os.environ.get("VEYRA_BLENDER", "").strip().strip('"')
if VC_BLENDER:
    VC_BLENDER = os.path.normpath(VC_BLENDER).replace("\\", "/")
elif os.path.isfile("D:/New folder/blender.exe"):
    VC_BLENDER = "D:/New folder/blender.exe"
elif _vc_shutil.which("blender"):
    VC_BLENDER = os.path.normpath(_vc_shutil.which("blender")).replace("\\", "/")
else:
    _vc_pf = os.environ.get("ProgramFiles") or "C:/Program Files"
    _vc_found = _vc_glob.glob(os.path.join(_vc_glob.escape(_vc_pf), "Blender Foundation", "*", "blender.exe"))
    # newest version last: "Blender 4.10" sorts after "Blender 4.9"
    _vc_found.sort(key=lambda p: [int(t) for t in "".join(c if c in "0123456789" else " " for c in os.path.basename(os.path.dirname(p))).split()])
    VC_BLENDER = os.path.normpath(_vc_found[-1]).replace("\\", "/") if _vc_found else "D:/New folder/blender.exe"
# --- end E0.1b paths ---


def opt(name, default):
    return sys.argv[sys.argv.index(name) + 1] if name in sys.argv else default


def run(car, blender):
    cmd = [blender, "-b", "--factory-startup", "--python", SCRIPT, "--",
           "--src", DL + "/" + car["src"], "--id", car["id"], "--name", car["name"], "--length", str(car.get("length", 0))]
    for k in ("part", "strip", "paint", "flip"):
        if car.get(k):
            cmd += ["--" + k, str(car[k])]
    if car.get("fixLivery"):
        cmd += ["--fix", car["fixLivery"]]
    if car.get("blank"):
        cmd += ["--blank", json.dumps(car["blank"])]
    if car.get("stripBox"):
        cmd += ["--stripbox", json.dumps(car["stripBox"])]
    if car.get("realBrand"):
        cmd += ["--checkviews", "1"]
    if car.get("forceLength"):
        cmd += ["--forcelen", "1"]
    if car.get("stripFaces"):
        cmd += ["--stripfaces", json.dumps(car["stripFaces"])]
    env = dict(os.environ, TEMP=VC_BLENDER_TEMP, TMP=VC_BLENDER_TEMP)
    log = os.path.join(LOGS, "blender_%s.log" % car["id"])
    with open(log, "w", encoding="utf-8", errors="replace") as f:
        p = subprocess.run(cmd, stdout=f, stderr=subprocess.STDOUT, env=env, timeout=1800)
    rep_path = os.path.join(ROOT, "ArtSource/Vehicles", car["id"], "process_report.json")
    rep = json.load(open(rep_path)) if os.path.exists(rep_path) and p.returncode == 0 else None
    refused = None
    for line in open(log, encoding="utf-8", errors="replace"):
        if "REFUSED" in line or "Error" in line or "Traceback" in line:
            refused = (refused or "") + line.strip()[:200] + " | "
    return car["id"], p.returncode, rep, refused


def main():
    os.makedirs(LOGS, exist_ok=True)
    os.makedirs(VC_BLENDER_TEMP, exist_ok=True)  # Blender's TEMP/TMP; it may not exist yet on a new PC
    cars = json.load(open(MAP, encoding="utf-8"))["cars"]
    only = opt("--only", "")
    if only:
        keep = set(only.split(","))
        cars = [c for c in cars if c["id"] in keep]
    blender = opt("--blender", VC_BLENDER)
    jobs = int(opt("--jobs", "3"))
    # the processed report of an earlier run must not be mistaken for this run's result
    for c in cars:
        rp = os.path.join(ROOT, "ArtSource/Vehicles", c["id"], "process_report.json")
        if os.path.exists(rp):
            os.remove(rp)
    with ThreadPoolExecutor(max_workers=jobs) as ex:
        results = list(ex.map(lambda c: run(c, blender), cars))
    summary = []
    print("%-20s %4s %6s %-22s %-22s %9s %7s %6s %s" % ("id", "rc", "wheels", "dims (w,h,l)", "front", "LOD0", "wheels", "hull", "notes"))
    for cid, rc, rep, err in results:
        if rep is None:
            print("%-20s %4s FAILED %s" % (cid, rc, err or ""))
            summary.append({"id": cid, "ok": False, "rc": rc, "error": err})
            continue
        fr = rep.get("front", {})
        t = rep.get("tris", {})
        print("%-20s %4s %6s %-22s %-22s %9s %7s %6s %s" % (
            cid, rc, rep.get("wheels_ok"), rep.get("dimensions"), "flip=%s named=%s/%s" % (fr.get("flipped"), fr.get("front_named"), fr.get("rear_named")),
            t.get("Body_LOD0"), t.get("wheels"), t.get("UCX_Body_faces"), "" if rep.get("wheels_ok") else rep.get("hubs_found")))
        summary.append({"id": cid, "ok": bool(rep.get("wheels_ok")), "report": rep})
    json.dump(summary, open(os.path.join(LOGS, "process_summary.json"), "w"), indent=1)


main()
