using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using VeyraCity.Core;
using VeyraCity.World;

namespace VeyraCity.EditorTools
{
    /// <summary>
    /// World iteration 21 (BUG-121): placement-data props (lamps, trees, bushes) whose base lies inside the RENDERED
    /// carriageway stand in the traffic lanes since the B roads draw the wider drive surface. The data is the authority,
    /// so nothing is moved: such placements are skipped (removed from the InstancedPropRenderer cells) and the prop
    /// colliders are rebuilt so no capsule is left on the road.
    /// "Inside" = the base point and four points 0.75 m around it all lie on M_Asphalt triangles within 2 m of the base
    /// height (a lamp on the kerb line keeps its place). Idempotent: a second run removes nothing.
    /// Report: Logs/ITER/propclear.txt (every removed placement).
    /// RD3: first, props on the kerb or pavement of a widened road move outward with it (<see cref="MoveKerbside"/>).
    /// </summary>
    public static class PropRoadClear
    {
        const float Grid = 10f;
        const float Inset = 0.75f;
        /// <summary>RD3: the props this tool moved, "to" and "from" (the data position) per row; undone before every run.</summary>
        public const string MovesPath = "Assets/_Veyra/Data/Derived/prop_road_moves.csv";
        const float KerbBand = 3.3f;   // kerb (0.3 m) + the widest pavement (AR 3 m) behind roads.json's kerb line

        public static string Run()
        {
            var ipr = Object.FindAnyObjectByType<InstancedPropRenderer>();
            if (ipr == null) return "propclear: no InstancedPropRenderer in the open scene";
            GameObject world = null;
            foreach (var r in ipr.gameObject.scene.GetRootGameObjects()) if (r.name == "World") world = r;
            if (world == null) return "propclear: no World root";
            string moves = MoveKerbside(ipr, world.transform);

            var grid = new Dictionary<long, List<Vector3>>();
            long Key(float x, float z) => ((long)Mathf.FloorToInt(x / Grid) << 32) ^ (uint)Mathf.FloorToInt(z / Grid);
            int meshes = 0;
            foreach (var mf in world.GetComponentsInChildren<MeshFilter>(false))
            {
                if (mf.sharedMesh == null || mf.name.EndsWith("_LOD1") || mf.name.EndsWith("_LOD2")) continue;
                var mr = mf.GetComponent<MeshRenderer>();
                if (mr == null || !mr.enabled) continue;
                var sm = mr.sharedMaterials;
                var mesh = mf.sharedMesh;
                Vector3[] vv = null;
                var l2w = mf.transform.localToWorldMatrix;
                for (int si = 0; si < mesh.subMeshCount && si < sm.Length; si++)
                {
                    var m = sm[si];
                    if (m == null || !m.name.StartsWith("M_Asphalt")) continue;
                    if (vv == null) { vv = mesh.vertices; meshes++; }
                    var tt = mesh.GetTriangles(si);
                    for (int i = 0; i < tt.Length; i += 3)
                    {
                        var a = l2w.MultiplyPoint3x4(vv[tt[i]]); var b = l2w.MultiplyPoint3x4(vv[tt[i + 1]]); var c = l2w.MultiplyPoint3x4(vv[tt[i + 2]]);
                        float x0 = Mathf.Min(a.x, Mathf.Min(b.x, c.x)), x1 = Mathf.Max(a.x, Mathf.Max(b.x, c.x));
                        float z0 = Mathf.Min(a.z, Mathf.Min(b.z, c.z)), z1 = Mathf.Max(a.z, Mathf.Max(b.z, c.z));
                        if (x1 - x0 > 200f || z1 - z0 > 200f) continue;
                        for (float gx = Mathf.Floor(x0 / Grid) * Grid; gx <= x1; gx += Grid)
                            for (float gz = Mathf.Floor(z0 / Grid) * Grid; gz <= z1; gz += Grid)
                            {
                                long k = Key(gx + 0.01f, gz + 0.01f);
                                if (!grid.TryGetValue(k, out var lst)) grid[k] = lst = new List<Vector3>();
                                lst.Add(a); lst.Add(b); lst.Add(c);
                            }
                    }
                }
            }

            bool OnAsphalt(float x, float z, float y)
            {
                if (!grid.TryGetValue(Key(x, z), out var lst)) return false;
                for (int i = 0; i < lst.Count; i += 3)
                {
                    var a = lst[i]; var b = lst[i + 1]; var c = lst[i + 2];
                    float d = (b.z - c.z) * (a.x - c.x) + (c.x - b.x) * (a.z - c.z);
                    if (Mathf.Abs(d) < 1e-6f) continue;
                    float w0 = ((b.z - c.z) * (x - c.x) + (c.x - b.x) * (z - c.z)) / d;
                    float w1 = ((c.z - a.z) * (x - c.x) + (a.x - c.x) * (z - c.z)) / d;
                    float w2 = 1f - w0 - w1;
                    if (w0 < -1e-4f || w1 < -1e-4f || w2 < -1e-4f) continue;
                    if (Mathf.Abs(w0 * a.y + w1 * b.y + w2 * c.y - y) < 2f) return true;
                }
                return false;
            }

            var report = new StringBuilder("prototype,unity_x,unity_y,unity_z\n");
            var perProto = new Dictionary<string, int>();
            int removed = 0, kept = 0;
            var cells = new List<InstancedPropRenderer.Cell>();
            foreach (var cell in ipr.Cells)
            {
                if (cell.Placements == null || cell.Prototype < 0 || cell.Prototype >= ipr.Prototypes.Length) { cells.Add(cell); continue; }
                string name = ipr.Prototypes[cell.Prototype].Name;
                var p = new List<Vector4>(); var s = new List<float>();
                for (int i = 0; i < cell.Placements.Length; i++)
                {
                    var q = cell.Placements[i];
                    bool inside = OnAsphalt(q.x, q.z, q.y) && OnAsphalt(q.x + Inset, q.z, q.y) && OnAsphalt(q.x - Inset, q.z, q.y)
                                  && OnAsphalt(q.x, q.z + Inset, q.y) && OnAsphalt(q.x, q.z - Inset, q.y);
                    if (inside)
                    {
                        removed++;
                        perProto[name] = perProto.TryGetValue(name, out int n) ? n + 1 : 1;
                        report.Append($"{name},{q.x:F1},{q.y:F2},{q.z:F1}\n");
                        continue;
                    }
                    kept++;
                    p.Add(q);
                    s.Add(cell.Scales != null && i < cell.Scales.Length ? cell.Scales[i] : 1f);
                }
                if (p.Count == 0) continue;
                cell.Placements = p.ToArray();
                cell.Scales = s.ToArray();
                cells.Add(cell);
            }
            ipr.Cells = cells.ToArray();
            UnityEditor.EditorUtility.SetDirty(ipr);
            Directory.CreateDirectory("Logs/ITER");
            File.WriteAllText("Logs/ITER/propclear.txt", report.ToString());
            string colliders = PropColliderBuilder.Build(false);
            string by = string.Join(", ", perProto.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value}"));
            return $"Prop road clear: {moves}; {meshes} asphalt meshes, {removed} placements on the carriageway skipped ({by}), {kept:N0} kept; {colliders}";
        }

        /// <summary>
        /// RD3: a placement-data prop whose base lies between 0.5 m inside roads.json's kerb line and <see cref="KerbBand"/> behind it,
        /// on a widened road, moves straight out from the centre line by that road's width change at its station (away from each such
        /// road, so a junction corner moves out of both), so it keeps its place on the new pavement; its base snaps to a surface within 0.5 m (the new
        /// pavement). LampFill's lamps (cells of scale 1.0001) are skipped: LampFill places them at the new kerb itself. The previous
        /// run's moves (<see cref="MovesPath"/>) are undone first, so a re-run, or new widths, start from the data positions.
        /// </summary>
        static string MoveKerbside(InstancedPropRenderer ipr, Transform world)
        {
            var inv = CultureInfo.InvariantCulture;
            string Key(Vector4 v) => v.x.ToString("F3", inv) + "," + v.z.ToString("F3", inv);
            float F(string s) => float.Parse(s, inv);
            var undo = new Dictionary<string, Vector4>();
            if (File.Exists(MovesPath))
                foreach (var line in File.ReadAllLines(MovesPath).Skip(1))
                {
                    var f = line.Split(',');
                    if (f.Length >= 8) undo[Key(new Vector4(F(f[0]), F(f[1]), F(f[2]), F(f[3])))] = new Vector4(F(f[4]), F(f[5]), F(f[6]), F(f[7]));
                }
            WorldData.EnsureLoaded();
            Physics.SyncTransforms();
            var props = world.Find("PropColliders");
            var hits = new List<WorldData.RoadHit>();
            var ray = new RaycastHit[8];
            var log = new StringBuilder("to_x,to_y,to_z,to_yaw,from_x,from_y,from_z,from_yaw,prototype\n");
            int restored = 0, moved = 0, snapped = 0, regrounded = 0;
            var designHints = new Dictionary<int, int>();
            foreach (var cell in ipr.Cells)
            {
                if (cell.Placements == null || cell.Prototype < 0 || cell.Prototype >= ipr.Prototypes.Length) continue;
                if (cell.Scales != null && cell.Scales.Length > 0 && cell.Scales.All(s => Mathf.Approximately(s, 1.0001f))) continue;
                if (ipr.Prototypes[cell.Prototype].Name == InstancedPropRenderer.StreetTreePrototype) continue;   // W2: baked at the widened kerb already
                var bounds = cell.Bounds;
                for (int i = 0; i < cell.Placements.Length; i++)
                {
                    var q = cell.Placements[i];
                    if (undo.TryGetValue(Key(q), out var data)) { q = data; restored++; }
                    var pos = new Vector3(q.x, q.y, q.z);
                    WorldData.RoadsAt(pos, -(KerbBand + 1.5f), 3f, hits);
                    // away from every widened road whose kerb band holds the prop (a junction corner moves out of both)
                    var shift = Vector3.zero;
                    foreach (var h in hits)
                    {
                        var road = WorldData.Roads[h.Road];
                        if (!road.Widened) continue;
                        float kerb = road.DesignWidth * 0.5f, delta = road.HalfWidthAt(h.S) - kerb, x = h.Distance - kerb;
                        var outward = new Vector3(pos.x - h.Point.x, 0f, pos.z - h.Point.z);
                        if (delta < 0.01f || x < -0.5f || x > KerbBand || outward.sqrMagnitude < 1e-6f) continue;
                        shift += outward.normalized * delta;
                    }
                    if (shift.sqrMagnitude > 1e-6f)
                    {
                        var np = pos + shift;
                        float y = q.y, gd = float.MaxValue;
                        int n = Physics.RaycastNonAlloc(new Vector3(np.x, y + 0.5f, np.z), Vector3.down, ray, 1f, VeyraLayers.WorldMask, QueryTriggerInteraction.Ignore);
                        for (int k = 0; k < n; k++)
                            if ((props == null || !ray[k].collider.transform.IsChildOf(props)) && ray[k].distance < gd) { gd = ray[k].distance; y = ray[k].point.y; }
                        if (gd < float.MaxValue) snapped++;
                        var to = new Vector4(np.x, y, np.z, q.w);
                        log.Append(to.x.ToString("R", inv)).Append(',').Append(to.y.ToString("R", inv)).Append(',').Append(to.z.ToString("R", inv)).Append(',').Append(to.w.ToString("R", inv)).Append(',')
                           .Append(q.x.ToString("R", inv)).Append(',').Append(q.y.ToString("R", inv)).Append(',').Append(q.z.ToString("R", inv)).Append(',').Append(q.w.ToString("R", inv)).Append(',')
                           .Append(ipr.Prototypes[cell.Prototype].Name).Append('\n');
                        q = to;
                        bounds.Encapsulate(np);
                        moved++;
                    }
                    else if (DriveSurface.Changed.Count > 0 && BesideChanged(hits, designHints, out float roadY))
                    {
                        // T3: the road beside it moved (a junction blend lifted or lowered it): the prop stands on whatever is under it now,
                        // the topmost surface up to 1 m above that road (never a deck high above)
                        float top = Mathf.Max(q.y, roadY) + 1f, bottom = Mathf.Min(q.y, roadY) - 2f, best = float.NegativeInfinity;
                        int n = Physics.RaycastNonAlloc(new Vector3(pos.x, top, pos.z), Vector3.down, ray, top - bottom, VeyraLayers.WorldMask, QueryTriggerInteraction.Ignore);
                        for (int k = 0; k < n; k++)
                            if ((props == null || !ray[k].collider.transform.IsChildOf(props)) && ray[k].point.y > best) best = ray[k].point.y;
                        if (!float.IsNegativeInfinity(best) && Mathf.Abs(best - q.y) > 0.05f)
                        {
                            var to = new Vector4(q.x, best, q.z, q.w);
                            log.Append(to.x.ToString("R", inv)).Append(',').Append(to.y.ToString("R", inv)).Append(',').Append(to.z.ToString("R", inv)).Append(',').Append(to.w.ToString("R", inv)).Append(',')
                               .Append(q.x.ToString("R", inv)).Append(',').Append(q.y.ToString("R", inv)).Append(',').Append(q.z.ToString("R", inv)).Append(',').Append(q.w.ToString("R", inv)).Append(',')
                               .Append(ipr.Prototypes[cell.Prototype].Name).Append('\n');
                            bounds.Encapsulate(new Vector3(q.x, best, q.z));
                            q = to;
                            regrounded++;
                        }
                    }
                    cell.Placements[i] = q;
                }
                cell.Bounds = bounds;
            }
            File.WriteAllText(MovesPath, log.ToString());
            UnityEditor.AssetDatabase.ImportAsset(MovesPath);
            return $"RD3 kerbside props moved out with their widened road {moved} (based on a surface {snapped}; previous moves undone first {restored}; list {MovesPath}); T3 props stood on the surface beside a moved drive surface {regrounded}";
        }

        /// <summary>T3: a road among <paramref name="hits"/> whose drive-surface chunk there moved in this run's rebuild, and its designed height.</summary>
        static bool BesideChanged(List<WorldData.RoadHit> hits, Dictionary<int, int> designHints, out float roadY)
        {
            roadY = 0f;
            foreach (var h in hits)
            {
                if (!DriveSurface.Changed.Contains((h.Road, Mathf.FloorToInt(h.S / RoadWidthDeriver.ChunkM)))) continue;
                designHints.Clear();
                roadY = DriveSurface.DesignHeight(h.Road, h.S, h.Point, designHints);
                if (!float.IsNaN(roadY)) return true;
            }
            return false;
        }
    }
}
