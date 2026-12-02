using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VeyraCity.World;

namespace VeyraCity.EditorTools
{
    /// <summary>
    /// W2 (the user: "if you hit trees you stop", "reduce the number of trees"): counts every tree source of the authoring scene
    /// without changing it. Placement data rows per type; InstancedPropRenderer placements per prototype with the trunk measured
    /// from its bark submesh; capsules under World/PropColliders; terrain tree instances; and every other renderer whose mesh or
    /// object name reads as a tree (kitbash, plazas, landmarks), with or without a collider. Street trees are placed at runtime
    /// (<c>StreetTrees</c>): their count is the player log's "[StreetTrees] N street trees".
    /// Batch: <c>-executeMethod VeyraCity.EditorTools.TreeCensus.BatchRun -veyraCensusOut Logs/W2/census_before.txt</c>
    /// </summary>
    public static class TreeCensus
    {
        static readonly string[] TreeWords = { "tree", "pine", "palm", "deciduous", "oak", "birch", "conifer", "spruce", "redwood", "snag" };

        /// <summary>A prototype, mesh or object name that reads as a tree (bushes and shrubs are not trees).</summary>
        public static bool IsTreeName(string n)
        {
            if (string.IsNullOrEmpty(n)) return false;
            n = n.ToLowerInvariant();
            if (n.Contains("bush") || n.Contains("shrub")) return false;
            foreach (var w in TreeWords) if (n.Contains(w)) return true;
            return n.StartsWith("fir") || n.Contains("_fir");
        }

        /// <summary>
        /// The trunk of a tree mesh in its own space (pivot at the base): radius = the widest bark vertex up to 1.6 m around their mean
        /// (the trunk tubes have rings only at 0 / 1.5 m (broadleaf) or 0 / 5 m (pine), so this is the lowest, widest ring: at least
        /// the trunk's radius at bumper height); height = the highest bark vertex still within 2.5 radii of that axis. False without
        /// a bark submesh.
        /// </summary>
        public static bool MeasureTrunk(Mesh mesh, Material[] mats, out float radius, out float height)
        {
            radius = 0f; height = 0f;
            if (mesh == null || mats == null) return false;
            var vv = mesh.vertices;
            var bark = new List<Vector3>();
            for (int s = 0; s < mesh.subMeshCount && s < mats.Length; s++)
            {
                if (mats[s] == null || mats[s].name.IndexOf("bark", StringComparison.OrdinalIgnoreCase) < 0) continue;
                foreach (int i in mesh.GetTriangles(s)) bark.Add(vv[i]);
            }
            var low = bark.Where(v => v.y >= -0.1f && v.y <= 1.6f).ToList();
            if (low.Count == 0) return false;
            float cx = low.Average(v => v.x), cz = low.Average(v => v.z);
            radius = low.Max(v => Mathf.Sqrt((v.x - cx) * (v.x - cx) + (v.z - cz) * (v.z - cz)));
            float reach = Mathf.Max(2.5f * radius, 0.5f);
            height = bark.Where(v => (v.x - cx) * (v.x - cx) + (v.z - cz) * (v.z - cz) <= reach * reach).Max(v => v.y);
            return true;
        }

        public static void BatchRun()
        {
            var args = Environment.GetCommandLineArgs();
            int a = Array.IndexOf(args, "-veyraCensusOut");
            string outPath = a >= 0 && a + 1 < args.Length ? args[a + 1] : "Logs/W2/census.txt";
            int code = 0;
            string report;
            try
            {
                EditorSceneManager.OpenScene(CellDistributor.AuthoringScene, OpenSceneMode.Single);
                report = Run();
            }
            catch (Exception e) { report = "EXCEPTION " + e; code = 1; }
            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            File.WriteAllText(outPath, report);
            Debug.Log(report);
            if (Application.isBatchMode) EditorApplication.Exit(code);
        }

        /// <summary>The census of the open scene (read-only).</summary>
        public static string Run()
        {
            var sb = new StringBuilder($"Tree census {DateTime.Now:yyyy-MM-dd HH:mm:ss} ({CellDistributor.AuthoringScene}, read-only)\n");

            sb.AppendLine("\n1. Placement data (Assets/_Veyra/Data/vegetation_*.csv, read-only):");
            var dataTypes = new SortedDictionary<string, int>();
            foreach (var f in Directory.GetFiles("Assets/_Veyra/Data", "vegetation_*.csv"))
            {
                int perFile = 0;
                foreach (var line in File.ReadLines(f).Skip(1))
                {
                    int c = line.IndexOf(',');
                    if (c <= 0) continue;
                    string t = line.Substring(0, c);
                    dataTypes[t] = dataTypes.TryGetValue(t, out int n) ? n + 1 : 1;
                    perFile++;
                }
                sb.AppendLine($"   {Path.GetFileName(f)}: {perFile:N0} rows");
            }
            foreach (var kv in dataTypes) sb.AppendLine($"   type {kv.Key}: {kv.Value:N0}{(IsTreeName(kv.Key) ? "" : " (not a tree)")}");

            sb.AppendLine("\n2. InstancedPropRenderer (the data placements as drawn; props on asphalt removed, kerbside ones moved):");
            var ipr = UnityEngine.Object.FindAnyObjectByType<InstancedPropRenderer>();
            int iprTrees = 0;
            if (ipr == null) sb.AppendLine("   none in the scene");
            else
            {
                for (int p = 0; p < ipr.Prototypes.Length; p++)
                {
                    var proto = ipr.Prototypes[p];
                    if (proto == null) continue;
                    int placements = 0, cells = 0;
                    foreach (var cell in ipr.Cells)
                        if (cell.Prototype == p && cell.Placements != null) { placements += cell.Placements.Length; cells++; }
                    bool tree = !proto.IsLamp && IsTreeName(proto.Name);
                    if (tree) iprTrees += placements;
                    string trunk = "";
                    if (tree)
                        trunk = MeasureTrunk(proto.Mesh, proto.Materials, out float r, out float h)
                            ? $", trunk r {r:0.00} m, h {h:0.0} m (mesh {proto.Mesh.name}, {proto.Mesh.bounds.size.y:0.0} m tall)"
                            : ", trunk not measurable (no bark submesh)";
                    sb.AppendLine($"   {proto.Name}: {placements:N0} in {cells} cells{(tree ? " (tree)" : proto.IsLamp ? " (lamp)" : "")}{trunk}");
                }
                sb.AppendLine($"   trees: {iprTrees:N0}");
            }

            var world = EditorSceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(g => g.name == "World");
            sb.AppendLine("\n3. World/PropColliders (static capsules built in the Editor):");
            var pc = world != null ? world.transform.Find("PropColliders") : null;
            if (pc == null) sb.AppendLine("   none");
            else
            {
                var byName = new SortedDictionary<string, int>();
                var squares = new HashSet<GameObject>();
                foreach (var c in pc.GetComponentsInChildren<CapsuleCollider>(true))
                {
                    // W2 trunk objects are named Trunks_<x>_<z> (one per 50 m square): one line for all of them
                    string key = c.name.StartsWith("Trunks_") ? "Trunks (W2, per 50 m square)" : c.name;
                    if (key != c.name) squares.Add(c.gameObject);
                    byName[key] = byName.TryGetValue(key, out int n) ? n + 1 : 1;
                }
                foreach (var kv in byName) sb.AppendLine($"   {kv.Key}: {kv.Value:N0}{(kv.Key.StartsWith("Trunks (W2") ? $" capsules on {squares.Count:N0} objects" : "")}");
            }

            sb.AppendLine("\n4. Terrain tree instances:");
            int tt = 0, terrains = 0;
            var protoNames = new HashSet<string>();
            foreach (var t in UnityEngine.Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include))
            {
                if (t.terrainData == null) continue;
                terrains++;
                tt += t.terrainData.treeInstanceCount;
                foreach (var tp in t.terrainData.treePrototypes) if (tp.prefab != null) protoNames.Add(tp.prefab.name);
            }
            sb.AppendLine($"   {tt:N0} in {terrains} terrains{(protoNames.Count > 0 ? " (prototypes " + string.Join(", ", protoNames) + ")" : "")}");

            sb.AppendLine("\n5. Other renderers that read as trees (not drawn by the InstancedPropRenderer):");
            var other = new SortedDictionary<string, int[]>();   // first two hierarchy levels → (trees, with a collider at the trunk)
            foreach (var root in EditorSceneManager.GetActiveScene().GetRootGameObjects())
                foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
                {
                    string meshName = mf.sharedMesh != null ? mf.sharedMesh.name : "";
                    if (!IsTreeName(mf.name) && !IsTreeName(meshName)) continue;
                    if (mf.name.EndsWith("_LOD1") || mf.name.EndsWith("_LOD2")) continue;
                    var level1 = mf.transform;
                    while (level1.parent != null && level1.parent.parent != null) level1 = level1.parent;
                    string key = level1 == mf.transform && level1.parent == null ? root.name : $"{root.name}/{level1.name}";
                    // a collider at the trunk: any collider of the parent's hierarchy crossing the bottom 2 m of the tree's bounds
                    var r = mf.GetComponent<Renderer>();
                    bool col = false;
                    if (r != null)
                    {
                        var b = r.bounds;
                        var trunkBox = new Bounds(new Vector3(b.center.x, b.min.y + 1f, b.center.z), new Vector3(1f, 2f, 1f));
                        var holder = mf.transform.parent != null ? mf.transform.parent : mf.transform;
                        col = holder.GetComponentsInChildren<Collider>(true).Any(c => c.bounds.Intersects(trunkBox));
                    }
                    if (!other.TryGetValue(key, out var v)) other[key] = v = new int[2];
                    v[0]++; if (col) v[1]++;
                }
            int otherTotal = 0;
            foreach (var kv in other) { sb.AppendLine($"   {kv.Key}: {kv.Value[0]:N0} (with a collider: {kv.Value[1]:N0})"); otherTotal += kv.Value[0]; }
            if (other.Count == 0) sb.AppendLine("   none");

            sb.AppendLine($"\nTotal in the scene: {iprTrees + tt + otherTotal:N0} trees (InstancedPropRenderer {iprTrees:N0}, terrain {tt:N0}, other {otherTotal:N0}); "
                          + "plus the runtime street trees (player log \"[StreetTrees]\").");
            return sb.ToString();
        }
    }
}
