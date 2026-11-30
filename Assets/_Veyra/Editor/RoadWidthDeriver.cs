using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using VeyraCity.World;

namespace VeyraCity.EditorTools
{
    /// <summary>
    /// RD3 (BUG-183): derives <c>Data/Derived/road_widths.json</c> from <see cref="RoadWidthProfile"/> (the approved widths, the pilot
    /// districts), the road structures and the RD1 corridor audit. Every 2 m of a road whose class the profile widens keeps
    /// roads.json's width where it is outside the profile's districts, on a structure (bridge, elevated, tunnel), or where the audit's
    /// fixed room (buildings, walls, parapets, other roads, water; <see cref="RoadCorridorAudit.Soft"/> limits ignored) is narrower
    /// than the new width; a widened run shorter than <see cref="RoadWidthProfile.MinRunM"/> between kept stretches (or shorter than the
    /// taper at a road end) keeps it too. <see cref="RoadPath.WidthAt"/> tapers outside the kept stretches. roads.json never changes.
    /// Menu Veyra/World/Derive Road Widths (RD3), WorldBuildBatch step <c>widths</c>. Idempotent (the JSON is rewritten); report
    /// Logs/RD3/road_widths.txt.
    /// </summary>
    public static class RoadWidthDeriver
    {
        public const string ProfilePath = "Assets/_Veyra/Resources/World/RoadWidthProfile.asset";
        public const string DerivedPath = "Assets/_Veyra/Data/Derived/road_widths.json";
        public const string AuditCsv = "Logs/RD1/corridor_report.csv";
        const float Grid = 2f;

        [MenuItem("Veyra/World/Derive Road Widths (RD3)")]
        static void Menu() => Debug.Log(Run(AuditCsv));

        /// <summary>Batch: <c>-executeMethod VeyraCity.EditorTools.RoadWidthDeriver.BatchRun [-veyraAuditDir dir]</c>. With a directory
        /// it first runs the corridor audit into it (loads the city; run it alone) and derives from that report. Never saves the scene.</summary>
        public static void BatchRun()
        {
            int code = 0;
            try
            {
                var args = Environment.GetCommandLineArgs();
                int i = Array.IndexOf(args, "-veyraAuditDir");
                string csv = AuditCsv;
                if (i >= 0 && i + 1 < args.Length) { Debug.Log(RoadCorridorAudit.Run()); csv = Path.Combine(args[i + 1], "corridor_report.csv"); }
                Debug.Log(Run(csv));
            }
            catch (Exception e) { Debug.LogException(e); code = 1; }
            EditorApplication.Exit(code);
        }

        public static string Run(string auditCsv)
        {
            var profile = AssetDatabase.LoadAssetAtPath<RoadWidthProfile>(ProfilePath)
                          ?? throw new InvalidOperationException($"no RoadWidthProfile at {ProfilePath}");
            var audit = ReadAudit(auditCsv);
            WorldData.Reload();
            WorldData.EnsureLoaded();
            var log = new StringBuilder($"RD3 road widths {DateTime.Now:yyyy-MM-dd HH:mm}: profile v{profile.Version}, districts " +
                                        $"[{string.Join(",", profile.Districts)}], taper {profile.TaperM} m, min run {profile.MinRunM} m, audit {auditCsv}\n");
            log.AppendLine("road,cls,design_m,width_m,length_m,widened_m,kept_scope_m,kept_structure_m,kept_room_m,kept_short_m,spans");
            var outRoads = new List<RoadWidthJson>();
            var inv = CultureInfo.InvariantCulture;
            foreach (var road in WorldData.Roads)
            {
                if (!profile.TryGetWidth(road.Data.cls, out float width) || width <= road.DesignWidth + 0.01f) continue;
                if (road.Path.Closed) { log.AppendLine($"{road.Data.id}: closed road skipped (no taper across its seam)"); continue; }
                float len = road.Path.Length;
                int n = Mathf.FloorToInt(len / Grid) + 1;
                var keep = new bool[n];
                float scope = 0f, structure = 0f, room = 0f;
                audit.TryGetValue(road.Data.id, out var fixedRoom);
                for (int k = 0; k < n; k++)
                {
                    float s = Mathf.Min(k * Grid, len);
                    var p = road.Path.PositionAt(s);
                    if (profile.Districts.Length > 0 && Array.IndexOf(profile.Districts, WorldData.DistrictAt(p)?.id) < 0) { keep[k] = true; scope += Grid; }
                    else if (road.StructureAt(road.Path.SegmentAt(s)) != StructureKind.None) { keep[k] = true; structure += Grid; }
                    else if (fixedRoom != null && Room(fixedRoom, s) < width - 0.05f) { keep[k] = true; room += Grid; }
                }
                if (fixedRoom == null) log.AppendLine($"{road.Data.id}: not in the audit (room not checked)");
                int keptBefore = keep.Count(b => b);
                var spans = Spans(keep, Grid, len, profile.MinRunM, profile.TaperM);
                float shortRuns = (keep.Count(b => b) - keptBefore) * Grid;
                float kept = 0f;
                for (int i = 0; i + 1 < spans.Length; i += 2) kept += spans[i + 1] - spans[i];
                if (kept >= len - 0.01f) continue;   // nothing left to widen
                log.AppendLine($"{road.Data.id},{road.Data.cls},{road.DesignWidth:0.0},{width:0.0},{len:0},{len - kept:0},{scope:0},{structure:0},{room:0},{shortRuns:0}," +
                               string.Join(" ", Enumerable.Range(0, spans.Length / 2).Select(i => $"{spans[2 * i].ToString("0", inv)}-{spans[2 * i + 1].ToString("0", inv)}")));
                outRoads.Add(new RoadWidthJson { id = road.Data.id, width = width, keep = spans });
            }
            var file = new RoadWidthsFile
            {
                profileVersion = profile.Version,
                generated = DateTime.Now.ToString("yyyy-MM-dd HH:mm", inv),
                districts = profile.Districts,
                taperM = profile.TaperM,
                roads = outRoads.ToArray(),
            };
            Directory.CreateDirectory(Path.GetDirectoryName(DerivedPath));
            File.WriteAllText(DerivedPath, JsonUtility.ToJson(file, true));
            AssetDatabase.ImportAsset(DerivedPath, ImportAssetOptions.ForceSynchronousImport);
            profile.Derived = AssetDatabase.LoadAssetAtPath<TextAsset>(DerivedPath);
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
            WorldData.Reload();
            log.AppendLine($"{outRoads.Count} roads widened -> {DerivedPath}");
            Directory.CreateDirectory("Logs/RD3");
            File.WriteAllText("Logs/RD3/road_widths.txt", log.ToString());
            return log.ToString();
        }

        /// <summary>
        /// RD3 batch (WorldBuildBatch <c>-veyraRoadScope</c>): the 100 m chunks (as DriveSurface / ShoulderSurface number them) that the
        /// widening changes: the widened stretches and tapers, and every road chunk whose carriageway comes within 6 m of one.
        /// DriveSurface carves terrain and ShoulderSurface rebuilds only these; null = the whole city (menus). A city-wide re-run of the
        /// shoulders is not idempotent (each run follows terrain the previous one raised), so the pilot leaves the rest untouched.
        /// </summary>
        public static HashSet<(int road, int chunk)> Scope;
        public const float ChunkM = 100f;
        public static bool InScope(int road, float s) => Scope == null || Scope.Contains((road, Mathf.FloorToInt(s / ChunkM)));

        public static HashSet<(int road, int chunk)> EditScope(float reach = 6f)
        {
            WorldData.EnsureLoaded();
            var roads = WorldData.Roads;
            var set = new HashSet<(int, int)>();
            var hits = new List<WorldData.RoadHit>();
            for (int r = 0; r < roads.Count; r++)
            {
                var path = roads[r].Path;
                for (float s = 0f; s <= path.Length; s += 4f)
                {
                    int c = Mathf.FloorToInt(s / ChunkM);
                    if (set.Contains((r, c))) continue;
                    WorldData.RoadsAt(path.PositionAt(s), -(roads[r].HalfWidthAt(s) + reach), 3f, hits);
                    foreach (var h in hits)
                    {
                        var q = roads[h.Road];
                        if (q.Widened && q.WidthAt(h.S) > q.DesignWidth + 0.01f) { set.Add((r, c)); break; }
                    }
                }
            }
            return set;
        }

        /// <summary>The audit's fixed room at station s: the sample within 5 m (samples every 10 m from 5 m), else unlimited.</summary>
        static float Room(SortedList<float, float> rows, float s)
        {
            float best = float.MaxValue, room = float.MaxValue;
            foreach (var kv in rows)
            {
                float d = Mathf.Abs(kv.Key - s);
                if (d < best) { best = d; room = kv.Value; }
                else if (kv.Key > s) break;
            }
            return best <= RoadCorridorAudit.Step * 0.5f + 0.01f ? room : float.MaxValue;
        }

        /// <summary>road id -> (s, max_width_fixed) from the RD1 corridor report; throws when the fixed columns are missing.</summary>
        static Dictionary<string, SortedList<float, float>> ReadAudit(string path)
        {
            if (!File.Exists(path)) throw new FileNotFoundException($"no corridor audit at {path} (run Veyra/World/Road Corridor Audit)");
            var lines = File.ReadAllLines(path);
            var head = lines[0].Split(',');
            int iRoad = Array.IndexOf(head, "road"), iS = Array.IndexOf(head, "s"), iFixed = Array.IndexOf(head, "max_width_fixed");
            if (iRoad < 0 || iS < 0 || iFixed < 0) throw new FormatException($"{path}: no max_width_fixed column (re-run the RD3 audit)");
            var d = new Dictionary<string, SortedList<float, float>>();
            for (int i = 1; i < lines.Length; i++)
            {
                var f = SplitCsv(lines[i]);
                if (f.Count <= iFixed) continue;
                if (!d.TryGetValue(f[iRoad], out var l)) d[f[iRoad]] = l = new SortedList<float, float>();
                l[float.Parse(f[iS], CultureInfo.InvariantCulture)] = float.Parse(f[iFixed], CultureInfo.InvariantCulture);
            }
            return d;
        }

        static List<string> SplitCsv(string line)
        {
            var r = new List<string>();
            var sb = new StringBuilder();
            bool q = false;
            foreach (char c in line)
            {
                if (c == '"') q = !q;
                else if (c == ',' && !q) { r.Add(sb.ToString()); sb.Clear(); }
                else sb.Append(c);
            }
            r.Add(sb.ToString());
            return r;
        }

        /// <summary>
        /// Keep flags every <paramref name="grid"/> m -> [s0, s1] pairs of kept stretches. A widened run between two kept stretches
        /// shorter than <paramref name="minRun"/>, or at a road end shorter than <paramref name="taper"/>, is kept too (it would
        /// never reach the new width). The flags are updated in place.
        /// </summary>
        public static float[] Spans(bool[] keep, float grid, float length, float minRun, float taper)
        {
            int n = keep.Length;
            for (int a = 0; a < n;)
            {
                if (keep[a]) { a++; continue; }
                int b = a;
                while (b + 1 < n && !keep[b + 1]) b++;
                bool before = a > 0, after = b < n - 1;
                float run = (b - a + 1) * grid;
                if ((before && after && run < minRun) || (before != after && run < taper))
                    for (int k = a; k <= b; k++) keep[k] = true;
                a = b + 1;
            }
            var spans = new List<float>();
            for (int a = 0; a < n;)
            {
                if (!keep[a]) { a++; continue; }
                int b = a;
                while (b + 1 < n && keep[b + 1]) b++;
                spans.Add(a == 0 ? 0f : Mathf.Max(0f, (a - 0.5f) * grid));
                spans.Add(b == n - 1 ? length : Mathf.Min(length, (b + 0.5f) * grid));
                a = b + 1;
            }
            return spans.ToArray();
        }
    }
}
