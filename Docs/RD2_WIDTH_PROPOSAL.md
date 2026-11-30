# RD2 road-width proposal (from the RD1 corridor audit; nothing rebuilt)

16556 samples every 10 m. 'Room' = the widest carriageway that keeps the centre line and leaves 4 m (AR, CO, SV) or 1 m (others) clear to the nearest building, parapet, wall, rising ground or water on both sides.

| Class | Lanes | Now (m) | Proposal (m) | Samples with room for it | Room p10 / median (m) | Recommended (m) | Kerb parking at the recommendation |
|---|---|---|---|---|---|---|---|
| MW | 3+3 divided | 32.0 | 36.0 | 68% (893) | 30.1 / 58.0 | **32.0** | n/a (9.5 m of shoulders / median) |
| EX | 2+2 divided | 24.0 | 28.0 | 78% (1201) | 22.1 / 58.0 | **24.0** | n/a (9.6 m of shoulders / median) |
| HW | 2+2 / 1+1 in mountains | 18.0 | 22.0 | 93% (1140) | 27.2 / 58.0 | **22.0** | n/a (8.0 m of shoulders / median) |
| AR | 2+2 + turn lane | 20.0 | 24.0 | 86% (1350) | 22.3 / 52.0 | **22.0** | yes (5.0 m beside 5 x 3.4 m lanes) |
| CO | 1+1 + parking | 11.0 | 14.0 | 90% (8609) | 13.5 / 25.8 | **13.5** | yes (6.7 m beside 2 x 3.4 m lanes) |
| SV | 1+1 wide | 12.0 | 14.0 | 88% (1074) | 9.7 / 52.0 | **12.0** | yes (4.8 m beside 2 x 3.6 m lanes) |
| MT | 1+1, no shoulder | 7.5 | 9.5 | 99% (1220) | 16.0 / 23.6 | **9.5** | n/a (3.0 m of shoulders / median) |
| RU | 1+1 | 7.0 | 9.0 | 98% (314) | 24.9 / 58.0 | **9.0** | n/a (2.5 m of shoulders / median) |
| GR | single track + passing bays | 5.5 | 7.0 | 100% (312) | 19.0 / 44.5 | **7.0** | n/a (3.5 m of shoulders / median) |
| RW | - | 45.0 | (no proposal) | - | 58.0 / 58.0 | 45.0 | - |

## Where the starting proposal does not fit (samples of 10 m, worst roads first)

- **MW**: R1 (285)
- **EX**: C1 (262)
- **HW**: H2 (67), H3 (12), H4 (3)
- **AR**: A1 (59), A2 (57), A4 (27), A7 (15), A3 (11), A8 (8)
- **CO**: D5-Y2150-0 (47), D5-Y2900-0 (47), D5-Y1850-0 (45), D5-Y2650-0 (44), D5-Y1600-0 (39), D5-X2600-0 (37)
- **SV**: A5 (32), A12 (26), A31 (18), A34 (17), A11 (15), A29 (8)
- **MT**: A19 (6), A18 (3)
- **RU**: A15 (6), A16 (1)

## What limits the narrower side (top-level object, samples)

- (nothing within 30 m): 7884
- World/Buildings: 4442
- World/Terrain: 2469
- World/PropColliders: 976
- World/CityMeshes: 667
- water: 57
- World/Shoulders: 43
- World/DriveSurface: 18

Not counted (spawned at run time, positions from the placement CSVs): street furniture, trees, signals, parked cars. The CSVs stay as they are, so a rebuild at these widths needs those props pushed outward at spawn by the width change of their road_id.

## Reading it (2026-11-30)

- **Method:** `Assets/_Veyra/Editor/RoadCorridorAudit.cs` (menu Veyra/World/Road Corridor Audit; batch `RoadCorridorAudit.BatchRun`) on
  `VeyraCity.unity`: every 10 m of every road, rays left and right 1 m above the road to 30 m against the scene's static colliders,
  plus water from `road_network_geometry.json` (river edge at the narrowest half-width, 17 m). The centre line is authoritative, so
  widening is symmetric. Raw data: `Logs/RD1/corridor_report.csv` (16,556 rows), `corridor_summary.txt`; this table:
  `python Tools/rd2_width_proposal.py`.
- **MW / EX:** the starting proposals (36 / 28 m) fit every at-grade stretch; the misfits are all on R1 (285 samples) and C1 (262), where
  their own elevated and bridge sections' concrete barriers are the limit. Widening those means rebuilding the structures, so the
  recommendation keeps 32 / 24 m (or: widen only the at-grade parts, a per-section rule).
- **AR 22 m** (not 24): A1, A2, A4 have buildings (`UBX_BLD-*`) and lamps closer than 24 m allows.
- **CO 13.5 m** (14 m fits 90 %): the misfits cluster in the Westhaven (D5) street grid; 14 m everywhere else plus 13.5 m (or 11 m kept)
  in that grid is the alternative.
- **SV stays 12 m:** 11 % of its samples already have less room than today (A5, A12, A31, A34, A11): buildings within 4 m of the kerb.
- **HW 22, MT 9.5, RU 9, GR 7 m** fit 93-100 % of their samples.
- **Not measured:** street furniture, trees, signals and parked cars are spawned at run time from the placement CSVs, which stay as they
  are; a rebuild needs them pushed outward at spawn by their road's width change. Lamps and props baked into the scene
  (`World/PropColliders`) were measured.
- **Decision (2026-11-30, BUG-183): the user approved the recommended widths:** MW 32, EX 24, HW 22, AR 22, CO 13.5, SV 12, MT 9.5,
  RU 9, GR 7 m (RW stays 45). The rebuild (derived width override, drive surface, markings, sidewalks, placement offsets) is the next
  session's job; the plan and the stretches that need care are in `Docs/HANDOFF.md`.
- **RD3 pilot and the user's decisions (2026-11-30, session 2B brief):** the D1 pilot (RD3, commit e6ff22127) is approved. **No centre turn
  lane on arterials:** AR keeps 2 + 2 lanes of 3.4 m from the centre line (`RoadPath.LaneOffset`), and its extra 2 m stays in the kerb
  lanes. Rollout order: D5 Westhaven alone next, then every remaining district in one go if D5's checks pass.
