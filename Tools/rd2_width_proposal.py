"""RD2: a road-width proposal from the RD1 corridor audit (Logs/RD1/corridor_report.csv). No world change.

For each road class: today's width, the starting proposal, how many 10 m samples have room for it (the audit's max_width keeps
the centre line and the sidewalk / shoulder allowance), and a recommendation = the proposal capped at the 10th percentile of the
room available (rounded down to 0.5 m), so at least 90 % of the class fits without moving buildings, parapets or ground. Lists the
roads with the most samples that do not fit, and whether parked cars keep a 2.2 m bay beside the traffic lanes.
Run: python Tools/rd2_width_proposal.py  ->  Logs/RD1/width_proposal.md"""
import csv
import math
import os
from collections import defaultdict

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, "Logs", "RD1", "corridor_report.csv")
OUT = os.path.join(ROOT, "Logs", "RD1", "width_proposal.md")

# class: (starting proposal m, traffic lanes in total, lane width m, design note)
PROPOSAL = {
    "MW": (36.0, 6, 3.75, "3+3 divided"),
    "EX": (28.0, 4, 3.6, "2+2 divided"),
    "HW": (22.0, 4, 3.5, "2+2 / 1+1 in mountains"),
    "AR": (24.0, 5, 3.4, "2+2 + turn lane"),
    "CO": (14.0, 2, 3.4, "1+1 + parking"),
    "SV": (14.0, 2, 3.6, "1+1 wide"),
    "MT": (9.5, 2, 3.25, "1+1, no shoulder"),
    "RU": (9.0, 2, 3.25, "1+1"),
    "GR": (7.0, 1, 3.5, "single track + passing bays"),
}
PARK_BAY = 2.2


def pct(sorted_vals, p):
    if not sorted_vals:
        return float("nan")
    return sorted_vals[min(len(sorted_vals) - 1, max(0, round(p * (len(sorted_vals) - 1))))]


def main():
    rows = list(csv.DictReader(open(SRC, newline="", encoding="utf-8")))
    by_cls = defaultdict(list)
    for r in rows:
        by_cls[r["cls"]].append(r)
    out = ["# RD2 road-width proposal (from the RD1 corridor audit; nothing rebuilt)", "",
           f"{len(rows)} samples every 10 m. 'Room' = the widest carriageway that keeps the centre line and leaves 4 m (AR, CO, SV) "
           "or 1 m (others) clear to the nearest building, parapet, wall, rising ground or water on both sides.", "",
           "| Class | Lanes | Now (m) | Proposal (m) | Samples with room for it | Room p10 / median (m) | Recommended (m) | Kerb parking at the recommendation |",
           "|---|---|---|---|---|---|---|---|"]
    misfits = {}
    for cls in sorted(by_cls, key=lambda c: list(PROPOSAL).index(c) if c in PROPOSAL else 99):
        rs = by_cls[cls]
        now = float(rs[0]["width_now"])
        room = sorted(float(r["max_width"]) for r in rs)
        if cls not in PROPOSAL:
            out.append(f"| {cls} | - | {now:.1f} | (no proposal) | - | {pct(room, 0.1):.1f} / {pct(room, 0.5):.1f} | {now:.1f} | - |")
            continue
        prop, lanes, lane_w, note = PROPOSAL[cls]
        fit = sum(1 for v in room if v >= prop) / len(room)
        rec = max(now, min(prop, math.floor(pct(room, 0.10) * 2) / 2))
        spare = rec - lanes * lane_w
        if cls in ("CO", "AR", "SV"):   # town classes park at the kerb; the others never do
            park = ("yes" if spare >= 2 * PARK_BAY else "one side" if spare >= PARK_BAY else "no") + f" ({spare:.1f} m beside {lanes} x {lane_w} m lanes)"
        else:
            park = f"n/a ({spare:.1f} m of shoulders / median)"
        out.append(f"| {cls} | {note} | {now:.1f} | {prop:.1f} | {fit:.0%} ({len(room)}) | {pct(room, 0.1):.1f} / {pct(room, 0.5):.1f} | "
                   f"**{rec:.1f}** | {park} |")
        bad = defaultdict(int)
        for r in rs:
            if float(r["max_width"]) < prop:
                bad[r["road"]] += 1
        misfits[cls] = sorted(bad.items(), key=lambda kv: -kv[1])[:6]
    out += ["", "## Where the starting proposal does not fit (samples of 10 m, worst roads first)", ""]
    for cls, items in misfits.items():
        if items:
            out.append(f"- **{cls}**: " + ", ".join(f"{road} ({n})" for road, n in items))
    limit = defaultdict(int)
    for r in rows:
        side = r["left_hit"] if float(r["left_free"]) <= float(r["right_free"]) else r["right_hit"]
        limit["/".join((side or "(nothing within 30 m)").split("/")[:2])] += 1
    out += ["", "## What limits the narrower side (top-level object, samples)", ""]
    out += [f"- {k}: {v}" for k, v in sorted(limit.items(), key=lambda kv: -kv[1])[:12]]
    out += ["", "Not counted (spawned at run time, positions from the placement CSVs): street furniture, trees, signals, parked cars. "
            "The CSVs stay as they are, so a rebuild at these widths needs those props pushed outward at spawn by the width change "
            "of their road_id."]
    open(OUT, "w", encoding="utf-8").write("\n".join(out) + "\n")
    print("\n".join(out))


if __name__ == "__main__":
    main()
