using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VeyraCity.Core;
using VeyraCity.World;
using VeyraCity.World.Data;

namespace VeyraCity.EditorTools
{
    /// <summary>
    /// RD1: how wide each road could be without moving anything. For every road, every <see cref="Step"/> m along it: horizontal rays
    /// left and right of the centre line, <see cref="RayHeight"/> m above the road, up to <see cref="Reach"/> m, against the static
    /// colliders of the city scene (buildings, landmarks, parapets and tunnel walls, rising ground, other roads' embankments), and
    /// the distance to water (river edge, lake shore, coastline) from <c>road_network_geometry.json</c>. Per sample: the free corridor
    /// each side and what limits it; the widest carriageway that keeps the authoritative centre line (symmetric) and still leaves the
    /// sidewalk allowance on both sides (4 m in town: 3.2 m sidewalk, kerb, 0.5 m; a 1 m shoulder outside town). Runtime-spawned street
    /// props, parked cars and traffic are not in the edit-time scene and are not counted (their placement data is reported separately).
    /// Read-only and re-runnable: it changes nothing; writes <c>Logs/RD1/corridor_report.csv</c> and <c>corridor_summary.txt</c>.
    /// Batch (memory-heavy: it loads the whole city; run it alone): <c>-executeMethod VeyraCity.EditorTools.RoadCorridorAudit.BatchRun</c>.
    /// </summary>
    public static class RoadCorridorAudit
    {
        public const float Step = 10f, Reach = 30f, RayHeight = 1f, TownAllowance = 4f, RuralAllowance = 1f;
        const string Scene = "Assets/_Veyra/Scenes/VeyraCity.unity", GeometryJson = "Assets/_Veyra/Data/road_network_geometry.json";
        static readonly RaycastHit[] hits = new RaycastHit[32];
        const int WaterLayer = 4;   // Unity's built-in Water layer

        /// <summary>Classes with sidewalks (the 4 m allowance); the rest get a shoulder.</summary>
        public static bool Town(string cls) => cls == "AR" || cls == "CO" || cls == "SV";

        /// <summary>The widest symmetric carriageway for the free room each side (m), keeping <paramref name="allowance"/> clear on both.</summary>
        public static float MaxWidth(float left, float right, float allowance) => Mathf.Max(0f, 2f * (Mathf.Min(left, right) - allowance));

        [MenuItem("Veyra/World/Road Corridor Audit")]
        static void Menu() => Debug.Log(Run());

        public static void BatchRun()
        {
            int code = 0;
            try { Debug.Log(Run()); }
            catch (Exception e) { Debug.LogException(e); code = 1; }
            EditorApplication.Exit(code);
        }

        public static string Run()
        {
            if (EditorSceneManager.GetActiveScene().path != Scene)
            {
                if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return "cancelled";
                EditorSceneManager.OpenScene(Scene);
            }
            Physics.SyncTransforms();
            WorldData.EnsureLoaded();
            var water = WaterEdges(out float riverHalf);
            var inv = CultureInfo.InvariantCulture;
            var csv = new StringBuilder("road,cls,s,unity_x,unity_z,width_now,left_free,right_free,left_hit,right_hit,water_m,max_width\n");
            var byClass = new SortedDictionary<string, List<(float now, float max)>>();
            var limiters = new Dictionary<string, int>();
            int samples = 0;
            foreach (var road in WorldData.Roads)
            {
                string cls = road.Data.cls;
                float allowance = Town(cls) ? TownAllowance : RuralAllowance;
                if (!byClass.TryGetValue(cls, out var list)) byClass[cls] = list = new List<(float, float)>();
                for (float s = Step * 0.5f; s < road.Path.Length; s += Step)
                {
                    Vector3 c = road.Path.PositionAt(s);
                    Vector3 t = road.Path.TangentAt(s);
                    t.y = 0f;
                    if (t.sqrMagnitude < 1e-6f) continue;
                    t.Normalize();
                    var right = new Vector3(t.z, 0f, -t.x);
                    Vector3 o = c + Vector3.up * RayHeight;
                    float l = Free(o, -right, out string lHit), r = Free(o, right, out string rHit);
                    float w = WaterDistance(WorldCoordinates.FromUnity(c), water, riverHalf);
                    if (w < l) { l = w; lHit = "water"; }
                    if (w < r) { r = w; rHit = "water"; }
                    float max = MaxWidth(l, r, allowance);
                    list.Add((road.Data.width, max));
                    Count(limiters, l <= r ? lHit : rHit);
                    samples++;
                    csv.Append(road.Data.id).Append(',').Append(cls).Append(',').Append(s.ToString("0", inv)).Append(',')
                       .Append(c.x.ToString("0.0", inv)).Append(',').Append(c.z.ToString("0.0", inv)).Append(',')
                       .Append(road.Data.width.ToString("0.0", inv)).Append(',').Append(l.ToString("0.0", inv)).Append(',').Append(r.ToString("0.0", inv)).Append(',')
                       .Append(Csv(lHit)).Append(',').Append(Csv(rHit)).Append(',').Append(w >= Reach ? "" : w.ToString("0.0", inv)).Append(',')
                       .Append(max.ToString("0.0", inv)).Append('\n');
                }
            }
            string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs", "RD1"));
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "corridor_report.csv"), csv.ToString());
            var sum = new StringBuilder($"RD1 road corridor audit {DateTime.Now:yyyy-MM-dd HH:mm}: {samples} samples every {Step} m, rays at {RayHeight} m to {Reach} m, " +
                                        $"allowance {TownAllowance} m (AR, CO, SV) / {RuralAllowance} m (others), river half-width {riverHalf} m\n");
            sum.AppendLine("class,samples,width_now,max_width_p10,max_width_p25,max_width_median,share_already_at_or_under_now");
            foreach (var kv in byClass)
            {
                var maxes = kv.Value.Select(v => v.max).OrderBy(v => v).ToList();
                if (maxes.Count == 0) continue;
                float now = kv.Value[0].now;
                float under = kv.Value.Count(v => v.max <= v.now) / (float)kv.Value.Count;
                sum.AppendLine($"{kv.Key},{maxes.Count},{now:0.0},{Pct(maxes, 0.10f):0.0},{Pct(maxes, 0.25f):0.0},{Pct(maxes, 0.5f):0.0},{under:P0}");
            }
            sum.AppendLine("what limits the narrower side (samples):");
            foreach (var kv in limiters.OrderByDescending(k => k.Value).Take(25)) sum.AppendLine($"  {kv.Value,6}  {kv.Key}");
            File.WriteAllText(Path.Combine(dir, "corridor_summary.txt"), sum.ToString());
            return $"[RoadCorridorAudit] {samples} samples -> {dir}\n{sum}";
        }

        /// <summary>Free distance along <paramref name="dir"/> to the nearest static collider (none: <see cref="Reach"/>), and what it is.</summary>
        static float Free(Vector3 origin, Vector3 dir, out string what)
        {
            what = "";
            int n = Physics.RaycastNonAlloc(origin, dir, hits, Reach, ~0, QueryTriggerInteraction.Ignore);
            float best = Reach;
            for (int i = 0; i < n; i++)
            {
                var h = hits[i];
                if (h.distance >= best) continue;
                var rb = h.collider.attachedRigidbody;
                if (rb != null && !rb.isKinematic) continue;   // loose bodies are not part of the corridor
                if (h.collider.gameObject.layer == WaterLayer) continue;   // water is measured from the design data
                best = h.distance;
                what = Label(h.collider.transform);
            }
            return best;
        }

        /// <summary>The collider's top two hierarchy levels and its own name: enough to tell buildings, parapets and ground apart.</summary>
        static string Label(Transform t)
        {
            var parts = new List<string>();
            for (var x = t; x != null; x = x.parent) parts.Insert(0, x.name);
            return parts.Count <= 2 ? string.Join("/", parts) : parts[0] + "/" + parts[1] + "/.../" + parts[parts.Count - 1];
        }

        static string Csv(string s) => s.IndexOf(',') >= 0 ? "\"" + s.Replace("\"", "'") + "\"" : s;

        static void Count(Dictionary<string, int> d, string key)
        {
            if (string.IsNullOrEmpty(key)) key = "(nothing within reach)";
            int slash = key.IndexOf('/');
            key = slash > 0 ? key.Substring(0, key.IndexOf('/', slash + 1) > 0 ? key.IndexOf('/', slash + 1) : key.Length) : key;   // top two levels
            d.TryGetValue(key, out int n);
            d[key] = n + 1;
        }

        static float Pct(List<float> sorted, float p) => sorted[Mathf.Clamp(Mathf.RoundToInt(p * (sorted.Count - 1)), 0, sorted.Count - 1)];

        /// <summary>Water edges in data coordinates (x east, y north): the river centre line (its edge is <paramref name="riverHalf"/> out,
        /// the narrowest half-width, so the room it leaves is never understated), the lake shore and the coastline.</summary>
        static List<(Vector2 a, Vector2 b, bool river)> WaterEdges(out float riverHalf)
        {
            var d = RoadNetwork.Parse(File.ReadAllText(GeometryJson), GeometryJson);
            riverHalf = d.RiverWidthM != null && d.RiverWidthM.Length > 0 ? d.RiverWidthM[0] * 0.5f : 17f;
            var edges = new List<(Vector2, Vector2, bool)>();
            void Add(float[][] pts, bool closed, bool river)
            {
                if (pts == null) return;
                for (int i = 0; i + 1 < pts.Length; i++) edges.Add((new Vector2(pts[i][0], pts[i][1]), new Vector2(pts[i + 1][0], pts[i + 1][1]), river));
                if (closed && pts.Length > 2) edges.Add((new Vector2(pts[pts.Length - 1][0], pts[pts.Length - 1][1]), new Vector2(pts[0][0], pts[0][1]), river));
            }
            Add(d.RiverCentreline, false, true);
            Add(d.LakePolygon, true, false);
            Add(d.Coastline, false, false);
            return edges;
        }

        static float WaterDistance(Vector2 p, List<(Vector2 a, Vector2 b, bool river)> edges, float riverHalf)
        {
            float best = Reach;
            foreach (var e in edges)
            {
                Vector2 ab = e.b - e.a;
                float u = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p - e.a, ab) / ab.sqrMagnitude) : 0f;
                float dist = Vector2.Distance(p, e.a + ab * u) - (e.river ? riverHalf : 0f);
                if (dist < best) best = Mathf.Max(0f, dist);
            }
            return best;
        }
    }
}
