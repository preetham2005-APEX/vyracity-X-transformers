using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VeyraCity.VehiclePhysics;
using VeyraCity.World;
using VeyraCity.World.Data;

namespace VeyraCity.EditorTools
{
    /// <summary>
    /// BUG-108: one drivable collision surface for the whole road network, so the car never meets the steps where blockout
    /// pieces, C2 ease ribbons, artefact patches and crossing roads overlap at different heights (Logs/BUG108/wall_probe.txt).
    /// <list type="number">
    /// <item>Every road except runways gets a collision-only ribbon (non-convex MeshCollider, VehicleSurface, no renderer) on its
    /// eased profile (<see cref="RoadProfileEaser"/>) + 3.2 cm, flat across the carriageway, in 100 m chunks under World/DriveSurface.</item>
    /// <item>Junctions: where a road's centre line enters the carriageway of a stronger road (class rank, then width) within
    /// 2.4 m of height (a real grade separation has 4.5 m or more), the weaker road takes the stronger road's surface there
    /// and ramps back to its own profile along the road (~2.5 % extra grade, 6–80 m), so crossing surfaces meet without a step.</item>
    /// <item>Road colliders (blockout CityMeshes, ease/patch/deck ribbons) lose the triangles that stand in a carriageway: any
    /// sampled point more than 4 cm above the drive surface (up to +2.5 m), or a steep face reaching within -1.2 / +2.5 m
    /// (kerbs, slabs, patches and crossing ribbons in the lane); surfaces under the drive surface stay; the median of divided
    /// roads (|offset| &lt; 1.5 m) keeps its barriers. The original mesh is kept on <see cref="DriveSurfaceSource"/>.</item>
    /// <item>Terrain inside any carriageway (+1 m) that rises above 0.3 m below the drive surface is lowered to that (lowest of
    /// all roads there); in tunnels only up to 6 m above the road, so the hill over the bore stays.</item>
    /// </list>
    /// Render meshes are untouched. Idempotent: originals are restored and everything is rebuilt; terrain only goes down to the
    /// same targets.
    /// </summary>
    public static class DriveSurface
    {
        const string RootName = "DriveSurface";
        public const string MeshDir = "Assets/_Veyra/World/Generated/DriveSurface";
        const string TerrainBackup = "Assets/_Veyra/World/Generated/TerrainBackup~";
        const float Step = 2f, Raise = 0.032f, MaxDy = 2.5f, ChunkLength = 100f, ColumnSpacing = 2.5f, MedianHalf = 1.5f;
        const float ClipBelow = 1.2f, ClipAbove = 2.5f, CarveDepth = 0.3f, TunnelEnvelope = 6f, BlendMax = 2.4f, Proud = 0.04f, SeamMargin = 10f, RawDy = 12f;

        static int[] order, position;
        static float[][] centre; // centre surface height per road per Step sample
        static List<int>[] winners;
        /// <summary>Per (weaker road, stronger road): where the weaker road's centre line lies inside the stronger carriageway
        /// at a similar height, the offset to the stronger surface there, and the nearest such sample before/after each sample.</summary>
        sealed class Junction { public bool[] Inside; public float[] Offset; public int[] Prev, Next; public BlendShape[] Up, Down; }

        /// <summary>T3: a junction blend: the offset to r's own profile leaves the box at O with slope M, moves its slope to P at the
        /// grade-change limit (by D1), holds P (to D2), returns to 0 at the same rate and arrives flat at L. P is NaN for the cubic fallback.</summary>
        public struct BlendShape { public float O, M, P, D1, D2, L; }
        /// <summary>T3: grade change allowed along a blend, per metre (1.2 % per 4 m).</summary>
        public const float MaxGradeChange = 0.012f / 4f;
        /// <summary>T3: the drive-surface chunks (road, chunk) whose vertices changed in the last <see cref="Build"/> (they drive the scope).</summary>
        public static readonly HashSet<(int road, int chunk)> Changed = new HashSet<(int, int)>();
        static HashSet<(int road, int partner)> rawOnly = new HashSet<(int, int)>();
        static Dictionary<(int, int), Junction> junctions;

        [MenuItem("Veyra/Physics/Build Drive Surface (BUG-108)")]
        static void Menu()
        {
            if (!EnsureCityScene()) return;
            Debug.Log(Build());
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        }

        /// <summary>Batch entry: <c>-executeMethod VeyraCity.EditorTools.DriveSurface.BatchBuild</c> (saves the scene).</summary>
        public static void BatchBuild()
        {
            int code = 0;
            try
            {
                EnsureCityScene();
                string log = Build();
                var scene = EditorSceneManager.GetActiveScene();
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                File.WriteAllText(Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs", "BUG108", "drive_surface.txt")), log);
                Debug.Log(log);
            }
            catch (Exception e) { Debug.LogException(e); code = 1; }
            EditorApplication.Exit(code);
        }

        /// <summary>Batch entry: C1 Validate Drivable and C2 Validate Road Profile on the scene with the drive surface
        /// (<c>-executeMethod VeyraCity.EditorTools.DriveSurface.BatchValidate</c>; Logs/BUG108/validators.txt).</summary>
        public static void BatchValidate()
        {
            int code = 0;
            try
            {
                EnsureCityScene();
                var sb = new StringBuilder();
                sb.AppendLine(DrivableValidator.Run(Path.Combine("Logs", "BUG108", "drivable")));
                sb.AppendLine(RoadProfileValidator.Run("after_drive_surface"));
                File.WriteAllText(Path.Combine("Logs", "BUG108", "validators.txt"), sb.ToString());
                Debug.Log(sb.ToString());
            }
            catch (Exception e) { Debug.LogException(e); code = 1; }
            EditorApplication.Exit(code);
        }

        static bool EnsureCityScene()
        {
            const string path = "Assets/_Veyra/Scenes/VeyraCity.unity";
            if (EditorSceneManager.GetActiveScene().path == path) return true;
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return false;
            EditorSceneManager.OpenScene(path);
            return true;
        }

        public static string Build()
        {
            var log = new StringBuilder($"BUG-108 drive surface {DateTime.Now:yyyy-MM-dd HH:mm}\n");
            WorldData.EnsureLoaded();
            RoadProfileEaser.Reset();
            GameObject world = null;
            foreach (var go in EditorSceneManager.GetActiveScene().GetRootGameObjects()) if (go.name == "World") world = go;
            if (world == null) throw new InvalidOperationException("no World root in the open scene");

            // 0. restore clipped colliders, remove the previous drive surface
            int restored = 0;
            foreach (var src in world.GetComponentsInChildren<DriveSurfaceSource>(true))
            {
                var mc = src.GetComponent<MeshCollider>();
                if (mc != null && src.Original != null) { mc.sharedMesh = src.Original; mc.enabled = src.WasEnabled; restored++; }
                UnityEngine.Object.DestroyImmediate(src);
            }
            var old = world.transform.Find(RootName);
            if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);
            Physics.SyncTransforms();
            Directory.CreateDirectory(MeshDir);

            Changed.Clear();   // filled by BuildRibbons; the later chain steps read it (PrepareDesign, for the validators, leaves it alone)
            float maxBlend = ComputeProfiles(out int junctionPairs);

            // 3. collision ribbons
            BuildRibbons(world, log, maxBlend, junctionPairs, restored, out var root, out var keepMeshes);

            // 4. clip road colliders inside carriageways
            log.Append(ClipColliders(world.transform, root, keepMeshes));

            // 5. terrain inside carriageways
            if (RoadWidthDeriver.Scope != null) RoadWidthDeriver.Scope.UnionWith(Changed);   // T3: the chunks whose surface moved
            log.Append(CarveTerrain(world.transform));

            foreach (var f in Directory.GetFiles(MeshDir, "*.asset"))
                if (!keepMeshes.Contains(Path.GetFileNameWithoutExtension(f))) AssetDatabase.DeleteAsset(f.Replace('\\', '/'));
            AssetDatabase.SaveAssets();
            return log.ToString();
        }

        /// <summary>
        /// Steps 1-2 of <see cref="Build"/>: junction partners, junction profiles with their blend lengths, and every road's centre heights
        /// (the designed drive surface). Touches no scene object; <see cref="DesignHeight"/> reads the result (T3: the validator).
        /// </summary>
        static float ComputeProfiles(out int junctionPairs)
        {
            WorldData.EnsureLoaded();
            RoadProfileEaser.Reset();
            var roads = WorldData.Roads;
            int n = roads.Count;
            order = Enumerable.Range(0, n).Where(r => roads[r].Data.cls != "RW")
                .OrderByDescending(r => WorldData.Rank(roads[r])).ThenByDescending(r => roads[r].DesignWidth).ThenBy(r => r).ToArray();   // RD3: design width, so widening changes no precedence
            position = Enumerable.Repeat(int.MaxValue, n).ToArray();
            for (int i = 0; i < order.Length; i++) position[order[i]] = i;
            centre = new float[n][];
            winners = new List<int>[n];

            // 1. junction partners: stronger roads whose carriageway this road's centre line enters at a similar height, eased or (T3) in
            // the road data: easing a bridge approach lifted A1 4.3 m over D1-Y3200-0's at-grade crossing (BUG-190), which was then left
            // as a wall across the side street
            var hits = new List<WorldData.RoadHit>();
            junctionPairs = 0;
            rawOnly = new HashSet<(int, int)>();
            foreach (int r in order)
            {
                winners[r] = new List<int>();
                var easedPartners = new HashSet<int>();
                var path = roads[r].Path;
                for (float s = 0f; s <= path.Length; s += Step)
                {
                    var p = path.PositionAt(s);
                    float own = Own(r, s);
                    p.y = own - Raise;
                    WorldData.RoadsAt(p, 0f, RawDy, hits); // raw-profile filter; the eased heights decide below
                    foreach (var h in hits)
                    {
                        if (h.Road == r || position[h.Road] >= position[r] || easedPartners.Contains(h.Road)) continue;
                        bool eased = Mathf.Abs(Own(h.Road, h.S) - own) < BlendMax;
                        bool raw = Mathf.Abs(Raw(h.Road, h.S) - Raw(r, s)) < BlendMax && OnGround(r, s) && OnGround(h.Road, h.S);
                        if (!eased && !raw) continue;
                        if (!winners[r].Contains(h.Road)) winners[r].Add(h.Road);
                        if (eased) easedPartners.Add(h.Road);
                    }
                }
                // a pair that meets at a similar eased height anywhere keeps the pre-T3 rule (eased heights only), so the raw test never
                // pulls a raised approach down onto a road it passes over (T3 first build: A22 3 m, Corvo Tunnel 2.6 m)
                foreach (int q in winners[r]) if (!easedPartners.Contains(q)) rawOnly.Add((r, q));
                junctionPairs += winners[r].Count;
            }

            // 2. junction profiles and centre heights, strongest roads first (weaker roads blend towards them)
            float maxBlend = 0f;
            junctions =new Dictionary<(int, int), Junction>();
            foreach (int r in order)
            {
                var path = roads[r].Path;
                int count = Mathf.FloorToInt(path.Length / Step) + 2;
                centre[r] = new float[count];
                var hints = new Dictionary<int, int>();
                foreach (int q in winners[r])
                {
                    var j = new Junction { Inside = new bool[count], Offset = new float[count], Prev = new int[count], Next = new int[count] };
                    for (int k = 0; k < count; k++)
                    {
                        float s = Mathf.Min(k * Step, path.Length);
                        var c = path.PositionAt(s);
                        if (Nearest(q, c, hints, out float sq, out float dist) && dist <= WorldData.Roads[q].HalfWidthAt(sq))
                        {
                            float off = Centre(q, sq) - Own(r, s);
                            if (Mathf.Abs(off) < BlendMax || (rawOnly.Contains((r, q)) && Mathf.Abs(Raw(q, sq) - Raw(r, s)) < BlendMax && OnGround(r, s) && OnGround(q, sq))) { j.Inside[k] = true; j.Offset[k] = off; }
                        }
                    }
                    int last = -1;
                    for (int k = 0; k < count; k++) { if (j.Inside[k]) last = k; j.Prev[k] = last; }
                    last = -1;
                    for (int k = count - 1; k >= 0; k--) { if (j.Inside[k]) last = k; j.Next[k] = last; }
                    junctions[(r, q)] = j;
                }
                BlendLengths(r, count);
                hints.Clear();
                for (int k = 0; k < count; k++)
                {
                    float s = Mathf.Min(k * Step, path.Length);
                    float own = Own(r, s);
                    float h = Height(r, s, path.PositionAt(s), hints);
                    centre[r][k] = h;
                    maxBlend = Mathf.Max(maxBlend, Mathf.Abs(h - own));
                }
            }
            return maxBlend;
        }

        static float Raw(int r, float s) => WorldData.Roads[r].Path.PositionAt(s).y;

        /// <summary>
        /// T3: the blend out of every junction box of road r (<see cref="PlanBlend"/>), within its room: to the next box along r (any
        /// partner), shared with that box by the height each side has to recover, or to the road's end, and never onto a structure, so two
        /// blends never overlap and switching between them is continuous.
        /// </summary>
        static void BlendLengths(int r, int count)
        {
            var road = WorldData.Roads[r];
            float len = road.Path.Length;
            float limit = RoadClasses.TryGet(road.Data.cls, out var info) ? info.MaxGrade : 0.1f;
            var any = new bool[count];
            var need = new float[count];   // the height a box asks r to recover there (its offset)
            foreach (int q in winners[r])
                if (junctions.TryGetValue((r, q), out var j))
                    for (int k = 0; k < count; k++) if (j.Inside[k] && !any[k]) { any[k] = true; need[k] = Mathf.Abs(j.Offset[k]); }
            foreach (int q in winners[r])
            {
                if (!junctions.TryGetValue((r, q), out var j)) continue;
                j.Up = new BlendShape[count];
                j.Down = new BlendShape[count];
                for (int kb = 0; kb < count; kb++)
                {
                    if (!j.Inside[kb]) continue;
                    for (int away = -1; away <= 1; away += 2)
                    {
                        int kOut = kb + away;
                        if (kOut < 0 || kOut >= count || j.Inside[kOut]) continue;
                        // room: to the next box along r, shared by the height each side recovers (a box level with r's profile leaves the
                        // gap to the other: BUG-190's 4.3 m ramp had half of a 76 m gap), else to the road's end
                        int kNext = kOut;
                        while (kNext >= 0 && kNext < count && !any[kNext]) kNext += away;
                        float O = j.Offset[kb], room;
                        if (kNext >= 0 && kNext < count)
                        {
                            float both = Mathf.Abs(O) + need[kNext];
                            float share = both < 0.05f ? 0.5f : Mathf.Clamp(Mathf.Abs(O) / both, 0.15f, 0.85f);
                            room = share * Mathf.Abs(kNext - kb) * Step;
                        }
                        else room = Mathf.Abs((away > 0 ? count - 1 : 0) - kb) * Step;
                        // the offset's slope at the box's edge: the box surface's grade (over up to 6 m of it) less the own profile's grade
                        // fitted 10-40 m out; a single 2 m step read the profile's easing bumps as slopes (A4 s 686: a 0.26 m bump became an
                        // 8 % drop off the A1 box, a crest the spawn left airborne)
                        float sb = Mathf.Min(kb * Step, len);
                        // a blend out of a box on the ground ends where a structure of r begins: a bridge deck or a tunnel cannot move
                        // (A22's blend from its end junction ran 5.8 m under the Regent Street Bridge deck)
                        if (OnGround(r, sb))
                            for (int ks = kOut; ks >= 0 && ks < count; ks += away)
                                if (!OnGround(r, Mathf.Min(ks * Step, len))) { room = Mathf.Min(room, Mathf.Abs(ks - kb) * Step); break; }
                        float g = OwnGrade(r, sb, away, room);
                        float m = Mathf.Clamp(BoxGrade(r, j, kb, away, g) - g, -0.15f, 0.15f);
                        var shape = PlanBlend(O, m, g, limit, room);
                        if (away > 0) j.Up[kb] = shape; else j.Down[kb] = shape;
                    }
                }
            }
        }

        /// <summary>
        /// T3: the shortest Hermite blend (offset O and slope m at the box, 0 and flat at its end) within the class grade limit and the
        /// grade-change limit; when no length meets the grade limit (a cubic leaving a flat box onto a steep approach overshoots the
        /// approach's grade by about a third of the slope difference, at any length), the shortest that keeps the grade change: that
        /// is what turns a crest or a sag into a smooth curve.
        /// </summary>
        public static float BlendLength(float O, float m, float ownGrade, float limit)
        {
            if (Mathf.Abs(O) < 1e-3f && Mathf.Abs(m) < 1e-4f) return 0f;
            float smoothOnly = 0f;
            for (float L = 6f; L <= 400f; L += 2f)
            {
                bool smooth = true, grade = true;
                for (int i = 0; i <= 20; i++)
                {
                    float t = i / 20f;
                    float f1 = (6f * t * t - 6f * t) * O / L + (3f * t * t - 4f * t + 1f) * m;
                    float f2 = ((12f * t - 6f) * O / L + (6f * t - 4f) * m) / L;
                    smooth &= Mathf.Abs(f2) <= MaxGradeChange;
                    grade &= i == 0 || Mathf.Abs(ownGrade + f1) <= limit;   // at the box's edge the grade is the box's own
                }
                if (smooth && grade) return L;
                if (smooth && smoothOnly == 0f) smoothOnly = L;
            }
            return smoothOnly > 0f ? smoothOnly : 400f;
        }

        public static float Hermite(float O, float m, float L, float d)
        {
            float t = Mathf.Clamp01(d / L), t2 = t * t, t3 = t2 * t;
            return (2f * t3 - 3f * t2 + 1f) * O + (t3 - 2f * t2 + t) * L * m;
        }

        /// <summary>
        /// T3: the blend out of a junction box. The offset to r's own profile leaves the box at O with slope m (the box's grade less r's
        /// own grade there), moves its slope to a hold slope p at the grade-change limit (1.2 % per 4 m), holds p, and returns to 0 at the
        /// same rate, arriving flat on r's own profile. Of the hold slopes whose blend fits the room (and 400 m), the one that keeps r's
        /// grade (own + p) nearest the class limit (+0.5 %, the validator's tolerance), then the shortest: a cubic overshot the approach's
        /// grade by a third of the slope difference at any length (H2: 13 % on a 9 % highway). When none fits (a short room), the
        /// shortest smooth cubic (<see cref="BlendLength"/>), capped at the room, with P = NaN.
        /// </summary>
        public static BlendShape PlanBlend(float O, float m, float own, float limit, float room)
        {
            if (Mathf.Abs(O) < 1e-3f && Mathf.Abs(m) < 1e-4f) return default;
            const float k = MaxGradeChange;
            var best = default(BlendShape);
            float bestExcess = float.MaxValue;
            for (int i = -300; i <= 300; i++)
            {
                float p = i * 0.001f;
                float d1 = Mathf.Abs(p - m) / k, d3 = Mathf.Abs(p) / k;
                float rest = -O - 0.5f * (m + p) * d1 - 0.5f * p * d3;   // what the hold at p still has to recover
                float h;
                if (i == 0) { if (Mathf.Abs(rest) > 0.002f) continue; h = 0f; }
                else { h = rest / p; if (h < 0f) continue; }
                float L = d1 + h + d3;
                if (L > room || L > 400f) continue;
                float excess = Mathf.Max(0f, Mathf.Abs(own + p) - limit - 0.005f);
                if (excess < bestExcess - 1e-6f || (excess <= bestExcess + 1e-6f && L < best.L))
                {
                    bestExcess = excess;
                    best = new BlendShape { O = O, M = m, P = p, D1 = d1, D2 = d1 + h, L = L };
                }
            }
            if (best.L > 0f) return best;
            return new BlendShape { O = O, M = m, P = float.NaN, L = Mathf.Min(BlendLength(O, m, own, Mathf.Max(limit, Mathf.Abs(own) + 0.02f)), room) };
        }

        /// <summary>T3: the offset of blend b, d metres out of its box (0 from L on).</summary>
        public static float BlendOffset(in BlendShape b, float d)
        {
            if (b.L <= 0f || d >= b.L) return 0f;
            if (float.IsNaN(b.P)) return Hermite(b.O, b.M, b.L, d);
            const float k = MaxGradeChange;
            float s1 = Mathf.Sign(b.P - b.M), s3 = Mathf.Sign(b.P);
            if (d <= b.D1) return b.O + b.M * d + 0.5f * s1 * k * d * d;
            float o1 = b.O + b.M * b.D1 + 0.5f * s1 * k * b.D1 * b.D1;
            if (d <= b.D2) return o1 + b.P * (d - b.D1);
            float e = d - b.D2;
            return o1 + b.P * (b.D2 - b.D1) + b.P * e - 0.5f * s3 * k * e * e;
        }

        /// <summary>T3: road r's own grade beyond a box (along the way out), the secant 10-40 m out: clear of easing bumps at the box's edge.</summary>
        static float OwnGrade(int r, float sb, int away, float room)
        {
            float len = WorldData.Roads[r].Path.Length;
            float d2 = Mathf.Clamp(room, 4f, 40f), d1 = Mathf.Min(10f, d2 * 0.25f);
            float s1 = Mathf.Clamp(sb + away * d1, 0f, len), s2 = Mathf.Clamp(sb + away * d2, 0f, len);
            float span = Mathf.Abs(s2 - s1);
            return span < 1f ? 0f : (Own(r, s2) - Own(r, s1)) / span;
        }

        /// <summary>T3: the box surface's grade along r on the way out of box sample kb, over up to 6 m of the box; the own grade when the box is one sample.</summary>
        static float BoxGrade(int r, Junction j, int kb, int away, float ownGrade)
        {
            int n = 0;
            while (n < 3) { int k = kb - away * (n + 1); if (k < 0 || k >= j.Inside.Length || !j.Inside[k]) break; n++; }
            if (n == 0) return ownGrade;
            float len = WorldData.Roads[r].Path.Length;
            int kk = kb - away * n;
            float sb = Mathf.Min(kb * Step, len), sk = Mathf.Min(kk * Step, len);
            float hb = Own(r, sb) + j.Offset[kb], hk = Own(r, sk) + j.Offset[kk];   // the stronger road's surface: no easing bumps
            return Mathf.Clamp((hb - hk) / Mathf.Max(0.5f, Mathf.Abs(sb - sk)), -0.15f, 0.15f);
        }

        /// <summary>T3: the raw-data junction test applies on the ground only: over a bridge or in a tunnel the data's heights say nothing about a junction.</summary>
        static bool OnGround(int r, float s) => WorldData.Roads[r].StructureAt(WorldData.Roads[r].Path.SegmentAt(s)) == StructureKind.None;

        /// <summary>T3: the junction profiles without building anything (<see cref="DesignHeight"/>); the validator calls it once.</summary>
        public static void PrepareDesign() => ComputeProfiles(out _);

        /// <summary>T3: the designed drive-surface height of road r at station s, world point p (the same as the collider's vertices).</summary>
        public static float DesignHeight(int r, float s, Vector3 p, Dictionary<int, int> hints) =>
            centre != null && r < centre.Length && centre[r] != null ? Height(r, s, p, hints) : float.NaN;

        static void BuildRibbons(GameObject world, StringBuilder log, float maxBlend, int junctionPairs, int restored, out Transform root, out HashSet<string> keepMeshes)
        {
            var roads = WorldData.Roads;
            root = new GameObject(RootName).transform;
            root.SetParent(world.transform, false);
            root.gameObject.isStatic = true;
            var dry = AssetDatabase.LoadAssetAtPath<SurfaceDefinition>("Assets/_Veyra/Data/Surfaces/dry_asphalt.asset");
            var gravel = AssetDatabase.LoadAssetAtPath<SurfaceDefinition>("Assets/_Veyra/Data/Surfaces/gravel.asset");
            if (dry == null || gravel == null) throw new InvalidOperationException("Data/Surfaces dry_asphalt or gravel missing");
            keepMeshes = new HashSet<string>();
            int chunks = 0; long tris = 0;
            foreach (int r in order)
            {
                var road = roads[r];
                var path = road.Path;
                int rows = Mathf.CeilToInt(path.Length / Step - 1e-3f) + 1;   // T3: the last row stands at the road's very end (s = length)
                int cols = Mathf.Max(2, Mathf.CeilToInt(road.Data.width / ColumnSpacing)) + 1;
                int perChunk = Mathf.RoundToInt(ChunkLength / Step);
                var hints = new Dictionary<int, int>();
                for (int c0 = 0, chunk = 0; c0 < rows - 1; c0 += perChunk, chunk++)
                {
                    int c1 = Mathf.Min(rows - 1, c0 + perChunk);
                    var v = new List<Vector3>((c1 - c0 + 1) * cols);
                    var t = new List<int>();
                    for (int k = c0; k <= c1; k++)
                    {
                        float s = Mathf.Min(k * Step, path.Length);
                        var c = path.PositionAt(s);
                        var tan = path.TangentAt(s); tan.y = 0f;
                        if (tan.sqrMagnitude < 1e-6f) tan = Vector3.forward;
                        tan.Normalize();
                        var right = new Vector3(tan.z, 0f, -tan.x);
                        float w = road.WidthAt(s);   // RD3: narrower on kept stretches; the column count is the widest's
                        for (int j = 0; j < cols; j++)
                        {
                            float lat = -0.5f * w + w * j / (cols - 1);
                            var p = c + right * lat;
                            p.y = Height(r, s, p, hints);
                            v.Add(p);
                        }
                    }
                    for (int k = 0; k < c1 - c0; k++)
                        for (int j = 0; j < cols - 1; j++)
                        {
                            int a = k * cols + j, b = (k + 1) * cols + j, cc = a + 1, d = b + 1;
                            AddUp(v, t, a, b, cc);
                            AddUp(v, t, cc, b, d);
                        }
                    string name = $"DS_{road.Data.id}_{chunk:D3}";
                    if (Moved(name, v)) Changed.Add((r, chunk));
                    var mesh = SaveMesh(name, v, t);
                    keepMeshes.Add(name);
                    var go = new GameObject(name);
                    go.transform.SetParent(root, false);
                    go.isStatic = true;
                    var mc = go.AddComponent<MeshCollider>();
                    mc.sharedMesh = mesh;
                    go.AddComponent<VehicleSurface>().Surface = road.Data.cls == "GR" ? gravel : dry;
                    chunks++; tris += t.Count / 3;
                }
            }
            log.AppendLine($"roads {order.Length} (runways skipped), junction partners {junctionPairs} ({rawOnly.Count} at grade in the data only, T3: {string.Join(", ", rawOnly.Select(p => roads[p.road].Data.id + " onto " + roads[p.partner].Data.id))}), drive-surface chunks {chunks} ({Changed.Count} changed), triangles {tris:N0}; largest junction blend {maxBlend:F2} m; colliders restored first {restored}");
        }

        /// <summary>T3: whether a drive-surface chunk's vertices differ (more than 5 mm, or in count) from the saved mesh of that name.</summary>
        static bool Moved(string name, List<Vector3> v)
        {
            var old = AssetDatabase.LoadAssetAtPath<Mesh>($"{MeshDir}/{name}.asset");
            if (old == null) return true;
            var ov = old.vertices;
            if (ov.Length != v.Count) return true;
            for (int i = 0; i < ov.Length; i++) if ((ov[i] - v[i]).sqrMagnitude > 0.005f * 0.005f) return true;
            return false;
        }

        /// <summary>Adds the triangle facing up (wheel rays do not hit back faces), whatever a kink in the centre line did to the rows.</summary>
        static void AddUp(List<Vector3> v, List<int> t, int a, int b, int c)
        {
            if (Vector3.Cross(v[b] - v[a], v[c] - v[a]).y < 0f) { t.Add(a); t.Add(c); t.Add(b); }
            else { t.Add(a); t.Add(b); t.Add(c); }
        }

        static float Own(int r, float s) => WorldData.Roads[r].Path.PositionAt(s).y + RoadProfileEaser.Delta(r, s) + Raise;

        static float Centre(int q, float s)
        {
            var c = centre[q];
            float f = Mathf.Clamp(s / Step, 0f, c.Length - 1);
            int i = Mathf.Min(c.Length - 2, Mathf.FloorToInt(f));
            return Mathf.Lerp(c[i], c[i + 1], f - i);
        }

        /// <summary>
        /// Drive-surface height of road r at station s, world point p, continuous everywhere: (1) where r's centre line lies
        /// inside a stronger road's carriageway (a junction) r takes the offset to that surface, and (T3) leaves it on a blend that starts
        /// with the box's grade and ends flat on r's own profile (<see cref="PlanBlend"/>, planned per box edge in <see cref="BlendLengths"/>);
        /// (2) points at or beside the stronger carriageway then blend to its surface at that very point by their own distance
        /// from it (full inside, none 10 m out; faded where the two differ by 1–2 m), so the two surfaces meet without a seam.
        /// </summary>
        static float Height(int r, float s, Vector3 p, Dictionary<int, int> hints)
        {
            float own = Own(r, s);
            // 1. along-road profile: junction offsets on r's centre line, then (T3) a grade-continuous blend out of the nearest box:
            // it leaves the box with the stronger road's height and slope and arrives on r's own profile with r's own slope, within the
            // class grade and 1.2 %/4 m grade-change limits (BlendLengths); a height-only smoothstep left a crest or a sag at the box's edge
            // (A1 onto R1, BUG-187; H2, BUG-052)
            float ramp = own, nearest = float.MaxValue;
            int k = Mathf.Clamp(Mathf.RoundToInt(s / Step), 0, centre[r] != null ? centre[r].Length - 1 : int.MaxValue);
            foreach (int q in winners[r])
            {
                if (!junctions.TryGetValue((r, q), out var j)) continue;
                int kk = Mathf.Min(k, j.Inside.Length - 1);
                if (j.Inside[kk]) { ramp = own + j.Offset[kk]; nearest = 0f; break; }
                for (int side = 0; side < 2; side++)
                {
                    int kb = side == 0 ? j.Prev[kk] : j.Next[kk];
                    if (kb < 0 || j.Up == null) continue;
                    int away = kk > kb ? 1 : -1;
                    var b = away > 0 ? j.Up[kb] : j.Down[kb];
                    float d = Mathf.Abs(kk - kb) * Step;
                    if (b.L <= 0f || d >= b.L || d >= nearest) continue;
                    nearest = d;
                    ramp = own + BlendOffset(b, d);
                }
            }
            // 2. at and beside a stronger carriageway, its surface at this very point (not at r's centre), blended by this
            // point's distance from that carriageway (full inside, none 10 m out) and faded where the two differ by 1-2 m, so
            // the surfaces meet without a seam and nothing switches abruptly
            float bestW = 0f, exact = ramp;
            foreach (int q in winners[r])
            {
                if (!Nearest(q, p, hints, out float sq, out float dist)) continue;
                float outside = Mathf.Max(0f, dist - WorldData.Roads[q].HalfWidthAt(sq));
                if (outside >= SeamMargin) continue;
                float tq = Centre(q, sq);
                float wd = 1f - Mathf.Clamp01(Mathf.Abs(tq - ramp) - 1f);
                if (wd <= 0f) continue;
                float u = 1f - outside / SeamMargin;
                float w = u * u * (3f - 2f * u) * wd;
                if (w > bestW) { bestW = w; exact = tq; }
            }
            return Mathf.Lerp(ramp, exact, bestW);
        }

        /// <summary>Nearest point of road q's centre line to p (horizontal), tracked with a per-road segment hint.</summary>
        static bool Nearest(int q, Vector3 p, Dictionary<int, int> hints, out float sq, out float dist)
        {
            var qp = WorldData.Roads[q].Path;
            float qHalf = WorldData.Roads[q].HalfWidth;
            bool known = hints.TryGetValue(q, out int hint);
            sq = 0f; dist = float.MaxValue;
            if (known)
            {
                sq = qp.Project(p, ref hint, 40);
                var cw = qp.PositionAt(sq);
                dist = new Vector2(p.x - cw.x, p.z - cw.z).magnitude;
            }
            if (!known || dist > qHalf + 60f)
            {
                // first contact, or the windowed projection lost track (the road meets q again elsewhere): global search
                hint = 0; float bd = float.MaxValue;
                for (int i = 0; i < qp.Count; i++)
                {
                    float d2 = (new Vector2(qp.Points[i].x - p.x, qp.Points[i].z - p.z)).sqrMagnitude;
                    if (d2 < bd) { bd = d2; hint = i; }
                }
                sq = qp.Project(p, ref hint, 40);
                var cg = qp.PositionAt(sq);
                dist = new Vector2(p.x - cg.x, p.z - cg.z).magnitude;
            }
            hints[q] = hint;
            return true;
        }

        static Mesh SaveMesh(string name, List<Vector3> v, List<int> t)
        {
            string path = $"{MeshDir}/{name}.asset";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            bool created = mesh == null;
            if (created) mesh = new Mesh { name = name };
            mesh.Clear();
            mesh.indexFormat = v.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.SetVertices(v);
            mesh.SetTriangles(t, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            if (created) AssetDatabase.CreateAsset(mesh, path);
            else EditorUtility.SetDirty(mesh);
            return mesh;
        }

        /// <summary>Removes collider triangles that stand inside a carriageway near its drive surface.</summary>
        static string ClipColliders(Transform world, Transform dsRoot, HashSet<string> keepMeshes)
        {
            var hits = new List<WorldData.RoadHit>();
            int touched = 0, disabled = 0; long removed = 0, kept = 0;
            var shoulders = world.Find("Shoulders");   // RD3: rebuilt from the drive surface after it, starting at its edge: never clipped
            foreach (var mc in world.GetComponentsInChildren<MeshCollider>(true))
            {
                if (mc.transform.IsChildOf(dsRoot) || (shoulders != null && mc.transform.IsChildOf(shoulders)) || mc.convex || mc.sharedMesh == null) continue;
                bool road = mc.name.StartsWith("Collider_") || mc.GetComponentInParent<VehicleSurface>() != null;
                if (!road) continue;
                var src = mc.sharedMesh;
                var lv = src.vertices;
                var wv = new Vector3[lv.Length];
                var m = mc.transform.localToWorldMatrix;
                for (int i = 0; i < lv.Length; i++) wv[i] = m.MultiplyPoint3x4(lv[i]);
                var outTris = new List<int>();
                int dropped = 0;
                for (int sub = 0; sub < src.subMeshCount; sub++)
                {
                    var tri = src.GetTriangles(sub);
                    for (int i = 0; i < tri.Length; i += 3)
                    {
                        if (Intrudes(wv[tri[i]], wv[tri[i + 1]], wv[tri[i + 2]], hits)) { dropped++; continue; }
                        outTris.Add(tri[i]); outTris.Add(tri[i + 1]); outTris.Add(tri[i + 2]);
                    }
                }
                kept += outTris.Count / 3;
                if (dropped == 0) continue;
                removed += dropped;
                touched++;
                var tag = mc.gameObject.AddComponent<DriveSurfaceSource>();
                tag.Original = src;
                tag.WasEnabled = mc.enabled;
                if (outTris.Count == 0) { mc.enabled = false; disabled++; continue; }
                string name = $"Clip_{src.name}_{Mathf.Abs(GlobalObjectId.GetGlobalObjectIdSlow(mc).targetObjectId.GetHashCode()):X8}";
                var mesh = SaveMesh(name, lv.ToList(), outTris);
                keepMeshes.Add(name);
                mc.sharedMesh = mesh;
            }
            return $"road colliders clipped: {touched} (disabled when empty: {disabled}); triangles removed {removed:N0}, kept {kept:N0}\n";
        }

        /// <summary>
        /// True when the triangle stands in a carriageway: some sample point of it (vertices, edge midpoints, centroid, and a
        /// ~2 m barycentric grid on big triangles) lies inside a carriageway (0.3 m in from the edge, not on a divided road's
        /// median) and above the drive surface by more than 4 cm (up to +2.5 m), or the triangle is a steep face with a point
        /// between -1.2 and +2.5 m of the surface. Surfaces lying under the drive surface are kept (the wheels never reach them).
        /// </summary>
        static bool Intrudes(Vector3 a, Vector3 b, Vector3 c, List<WorldData.RoadHit> hits)
        {
            var nrm = Vector3.Cross(b - a, c - a);
            bool steep = nrm.sqrMagnitude > 1e-8f && Mathf.Abs(nrm.normalized.y) < 0.7f;
            float edge = Mathf.Max((b - a).magnitude, Mathf.Max((c - b).magnitude, (a - c).magnitude));
            int n = Mathf.Clamp(Mathf.CeilToInt(edge / 2f), 2, 80);
            for (int i = 0; i <= n; i++)
                for (int j = 0; j <= n - i; j++)
                {
                    float u = (float)i / n, v = (float)j / n;
                    var p = a + (b - a) * u + (c - a) * v;
                    if (PointIntrudes(p, steep, hits)) return true;
                }
            return PointIntrudes((a + b + c) / 3f, steep, hits);
        }

        static bool PointIntrudes(Vector3 p, bool steep, List<WorldData.RoadHit> hits)
        {
            // WorldData compares with the raw data profile; eased approaches sit up to 8.5 m above it, so the vertical test
            // below uses the drive surface and this filter only skips far-off levels
            WorldData.RoadsAt(p, 0.3f, RawDy, hits);
            foreach (var h in hits)
            {
                if (WorldData.Roads[h.Road].Data.cls == "RW" || centre[h.Road] == null) continue;
                if (WorldData.Roads[h.Road].Divided && h.Distance < MedianHalf) continue;
                float surface = Centre(h.Road, h.S);
                float lo = steep ? surface - ClipBelow : surface + Proud;
                // T3: also the road's own old collider at its eased height where a junction blend took the surface more than 2.5 m below
                // it (H2 s 36-60: a 2.7 m ceiling the spawn and the validator took for the road)
                if (p.y > lo && (p.y < surface + ClipAbove || Mathf.Abs(p.y - Own(h.Road, h.S)) < 0.3f)) return true;
            }
            return false;
        }

        /// <summary>Lowers terrain that rises into any carriageway (+2.5 m: one terrain sample past the edge) to 0.3 m below the drive surface (in tunnels only up to 6 m above it).</summary>
        static string CarveTerrain(Transform world)
        {
            var terrains = world.GetComponentsInChildren<Terrain>(false);
            var heights = new Dictionary<TerrainData, float[,]>();
            var target = new Dictionary<(TerrainData, int, int), float>();
            foreach (int r in order)
            {
                var road = WorldData.Roads[r];
                var path = road.Path;
                for (float s = 0f; s <= path.Length; s += Step)
                {
                    if (!RoadWidthDeriver.InScope(r, s)) continue;   // RD3 pilot: only where the widening reaches
                    float reach = road.HalfWidthAt(s) + 2.5f;
                    var c = path.PositionAt(s);
                    float surf = Centre(r, s);
                    int si = path.SegmentAt(s);
                    bool tunnel = road.StructureAt(si) == StructureKind.Tunnel;
                    float envelope = tunnel ? TunnelEnvelope : float.MaxValue; // above a tunnel the hill stays
                    foreach (var t in terrains)
                    {
                        var td = t.terrainData; var tp = t.transform.position; var size = td.size;
                        if (c.x < tp.x - reach || c.x > tp.x + size.x + reach || c.z < tp.z - reach || c.z > tp.z + size.z + reach) continue;
                        int res = td.heightmapResolution;
                        if (!heights.TryGetValue(td, out var h)) { Backup(td); h = td.GetHeights(0, 0, res, res); heights[td] = h; }
                        float cell = size.x / (res - 1);
                        int x0 = Mathf.Max(0, Mathf.FloorToInt((c.x - reach - tp.x) / cell)), x1 = Mathf.Min(res - 1, Mathf.CeilToInt((c.x + reach - tp.x) / cell));
                        int z0 = Mathf.Max(0, Mathf.FloorToInt((c.z - reach - tp.z) / cell)), z1 = Mathf.Min(res - 1, Mathf.CeilToInt((c.z + reach - tp.z) / cell));
                        for (int z = z0; z <= z1; z++)
                            for (int x = x0; x <= x1; x++)
                            {
                                float wx = tp.x + x * cell, wz = tp.z + z * cell;
                                if ((wx - c.x) * (wx - c.x) + (wz - c.z) * (wz - c.z) > reach * reach) continue;
                                float cur = tp.y + h[z, x] * size.y;
                                if (cur <= surf - CarveDepth + 0.02f || cur > surf + envelope) continue;
                                var key = (td, z, x);
                                float want = surf - CarveDepth;
                                if (!target.TryGetValue(key, out float prev) || want < prev) target[key] = want;
                            }
                    }
                }
            }
            var changed = new HashSet<TerrainData>();
            foreach (var kv in target)
            {
                var (td, z, x) = kv.Key;
                float ty = 0f;
                foreach (var t in terrains) if (t.terrainData == td) { ty = t.transform.position.y; break; }
                heights[td][z, x] = Mathf.Clamp01((kv.Value - ty) / td.size.y);
                changed.Add(td);
            }
            foreach (var td in changed) { td.SetHeights(0, 0, heights[td]); EditorUtility.SetDirty(td); }
            return $"terrain lowered in carriageways: {target.Count:N0} samples on {changed.Count} tile(s) (backups in {TerrainBackup})\n";
        }

        static void Backup(TerrainData td)
        {
            string src = AssetDatabase.GetAssetPath(td);
            if (string.IsNullOrEmpty(src)) return;
            Directory.CreateDirectory(TerrainBackup);
            string dst = Path.Combine(TerrainBackup, Path.GetFileName(src));
            if (!File.Exists(dst)) File.Copy(src, dst);
        }
    }
}
