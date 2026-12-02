using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using VeyraCity.Core;
using VeyraCity.World;
using VeyraCity.World.Data;
using Object = UnityEngine.Object;

namespace VeyraCity.EditorTools
{
    /// <summary>
    /// W3 (the user: the tunnel drive looked like driving through the mountain; BUG-049): a real tunnel for every "tunnel" structure of
    /// road_network_geometry.json, built along the drive surface. WorldBuildBatch step <c>tunnels</c>.
    /// <list type="bullet">
    /// <item>Shell (World/Tunnels/&lt;name&gt;/Shell_&lt;k&gt;, 200 m chunks, LOD0-2): on each side a 0.5 m shoulder strip at road level, a
    /// 0.25 m kerb and a 1 m walkway, a wall to 4.6 m and an arch to the crown (rise 22 % of the half span, 2.2-4 m); a warm light strip
    /// along each side of the crown (emissive LightWarm); a concrete skin 0.6 m outside (seen from above where the hill is cut open).
    /// The walls, walkways and arch collide (COL_, non-convex): a car stays inside and the chase camera stays under the roof.</item>
    /// <item>Portals: a concrete headwall at each end, perpendicular to the road, the shell's opening cut out, 5 m of wing on each side,
    /// reaching 4.5 m over the crown or 1 m over the hillside behind it (at most 12 m over the crown), its foot 1 m into the ground.</item>
    /// <item>Terrain holes (BUG-049): over the bore, wherever the hill comes within 1.5 m of the outer skin's crown, the terrain gets a hole
    /// (no surface, no collider), so no terrain shows inside or touches a car there. Holes are only added, never removed (re-runs set the
    /// same cells; a narrower rule needs the terrain rebuilt).</item>
    /// <item>Lights: fixtures every 12 m on both walls under the arch, baked into the TunnelLights pool (scene root "TunnelLights": 16 point
    /// lights moved to the fixtures nearest the camera; stays in the main scene).</item>
    /// </list>
    /// Idempotent: World/Tunnels, the TunnelLights object and the meshes (World/Generated/Tunnels) are rebuilt on every run.
    /// </summary>
    public static class TunnelBuilder
    {
        public const string RootName = "Tunnels", LightsName = "TunnelLights", MeshDir = "Assets/_Veyra/World/Generated/Tunnels";
        const string MatDir = "Assets/_Veyra/World/Generated/Materials", RoadsJson = "Assets/_Veyra/Data/road_network_geometry.json";
        const float Shoulder = 0.5f, Kerb = 0.25f, Walkway = 1.0f, WallTop = 4.6f, Skin = 0.6f, Ledge = 1.6f, ChunkM = 200f, LightStep = 12f, Wing = 5f;
        const int PoolSize = 16;
        static readonly float[] StepM = { 3f, 6f, 12f };   // ring spacing per LOD
        static readonly int[] ArchSeg = { 10, 5, 2 };       // arch segments per side per LOD

        /// <summary>One cross-section of the tunnel: the centre on the drive surface, the directions, the half width of the carriageway in
        /// force, and the road height at each edge.</summary>
        struct Ring { public float S, Hw, YL, YR; public Vector3 C, Right, Fwd; }

        static float Rise(float w) => Mathf.Clamp(0.22f * w, 2.2f, 4f);

        /// <summary>The road surface under (x, z) near height <paramref name="nearY"/> (a drive surface, never the hill above it).</summary>
        static float Surface(Vector3 p, float nearY, RaycastHit[] buf)
        {
            int n = Physics.RaycastNonAlloc(new Vector3(p.x, nearY + 3f, p.z), Vector3.down, buf, 8f, VeyraLayers.WorldMask, QueryTriggerInteraction.Ignore);
            float best = float.NegativeInfinity;
            for (int i = 0; i < n; i++)
            {
                var c = buf[i].collider;
                if (c is TerrainCollider || WorldData.IsPropCollider(c) || c.attachedRigidbody != null) continue;
                if (c.transform.IsChildOf(ShellRoot)) continue;
                if (buf[i].point.y > best) best = buf[i].point.y;
            }
            return float.IsNegativeInfinity(best) ? nearY : best;
        }
        static Transform ShellRoot;

        static List<Ring> Rings(RoadPath road, float s0, float s1, float step, RaycastHit[] buf)
        {
            var list = new List<Ring>();
            int n = Mathf.Max(1, Mathf.CeilToInt((s1 - s0) / step));
            for (int i = 0; i <= n; i++)
            {
                float s = Mathf.Lerp(s0, s1, i / (float)n);
                var p = road.Path.PositionAt(s);
                var t = road.Path.TangentAt(s);
                var fwd = new Vector3(t.x, 0f, t.z).normalized;
                var right = new Vector3(fwd.z, 0f, -fwd.x);
                float hw = road.HalfWidthAt(s), y = Surface(p, p.y, buf);
                list.Add(new Ring { S = s, Hw = hw, C = new Vector3(p.x, y, p.z), Fwd = fwd, Right = right,
                                    YL = Surface(p - right * (hw - 0.3f), y, buf), YR = Surface(p + right * (hw - 0.3f), y, buf) });
            }
            return list;
        }

        /// <summary>The inside profile of one side (side +1 right, -1 left): (lateral offset, height), from the road edge out, up the wall,
        /// over the arch to the crown. Heights are world heights.</summary>
        const int WallStart = 3;
        static List<Vector2> Profile(Ring r, int side, float w, int archSeg)
        {
            float edgeY = side > 0 ? r.YR : r.YL, top = r.C.y + WallTop, rise = Rise(w);
            var p = new List<Vector2>
            {
                new Vector2(side * r.Hw, edgeY), new Vector2(side * (r.Hw + Shoulder), edgeY),
                new Vector2(side * (r.Hw + Shoulder), edgeY + Kerb), new Vector2(side * w, edgeY + Kerb),
            };
            p.Add(new Vector2(side * w, top));
            for (int k = 1; k <= archSeg; k++)
            {
                float a = k / (float)archSeg * Mathf.PI * 0.5f;   // quarter ellipse from the springline to the crown
                p.Add(new Vector2(side * w * Mathf.Cos(a), top + rise * Mathf.Sin(a)));
            }
            return p;
        }

        static Vector3 At(Ring r, Vector2 uv) => new Vector3(r.C.x, 0f, r.C.z) + r.Right * uv.x + Vector3.up * uv.y;

        /// <summary>A strip of quads between consecutive rings along consecutive profile points, wound so its front faces <paramref name="towards"/>
        /// (+1: towards the tunnel's axis, -1: away from it).</summary>
        static void Strip(List<Vector3> v, List<Vector2> uv, List<int> tri, List<Ring> rings, Func<Ring, List<Vector2>> profile, int from, int to, int towards)
        {
            for (int i = 0; i + 1 < rings.Count; i++)
            {
                var pa = profile(rings[i]); var pb = profile(rings[i + 1]);
                Vector3 axis = (rings[i].C + rings[i + 1].C) * 0.5f + Vector3.up * WallTop * 0.6f;
                float along0 = rings[i].S, along1 = rings[i + 1].S, arc = 0f;
                for (int k = from; k < to; k++)
                {
                    Vector3 A = At(rings[i], pa[k]), B = At(rings[i], pa[k + 1]), C = At(rings[i + 1], pb[k + 1]), D = At(rings[i + 1], pb[k]);
                    float seg = (pa[k + 1] - pa[k]).magnitude;
                    int b0 = v.Count;
                    v.Add(A); v.Add(B); v.Add(C); v.Add(D);
                    uv.Add(new Vector2(along0 / 4f, arc / 4f)); uv.Add(new Vector2(along0 / 4f, (arc + seg) / 4f));
                    uv.Add(new Vector2(along1 / 4f, (arc + seg) / 4f)); uv.Add(new Vector2(along1 / 4f, arc / 4f));
                    arc += seg;
                    var n = Vector3.Cross(B - A, C - A);
                    bool flip = Vector3.Dot(n, axis - (A + C) * 0.5f) * towards < 0f;
                    if (!flip) { tri.Add(b0); tri.Add(b0 + 1); tri.Add(b0 + 2); tri.Add(b0); tri.Add(b0 + 2); tri.Add(b0 + 3); }
                    else { tri.Add(b0); tri.Add(b0 + 2); tri.Add(b0 + 1); tri.Add(b0); tri.Add(b0 + 3); tri.Add(b0 + 2); }
                }
            }
        }

        /// <summary>The shell between two rings' range as one mesh: submesh 0 walls + arch (concrete), 1 shoulder, kerb and walkway, 2 the
        /// light strips, 3 the outer skin. <paramref name="collision"/>: walls, arch, kerbs and walkways only, one submesh.</summary>
        static Mesh ShellMesh(List<Ring> rings, float w, int archSeg, bool collision, string name)
        {
            var v = new List<Vector3>(); var uv = new List<Vector2>();
            var walls = new List<int>(); var floor = new List<int>(); var lights = new List<int>(); var skin = new List<int>();
            for (int side = -1; side <= 1; side += 2)
            {
                int sd = side, last = 4 + archSeg;   // the crown
                Func<Ring, List<Vector2>> inner = r => Profile(r, sd, w, archSeg);
                Strip(v, uv, collision ? walls : floor, rings, inner, 0, WallStart, +1);   // shoulder strip, kerb face, walkway
                Strip(v, uv, walls, rings, inner, WallStart, last, +1);                   // wall and arch
                if (collision) continue;
                // light strip: 0.4 m wide, 5 cm under the arch, at 35 % of the half span from the axis
                Func<Ring, List<Vector2>> strip = r =>
                {
                    float top = r.C.y + WallTop, rise = Rise(w), x0 = sd * w * 0.33f, x1 = sd * w * 0.37f;
                    float Y(float x) => top + rise * Mathf.Sqrt(Mathf.Max(0f, 1f - (x / w) * (x / w))) - 0.05f;
                    return new List<Vector2> { new Vector2(x0, Y(x0)), new Vector2(x1, Y(x1)) };
                };
                Strip(v, uv, lights, rings, strip, 0, 1, +1);
                // outer skin: the wall and arch pushed out by Skin along the profile's outward normal
                Func<Ring, List<Vector2>> outer = r =>
                {
                    float edgeY = sd > 0 ? r.YR : r.YL, top = r.C.y + WallTop, rise = Rise(w), wo = w + Skin;
                    var o = new List<Vector2> { new Vector2(sd * wo, edgeY + Kerb), new Vector2(sd * wo, top) };
                    for (int k = 1; k <= archSeg; k++)
                    {
                        float a = k / (float)archSeg * Mathf.PI * 0.5f;
                        o.Add(new Vector2(sd * wo * Mathf.Cos(a), top + (rise + Skin) * Mathf.Sin(a)));
                    }
                    return o;
                };
                Strip(v, uv, skin, rings, outer, 0, archSeg + 1, -1);
                // a 1.6 m ledge out from the skin at wall-top height: a terrain hole's corners (the cell centre is under the skin, a
                // cell is up to 1.4 m across diagonally from it) always have concrete under them, never the sky through the hill
                Func<Ring, List<Vector2>> ledge = r => new List<Vector2> { new Vector2(sd * (w + Skin), r.C.y + WallTop), new Vector2(sd * (w + Skin + Ledge), r.C.y + WallTop) };
                Strip(v, uv, skin, rings, ledge, 0, 1, -1);
            }
            var m = new Mesh { name = name, indexFormat = v.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            m.SetVertices(v); m.SetUVs(0, uv);
            if (collision) { m.subMeshCount = 1; m.SetTriangles(walls, 0); }
            else { m.subMeshCount = 4; m.SetTriangles(walls, 0); m.SetTriangles(floor, 1); m.SetTriangles(lights, 2); m.SetTriangles(skin, 3); }
            m.RecalculateNormals(); m.RecalculateBounds(); m.RecalculateTangents();
            return m;
        }

        /// <summary>The portal headwall at <paramref name="r"/>: a front face (towards <paramref name="outward"/>) with the opening, its top, and its
        /// ends. Columns 0.5 m wide: inside the opening the wall starts at the arch, outside it 1 m under the ground.</summary>
        static Mesh Headwall(Ring r, float w, Vector3 outward, Func<Vector3, float> terrainY, string name, float minTop)
        {
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var tri = new List<int>();
            float top0 = r.C.y + WallTop, rise = Rise(w), crown = top0 + rise, wide = w + Skin + Wing;
            int cols = Mathf.CeilToInt(2f * wide / 0.5f);
            var xs = new List<float> { -w - 0.001f, -w + 0.001f, w - 0.001f, w + 0.001f };   // vertical opening edges
            for (int c = 0; c <= cols; c++) { float x = -wide + c * (2f * wide / cols); if (Mathf.Abs(Mathf.Abs(x) - w) > 0.05f) xs.Add(x); }
            xs.Sort();
            Vector3 front = new Vector3(r.C.x, 0f, r.C.z) + outward * 0.02f, back = front - outward * 1.0f;
            float prevTop = 0f, prevBot = 0f, prevX = 0f;
            for (int c = 0; c < xs.Count; c++)
            {
                float x = xs[c];
                var ground = front + r.Right * x;
                float hill = terrainY(ground), edge = x < 0 ? r.YL : r.YR;
                if (float.IsNegativeInfinity(hill)) hill = edge;
                float bot = Mathf.Abs(x) < w ? top0 + rise * Mathf.Sqrt(Mathf.Max(0f, 1f - (x / w) * (x / w))) : Mathf.Min(edge, hill) - 1f;
                // at least 4.5 m over the crown: a terrain hole reaches up to 2.1 m over it plus a 2 m cell's rise on a steep hill, and a lower
                // headwall left a window through the hill above the opening (attempt 3: sky and trees seen through it)
                float top = Mathf.Clamp(Mathf.Max(Mathf.Max(crown + 4.5f, hill + 1f), minTop), crown + 4.5f, crown + 12f);
                if (c > 0)
                {
                    // front face quad between columns c-1 and c, then the top cap
                    Vector3 a = front + r.Right * prevX, b = front + r.Right * x;
                    int b0 = v.Count;
                    v.Add(a + Vector3.up * prevBot); v.Add(a + Vector3.up * prevTop); v.Add(b + Vector3.up * top); v.Add(b + Vector3.up * bot);
                    uv.Add(new Vector2(prevX / 4f, prevBot / 4f)); uv.Add(new Vector2(prevX / 4f, prevTop / 4f)); uv.Add(new Vector2(x / 4f, top / 4f)); uv.Add(new Vector2(x / 4f, bot / 4f));
                    AddQuad(tri, v, b0, outward);
                    Vector3 ab = back + r.Right * prevX, bb = back + r.Right * x;
                    b0 = v.Count;   // back face (seen from the hillside behind the portal)
                    v.Add(ab + Vector3.up * prevBot); v.Add(ab + Vector3.up * prevTop); v.Add(bb + Vector3.up * top); v.Add(bb + Vector3.up * bot);
                    uv.Add(new Vector2(prevX / 4f, prevBot / 4f)); uv.Add(new Vector2(prevX / 4f, prevTop / 4f)); uv.Add(new Vector2(x / 4f, top / 4f)); uv.Add(new Vector2(x / 4f, bot / 4f));
                    AddQuad(tri, v, b0, -outward);
                    b0 = v.Count;
                    v.Add(a + Vector3.up * prevTop); v.Add(ab + Vector3.up * prevTop); v.Add(bb + Vector3.up * top); v.Add(b + Vector3.up * top);
                    uv.Add(new Vector2(prevX / 4f, 0f)); uv.Add(new Vector2(prevX / 4f, 0.25f)); uv.Add(new Vector2(x / 4f, 0.25f)); uv.Add(new Vector2(x / 4f, 0f));
                    AddQuad(tri, v, b0, Vector3.up);
                }
                prevX = x; prevTop = top; prevBot = bot;
            }
            var m = new Mesh { name = name };
            m.SetVertices(v); m.SetUVs(0, uv); m.SetTriangles(tri, 0);
            m.RecalculateNormals(); m.RecalculateBounds(); m.RecalculateTangents();
            return m;
        }

        static void AddQuad(List<int> tri, List<Vector3> v, int b0, Vector3 facing)
        {
            var n = Vector3.Cross(v[b0 + 1] - v[b0], v[b0 + 2] - v[b0]);
            if (Vector3.Dot(n, facing) >= 0f) { tri.Add(b0); tri.Add(b0 + 1); tri.Add(b0 + 2); tri.Add(b0); tri.Add(b0 + 2); tri.Add(b0 + 3); }
            else { tri.Add(b0); tri.Add(b0 + 2); tri.Add(b0 + 1); tri.Add(b0); tri.Add(b0 + 3); tri.Add(b0 + 2); }
        }

        static Mesh SaveMesh(Mesh m)
        {
            Directory.CreateDirectory(MeshDir);
            string path = $"{MeshDir}/{m.name}.asset";
            AssetDatabase.CreateAsset(m, path);   // replaces the previous run's mesh
            return AssetDatabase.LoadAssetAtPath<Mesh>(path);
        }

        static Material Mat(string name)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/{name}.mat");
            if (m == null) throw new FileNotFoundException($"library material {MatDir}/{name}.mat");
            return m;
        }

        public static string Run()
        {
            var log = new StringBuilder("W3 tunnels\n");
            var scene = EditorSceneManager.GetActiveScene();
            var world = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "World");
            if (world == null) return "tunnels: no World root\n";
            WorldData.EnsureLoaded();
            Physics.SyncTransforms();
            var old = world.transform.Find(RootName);
            if (old != null) Object.DestroyImmediate(old.gameObject);
            var root = new GameObject(RootName) { isStatic = true }.transform;
            root.SetParent(world.transform, false);
            ShellRoot = root;
            var oldLights = scene.GetRootGameObjects().FirstOrDefault(g => g.name == LightsName);
            if (oldLights != null) Object.DestroyImmediate(oldLights);
            Material concrete = Mat("Concrete"), walk = Mat("M_Sidewalk_Concrete"), glow = Mat("LightWarm"), face = Mat("Concrete");   // plain concrete, as the shell (the facade concrete has a window grid; the deck concrete's shader stalled to compile under the tunnel lights)
            var net = RoadNetwork.Parse(File.ReadAllText(RoadsJson), RoadsJson);
            var buf = new RaycastHit[16];
            var terrains = Terrain.activeTerrains.Length > 0 ? Terrain.activeTerrains : Object.FindObjectsByType<Terrain>(FindObjectsInactive.Exclude);
            float TerrainY(Vector3 p)
            {
                foreach (var t in terrains)
                {
                    var o = t.transform.position; var size = t.terrainData.size;
                    if (p.x >= o.x && p.x <= o.x + size.x && p.z >= o.z && p.z <= o.z + size.z) return o.y + t.SampleHeight(p);
                }
                return float.NegativeInfinity;
            }
            var fixtures = new List<Vector3>(); var areas = new List<Bounds>();
            var built = new List<(List<Ring> rings, float w)>();
            var holeCells = new Dictionary<Terrain, List<Vector2Int>>();
            int shells = 0, tris = 0;
            foreach (var st in net.Structures.Where(x => x.Kind == "tunnel"))
            {
                var road = WorldData.Roads.FirstOrDefault(r => r.Data.id == st.Road);
                if (road == null) { log.AppendLine($"  {st.Name}: road {st.Road} not loaded"); continue; }
                string tag = st.Name.Replace(' ', '_');
                var tunnel = new GameObject(tag) { isStatic = true }.transform;
                tunnel.SetParent(root, false);
                var all = Rings(road, (float)st.S0, (float)st.S1, StepM[0], buf);
                float w = all.Max(r => r.Hw) + Shoulder + Walkway;   // one wall line through the tunnel (kept width)
                built.Add((all, w));
                var area = new Bounds(all[0].C, Vector3.one);
                foreach (var r in all) area.Encapsulate(r.C + Vector3.up * (WallTop + Rise(w)));
                area.Expand(new Vector3(80f, 30f, 80f));
                areas.Add(area);
                // shell chunks
                int chunks = Mathf.Max(1, Mathf.CeilToInt((float)(st.S1 - st.S0) / ChunkM));
                for (int k = 0; k < chunks; k++)
                {
                    float a = Mathf.Lerp((float)st.S0, (float)st.S1, k / (float)chunks), b = Mathf.Lerp((float)st.S0, (float)st.S1, (k + 1) / (float)chunks);
                    var chunk = new GameObject($"Shell_{tag}_{k}") { isStatic = true };
                    chunk.transform.SetParent(tunnel, false);
                    var lods = new LOD[3];
                    for (int l = 0; l < 3; l++)
                    {
                        var mesh = SaveMesh(ShellMesh(Rings(road, a, b, StepM[l], buf), w, ArchSeg[l], false, $"Tunnel_{tag}_{k}_LOD{l}"));
                        var go = new GameObject($"Shell_{tag}_{k}_LOD{l}") { isStatic = true };
                        go.transform.SetParent(chunk.transform, false);
                        go.AddComponent<MeshFilter>().sharedMesh = mesh;
                        var mr = go.AddComponent<MeshRenderer>();
                        mr.sharedMaterials = new[] { concrete, walk, glow, concrete };
                        mr.shadowCastingMode = l == 0 ? ShadowCastingMode.On : ShadowCastingMode.Off;
                        lods[l] = new LOD(l == 0 ? 0.25f : l == 1 ? 0.08f : 0.01f, new Renderer[] { mr });
                        if (l == 0) tris += mesh.triangles.Length / 3;
                    }
                    var lg = chunk.AddComponent<LODGroup>(); lg.SetLODs(lods); lg.RecalculateBounds();   // sized to the 200 m chunk, not the default 1 m
                    var col = new GameObject($"COL_Tunnel_{tag}_{k}") { isStatic = true };
                    col.transform.SetParent(chunk.transform, false);
                    col.AddComponent<MeshCollider>().sharedMesh = SaveMesh(ShellMesh(Rings(road, a, b, StepM[1], buf), w, ArchSeg[1], true, $"COL_Tunnel_{tag}_{k}"));
                    shells++;
                }
                // light fixtures every LightStep on both walls, just under the springline
                for (float s = (float)st.S0 + LightStep * 0.5f; s < st.S1; s += LightStep)
                {
                    var r = all[Mathf.Clamp(Mathf.RoundToInt((s - (float)st.S0) / StepM[0]), 0, all.Count - 1)];
                    for (int side = -1; side <= 1; side += 2)
                        fixtures.Add(new Vector3(r.C.x, r.C.y + WallTop - 0.3f, r.C.z) + r.Right * side * (w - 0.5f));
                }
                // terrain holes over the bore: inside the portals, a cell whose four corners all lie under the outer skin (a cell
                // reaching past it left a sliver with nothing under it: sky showed through the hill), where the hill is within 1.5 m
                // of the skin's crown
                float reach = w + Skin;
                float[] holeTop = { float.NegativeInfinity, float.NegativeInfinity };   // the highest holed terrain within 30 m of each portal
                foreach (var t in terrains)
                {
                    var td = t.terrainData; var o = t.transform.position;
                    int res = td.holesResolution;
                    float cell = td.size.x / res;
                    var tb = new Bounds(o + td.size * 0.5f, td.size);
                    if (!tb.Intersects(area)) continue;
                    var seen = new HashSet<Vector2Int>();
                    for (int i = 0; i < all.Count; i++)
                    {
                        var r = all[i];
                        float limit = r.C.y + WallTop + Rise(w) + Skin + 1.5f;
                        for (float u = -reach; u <= reach; u += cell * 0.5f)
                            for (float f = -StepM[0] * 0.5f; f <= StepM[0] * 0.5f; f += cell * 0.5f)
                            {
                                var p = r.C + r.Right * u + r.Fwd * f;
                                int cx = Mathf.FloorToInt((p.x - o.x) / cell), cz = Mathf.FloorToInt((p.z - o.z) / cell);
                                if (cx < 0 || cz < 0 || cx >= res || cz >= res || !seen.Add(new Vector2Int(cx, cz))) continue;
                                // the cell's centre against the nearest ring: under the skin (the ledge covers its corners), inside the portals
                                var centre = new Vector3(o.x + (cx + 0.5f) * cell, 0f, o.z + (cz + 0.5f) * cell);
                                int near = 0; float best = float.MaxValue;
                                for (int j = Mathf.Max(0, i - 3); j <= Mathf.Min(all.Count - 1, i + 3); j++)
                                {
                                    float d = (new Vector3(all[j].C.x, 0f, all[j].C.z) - centre).sqrMagnitude;
                                    if (d < best) { best = d; near = j; }
                                }
                                var rn = all[near];
                                var dq = centre - new Vector3(rn.C.x, 0f, rn.C.z);
                                float lat = Vector3.Dot(dq, rn.Right), along = Vector3.Dot(dq, rn.Fwd);
                                if (Mathf.Abs(lat) > w + Skin) continue;
                                if ((near == 0 && along < 0f) || (near == all.Count - 1 && along > 0f)) continue;   // never past the portals
                                if (o.y + t.SampleHeight(centre) >= limit) continue;
                                if (!holeCells.TryGetValue(t, out var lst)) holeCells[t] = lst = new List<Vector2Int>();
                                lst.Add(new Vector2Int(cx, cz));
                                for (int e = 0; e < 2; e++)
                                {
                                    if ((e == 0 ? near : all.Count - 1 - near) * StepM[0] > 30f) continue;
                                    for (int k = 0; k < 4; k++)   // the cell's highest corner: on a steep hill a cell spans metres of height
                                        holeTop[e] = Mathf.Max(holeTop[e], o.y + t.SampleHeight(new Vector3(o.x + (cx + (k & 1)) * cell, 0f, o.z + (cz + (k >> 1)) * cell)));
                                }
                            }
                    }
                }
                // portals (after the holes): the entry faces back along the road, the exit forward; each headwall reaches 1 m over the highest
                // holed terrain within 30 m behind it, so no hole shows above it (attempt 4: a thin band of sky over the Corvo exit)
                foreach (var (ring, outward, label, e) in new[] { (all[0], -all[0].Fwd, "Entry", 0), (all[all.Count - 1], all[all.Count - 1].Fwd, "Exit", 1) })
                {
                    var mesh = SaveMesh(Headwall(ring, w, outward, TerrainY, $"Portal_{tag}_{label}", holeTop[e] + 1f));
                    var go = new GameObject($"Portal_{tag}_{label}") { isStatic = true };
                    go.transform.SetParent(tunnel, false);
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    go.AddComponent<MeshRenderer>().sharedMaterial = face;
                    go.AddComponent<MeshCollider>().sharedMesh = mesh;
                }
                log.AppendLine($"  {st.Name} ({st.Road} s {st.S0:0}-{st.S1:0}, {st.S1 - st.S0:0} m): half span {w:0.0} m, crown {WallTop + Rise(w):0.0} m over the road, "
                               + $"{chunks} shell chunks, 2 portals");
            }
            // holes: set (never clear); count what was there before
            int added = 0, before = 0;
            foreach (var kv in holeCells)
            {
                var td = kv.Key.terrainData;
                int res = td.holesResolution;
                var h = td.GetHoles(0, 0, res, res);   // true = surface, false = hole (CityBuilder's convention)
                for (int y = 0; y < res; y++) for (int x = 0; x < res; x++) if (!h[y, x]) before++;
                foreach (var c in kv.Value.Distinct()) if (h[c.y, c.x]) { h[c.y, c.x] = false; added++; }
                td.SetHoles(0, 0, h);
                EditorUtility.SetDirty(td);
            }
            // the light pool, at the scene root (not streamed)
            var lightsGo = new GameObject(LightsName);   // the active scene's root: not under World, so it stays in the main scene
            var tl = lightsGo.AddComponent<TunnelLights>();
            tl.Fixtures = fixtures.ToArray();
            tl.Areas = areas.ToArray();
            var pool = new Light[PoolSize];
            for (int i = 0; i < PoolSize; i++)
            {
                var lg = new GameObject($"TunnelLight_{i:00}");
                lg.transform.SetParent(lightsGo.transform, false);
                var l = lg.AddComponent<Light>();
                l.type = LightType.Point; l.range = 16f; l.intensity = 6f; l.color = new Color(1f, 0.82f, 0.58f);
                l.shadows = LightShadows.None; l.enabled = false;
                pool[i] = l;
            }
            tl.Pool = pool;
            // self-check inside every tunnel, every 24 m (not the 6 m at each portal): straight down from under the roof the first
            // thing is the road at 5 lateral points (terrain there would show or block a car: BUG-049); up and to both sides, the shell
            Physics.SyncTransforms();
            int samples = 0, downRays = 0, terrainHits = 0, roofOk = 0, wallsOk = 0;
            var firstTerrain = new StringBuilder();
            foreach (var (rings, w) in built)
                for (int i = 2; i < rings.Count - 2; i += 8)
                {
                    var r = rings[i];
                    var p = r.C + Vector3.up * 1.5f;
                    samples++;
                    if (Physics.Raycast(p, Vector3.up, out var hu, 30f, VeyraLayers.WorldMask, QueryTriggerInteraction.Ignore) && hu.collider.name.StartsWith("COL_Tunnel_")) roofOk++;
                    bool lw = Physics.Raycast(p, -r.Right, out var hl, w + 3f, VeyraLayers.WorldMask, QueryTriggerInteraction.Ignore) && hl.collider.name.StartsWith("COL_Tunnel_");
                    bool rw = Physics.Raycast(p, r.Right, out var hr, w + 3f, VeyraLayers.WorldMask, QueryTriggerInteraction.Ignore) && hr.collider.name.StartsWith("COL_Tunnel_");
                    if (lw && rw) wallsOk++;
                    else if (firstTerrain.Length < 300) firstTerrain.Append($" wall miss at ({p.x:0}, {p.z:0}): {(lw ? "" : "left " + (hl.collider != null ? hl.collider.name : "nothing"))}{(rw ? "" : " right " + (hr.collider != null ? hr.collider.name : "nothing"))};");
                    for (int k = -2; k <= 2; k++)
                    {
                        float u = k / 2f * (w - 1.0f);
                        var from = r.C + r.Right * u + Vector3.up * (WallTop - 0.3f);
                        downRays++;
                        int n = Physics.RaycastNonAlloc(from, Vector3.down, buf, WallTop + 2f, VeyraLayers.WorldMask, QueryTriggerInteraction.Ignore);
                        float best = float.MaxValue; Collider first = null;
                        for (int j = 0; j < n; j++) if (buf[j].distance < best) { best = buf[j].distance; first = buf[j].collider; }
                        if (first is TerrainCollider) { terrainHits++; if (firstTerrain.Length < 300) firstTerrain.Append($" ({from.x:0}, {from.z:0})"); }
                    }
                }
            log.AppendLine($"  inside check: {samples} stations, roof over the car {roofOk}/{samples}, walls on both sides {wallsOk}/{samples}, "
                           + $"terrain the first thing under the roof {terrainHits} of {downRays} rays{(firstTerrain.Length > 0 ? ":" + firstTerrain : "")}");
            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            log.AppendLine($"  {shells} shell chunks ({tris:N0} LOD0 triangles), {fixtures.Count} light fixtures, a pool of {PoolSize} lights; terrain holes: "
                           + $"{added:N0} cells added in {holeCells.Count} terrains ({before:N0} there before)");
            return log.ToString();
        }
    }
}
