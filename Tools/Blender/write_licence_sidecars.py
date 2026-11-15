"""
Write <download>.licence.json next to every downloaded zip in ArtSource/Downloads from the license.txt that
Sketchfab ships inside the zip. The sidecar is what the licence gate in process_downloaded_car.py checks.

  python -I Tools/Blender/write_licence_sidecars.py [<folder>]

<folder> defaults to <project>/ArtSource/Downloads, where <project> is VEYRA_PROJECT if set, else the folder that holds Tools
(E:/VeyraCity/ArtSource/Downloads on the original PC).

Zips without a readable licence, with a licence outside the allowed list, or whose name points at another game
get no sidecar (and are listed as REFUSED), so they can never enter the project.
"""
import glob
import json
import os
import re
import sys
import zipfile

# --- E0.1b paths ---
# VC_DOWNLOADS (the default folder; a folder given on the command line still wins) = <project>/ArtSource/Downloads.
# <project> = VEYRA_PROJECT if set; else the folder that holds this Tools folder (Tools/Blender -> 2 levels up) if it is a
# Unity project; else the current folder if it is one (a script pasted into an MCP console has no usable __file__); else
# E:/VeyraCity, the original PC's project, as before.
import os
_vc_root = os.environ.get("VEYRA_PROJECT", "")
if _vc_root:
    _vc_root = os.path.abspath(_vc_root).replace("\\", "/").rstrip("/")
else:
    _vc_file = globals().get("__file__")
    _vc_dirs = [os.path.join(os.path.dirname(os.path.abspath(_vc_file)), "..", "..")] if _vc_file else []
    try:
        _vc_dirs.append(os.getcwd())
    except OSError:
        pass
    _vc_root = "E:/VeyraCity"
    for _vc_dir in _vc_dirs:
        if os.path.isfile(os.path.join(_vc_dir, "ProjectSettings", "ProjectVersion.txt")):
            _vc_root = os.path.abspath(_vc_dir).replace("\\", "/").rstrip("/")
            break
VC_DOWNLOADS = _vc_root + "/ArtSource/Downloads"
# --- end E0.1b paths ---

ALLOWED = {"CC-BY-4.0": "CC-BY-4.0", "CC0": "CC0", "CC-BY-SA-4.0": None, "CC-BY-NC-4.0": None, "CC-BY-ND-4.0": None}
# Real car makers: the CC licence covers the modeller's work, not the maker's trademarks or body design. Such models
# may only enter as rebadged lookalikes (user decision 2026-11-10) and are flagged for a legal check before release.
REAL_BRANDS = ("lamborghini", "bugatti", "mclaren", "ferrari", "porsche", "rolls royce", "rolls-royce", "koenigsegg", "bmw",
               "aston martin", "chevrolet", "corvette", "mercedes", "audi", "nissan", "toyota", "honda", "ford", "dodge",
               "pagani", "maserati", "bentley", "jaguar", "lotus", "tesla", "subaru", "mazda", "mitsubishi", "volkswagen")
# Titles that point at models extracted from other games ("AC - ..." = Assetto Corsa).
RIPPED_HINTS = (r"^\s*ac\s*-", r"assetto", r"forza", r"\bnfs\b", r"need for speed", r"gran turismo", r"\bgt[67]\b", r"\bgta\b", r"ripped")
FORBIDDEN = ("gta", "grand theft", "liberty city", "rockstar", "cyberpunk", "night city", "forza", "need for speed",
             "nfs", "asphalt", "gran turismo", "burnout", "midnight club")


def forbidden(text):
    """Substring match ("GtaLC" must not slip through a word-boundary test); only "nfs" needs a boundary."""
    for w in FORBIDDEN:
        if w == "nfs":
            if re.search(r"(^|[^a-z])nfs([^a-z]|$)", text):
                return True
        elif w in text:
            return True
    return False


def parse(text):
    out = {}
    for key, pat in (("title", r"\*\s*title:\s*(.+)"), ("url", r"\*\s*source:\s*(\S+)"), ("author", r"\*\s*author:\s*(.+)"),
                     ("licence_raw", r"\*\s*license type:\s*(.+)")):
        m = re.search(pat, text)
        if m:
            out[key] = m.group(1).strip()
    if "author" in out:
        m = re.match(r"(.+?)\s*\((https?://[^)]+)\)", out["author"])
        if m:
            out["author"], out["author_url"] = m.group(1).strip(), m.group(2)
    if "licence_raw" in out:
        out["licence_code"] = out["licence_raw"].split()[0]
    return out


def main():
    folder = sys.argv[1] if len(sys.argv) > 1 else VC_DOWNLOADS
    for z in sorted(glob.glob(os.path.join(folder, "*.zip"))):
        base = os.path.basename(z).lower()
        side = os.path.splitext(z)[0] + ".licence.json"
        try:
            with zipfile.ZipFile(z) as f:
                name = next((n for n in f.namelist() if n.lower().endswith(("license.txt", "licence.txt"))), None)
                text = f.read(name).decode("utf-8", "replace") if name else ""
        except zipfile.BadZipFile:
            print("REFUSED (bad zip):", os.path.basename(z))
            continue
        info = parse(text)
        title = info.get("title", "").lower()
        if forbidden(base + " " + title) or any(re.search(p, title) for p in RIPPED_HINTS):
            print("REFUSED (other game's content):", os.path.basename(z))
            if os.path.exists(side):
                os.remove(side)
            continue
        lic = ALLOWED.get(info.get("licence_code", ""))
        if not lic or not info.get("author") or not info.get("url"):
            print("REFUSED (licence %r):" % info.get("licence_code"), os.path.basename(z))
            if os.path.exists(side):
                os.remove(side)
            continue
        brand = next((b for b in REAL_BRANDS if b in base.replace("_", " ") + " " + title), None)
        data = {
            "licence": lic,
            "licence_url": "https://creativecommons.org/licenses/by/4.0/" if lic == "CC-BY-4.0" else "https://creativecommons.org/publicdomain/zero/1.0/",
            "title": info.get("title", ""),
            "author": info["author"],
            "author_url": info.get("author_url", ""),
            "url": info["url"],
            "file": os.path.basename(z),
            "credit": '"%s" by %s (%s), licensed under %s' % (info.get("title", ""), info["author"], info["url"], lic),
            "evidence": "license.txt inside the downloaded zip",
        }
        if brand:
            data["real_brand"] = brand
            data["release_note"] = ("Depicts a real %s design. Allowed only rebadged under a fictional name with all marks "
                                    "removed (user decision 2026-11-10); legal check of the body design before any release." % brand.title())
        with open(side, "w", encoding="utf-8") as f:
            json.dump(data, f, indent=1)
        print("OK", lic, "|", info["author"], "|", info.get("title"))


main()
