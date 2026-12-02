using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using VeyraCity.Core;
using VeyraCity.World;
using Object = UnityEngine.Object;

namespace VeyraCity.EditorTools
{
    /// <summary>
    /// W2: the street trees, baked. <c>StreetTrees</c> placed them at runtime (every 14 m on both sides of CO / AR roads, 2.4 m behind
    /// the kerb, skipping structures, junctions, building footprints and water), with a pool of trunk capsules near the player only and
    /// a result that depended on which cells had streamed in. Now the Editor places them once by the same rule with a wider spacing
    /// (<see cref="Spacing"/> 23 m: the user's "reduce the number of trees", about 40 % fewer along every row), as InstancedPropRenderer
    /// placements of the prototype <see cref="InstancedPropRenderer.StreetTreePrototype"/> (the broadleaf meshes; full mesh and
    /// shadows to 85 m, the low mesh to 260 m, as StreetTrees drew them). So they get static trunk capsules like every other tree
    /// (PropColliderBuilder) and StreetTrees stays idle. WorldBuildBatch step <c>streettrees</c>; run <c>propcolliders</c> (or <c>propclear</c> in a drive-surface chain) after it.
    /// DERIVED, NOT DATA (like LampFill): a deterministic rule from the road network data; a re-run first removes its own placements
    /// (idempotent). List: <see cref="ListPath"/>.
    /// </summary>
    public static class StreetTreeBake
    {
        public const string ListPath = "Assets/_Veyra/Data/Derived/street_trees.csv";
        public const float Spacing = 23f;
        const float Kerb = 2.4f, Cell = 250f;
        static readonly HashSet<string> TreeClasses = new HashSet<string> { "CO", "AR" };

        public static string Run()
        {
            var inv = CultureInfo.InvariantCulture;
            WorldData.EnsureLoaded();
            Physics.SyncTransforms();
            var ipr = Object.FindAnyObjectByType<InstancedPropRenderer>();
            if (ipr == null) return "streettrees: no InstancedPropRenderer in the open scene\n";
            // the broadleaf prototype StreetTrees drew (the first tree that is not a pine, conifer or palm)
            int broad = System.Array.FindIndex(ipr.Prototypes, p => p != null && p.Mesh != null && !p.IsLamp && p.Name != InstancedPropRenderer.StreetTreePrototype
                && p.Name.ToLowerInvariant().Contains("tree") && !p.Name.ToLowerInvariant().Contains("pine") && !p.Name.ToLowerInvariant().Contains("conifer")
                && !p.Name.ToLowerInvariant().Contains("palm"));
            if (broad < 0) return "streettrees: no broadleaf tree prototype\n";
            var b = ipr.Prototypes[broad];
            int pi = System.Array.FindIndex(ipr.Prototypes, p => p != null && p.Name == InstancedPropRenderer.StreetTreePrototype);
            if (pi < 0)
            {
                var list = ipr.Prototypes.ToList();
                list.Add(new InstancedPropRenderer.Prototype { Name = InstancedPropRenderer.StreetTreePrototype });
                ipr.Prototypes = list.ToArray();
                pi = ipr.Prototypes.Length - 1;
            }
            var st = ipr.Prototypes[pi];
            st.Mesh = b.Mesh; st.Materials = b.Materials; st.LowMesh = b.LowMesh; st.LowMaterials = b.LowMaterials;
            st.LodDistance = 85f; st.ShadowDistance = 85f; st.DrawDistance = 260f; st.IsLamp = false; st.LightOffset = Vector3.zero;
            // a re-run starts from scratch: our own cells out
            int before = ipr.Cells.Where(c => c.Prototype == pi && c.Placements != null).Sum(c => c.Placements.Length);
            var cells = ipr.Cells.Where(c => c.Prototype != pi).ToList();

            var world = ipr.gameObject.scene.GetRootGameObjects().FirstOrDefault(g => g.name == "World");
            var props = world != null ? world.transform.Find("PropColliders") : null;
            var hits = new RaycastHit[16];
            bool Ground(Vector3 pos, out Vector3 ground)
            {
                ground = pos;
                int n = Physics.RaycastNonAlloc(pos + Vector3.up * 80f, Vector3.down, hits, 200f, VeyraLayers.WorldMask, QueryTriggerInteraction.Ignore);
                float best = float.MaxValue;
                Collider top = null;
                for (int i = 0; i < n; i++)
                {
                    var c = hits[i].collider;
                    if (props != null && c.transform.IsChildOf(props)) continue;   // never stand on a lamp or another trunk
                    if (c.attachedRigidbody != null) continue;
                    if (hits[i].distance < best) { best = hits[i].distance; top = c; ground = hits[i].point; }
                }
                if (top == null) return false;
                if (top.name.StartsWith("UBX") || top.name.StartsWith("UCX")) return false;   // a building footprint
                return ground.y > 0.5f;   // not over water
            }
            bool NearOtherRoad(Vector3 pos, Vector3 along, int road)
            {
                if (WorldData.NearestRoad(pos, 5f, out var a) && a.Road != road) return true;
                if (WorldData.NearestRoad(pos + along * 8f, 5f, out var c) && c.Road != road) return true;
                if (WorldData.NearestRoad(pos - along * 8f, 5f, out var d) && d.Road != road) return true;
                return false;
            }

            var grid = new Dictionary<(int, int), (List<Vector4> p, List<float> s)>();
            var csv = new StringBuilder("road,s,side,unity_x,unity_y,unity_z,yaw,scale\n");
            int count = 0, gaps = 0, noGround = 0, junction = 0, structure = 0;
            var roads = WorldData.Roads;
            for (int r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                if (!TreeClasses.Contains(road.Data.cls) || road.Path.Closed) continue;
                float len = road.Path.Length;
                int k = 0;
                for (float s = 18f; s < len - 18f; s += Spacing, k++)
                {
                    var p = road.Path.PositionAt(s);
                    var t = road.Path.TangentAt(s);
                    var right = new Vector3(t.z, 0f, -t.x).normalized;
                    if (road.StructureAt(road.Path.SegmentAt(s)) != StructureKind.None) { structure += 2; continue; }
                    for (int side = -1; side <= 1; side += 2)
                    {
                        var rng = new System.Random(r * 4099 + k * 17 + side);
                        if (rng.NextDouble() < 0.15) { gaps++; continue; }   // a few gaps (driveways, shop fronts)
                        var pos = p + right * side * (road.HalfWidthAt(s) + Kerb);
                        if (NearOtherRoad(pos, t, r)) { junction++; continue; }
                        if (!Ground(pos, out var ground)) { noGround++; continue; }
                        float scale = 0.8f + (float)rng.NextDouble() * 0.45f;
                        float yaw = (float)rng.NextDouble() * 360f;
                        var key = (Mathf.FloorToInt(ground.x / Cell), Mathf.FloorToInt(ground.z / Cell));
                        if (!grid.TryGetValue(key, out var c)) grid[key] = c = (new List<Vector4>(), new List<float>());
                        c.p.Add(new Vector4(ground.x, ground.y, ground.z, yaw));
                        c.s.Add(scale);
                        csv.Append(road.Data.id).Append(',').Append(s.ToString("0.0", inv)).Append(',').Append(side).Append(',')
                           .Append(ground.x.ToString("0.00", inv)).Append(',').Append(ground.y.ToString("0.00", inv)).Append(',').Append(ground.z.ToString("0.00", inv)).Append(',')
                           .Append(yaw.ToString("0.0", inv)).Append(',').Append(scale.ToString("0.000", inv)).Append('\n');
                        count++;
                    }
                }
            }
            foreach (var kv in grid.OrderBy(kv => kv.Key.Item1).ThenBy(kv => kv.Key.Item2))
            {
                var pl = kv.Value.p.ToArray();
                var bounds = new Bounds(new Vector3(pl[0].x, pl[0].y, pl[0].z), Vector3.one);
                foreach (var q in pl) bounds.Encapsulate(new Vector3(q.x, q.y, q.z));
                bounds.Expand(new Vector3(16f, 40f, 16f));
                cells.Add(new InstancedPropRenderer.Cell { Prototype = pi, Bounds = bounds, Placements = pl, Scales = kv.Value.s.ToArray() });
            }
            ipr.Cells = cells.ToArray();
            EditorUtility.SetDirty(ipr);
            Directory.CreateDirectory(Path.GetDirectoryName(ListPath));
            File.WriteAllText(ListPath, csv.ToString());
            AssetDatabase.ImportAsset(ListPath);
            return $"W2 street trees baked ({InstancedPropRenderer.StreetTreePrototype} = {b.Name} meshes, every {Spacing} m on both sides of CO / AR roads, "
                   + $"{Kerb} m behind the kerb): {count:N0} in {grid.Count} cells (before this run {before:N0}); skipped: gaps {gaps:N0}, junctions {junction:N0}, "
                   + $"structures {structure:N0}, building / water / no ground {noGround:N0}; list {ListPath}\n";
        }
    }
}
