using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using VeyraCity.World;
using Object = UnityEngine.Object;

namespace VeyraCity.EditorTools
{
    /// <summary>
    /// W2 (the user: "reduce the number of trees"): a seeded, re-runnable thinning of the placement-data trees.
    /// DERIVED, NOT DATA (like LampFill and the road decals): the vegetation CSVs stay as they are; this rule decides from them alone
    /// which trees the world leaves out, lists them in <see cref="ListPath"/> and removes those placements from the
    /// InstancedPropRenderer. WorldBuildBatch step <c>treethin</c>.
    /// Rule: the data trees (bushes are not trees) fall into 25 m squares; a square with n trees keeps clamp(round(n x f), 1, n), f the
    /// same everywhere and chosen so the city keeps <see cref="KeepShare"/> of its data trees. Dense forest and park interiors lose the
    /// most, a square never loses its last tree (no bald patches) and a lone tree always stays. Within a square the kept trees are the
    /// most spread out (farthest-point order from the tree with the lowest seeded hash), so a thinned stand stays even.
    /// Idempotent: the list depends only on the data, and a placement already gone is not removed twice (a second run removes 0).
    /// A placement that PropRoadClear moved out with a widened road is matched by its data position (prop_road_moves.csv).
    /// Thinning only removes; bringing a tree back means rebuilding the props from the data. Street trees (StreetTreeBake) are
    /// thinned by their wider spacing instead.
    /// </summary>
    public static class TreeThinning
    {
        public const string ListPath = "Assets/_Veyra/Data/Derived/tree_thinning.csv";
        public const float Square = 25f, KeepShare = 0.6f;
        const uint Seed = 0x7EE5EEDu;

        static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;
        /// <summary>A position to 0.1 m, the data's precision (CSV coordinates have one decimal).</summary>
        public static long PosKey(float x, float z) => Key(Mathf.RoundToInt(x * 10f), Mathf.RoundToInt(z * 10f));

        static uint Hash(Vector2 p)
        {
            unchecked
            {
                uint h = Seed ^ (uint)Mathf.RoundToInt(p.x * 10f) * 0x9E3779B1u;
                h = (h ^ (h >> 15)) * 0x85EBCA77u;
                h ^= (uint)Mathf.RoundToInt(p.y * 10f) * 0xC2B2AE3Du;
                h = (h ^ (h >> 13)) * 0x27D4EB2Fu;
                return h ^ (h >> 16);
            }
        }

        static int Quota(int n, float f) => Mathf.Clamp(Mathf.RoundToInt(n * f), 1, n);

        /// <summary>Which of <paramref name="pts"/> (x, z) the rule keeps. Pure and deterministic (the order of the input does not matter).</summary>
        public static bool[] Select(IReadOnlyList<Vector2> pts, float keepShare, float square = Square)
        {
            var keep = new bool[pts.Count];
            var groups = new Dictionary<long, List<int>>();
            for (int i = 0; i < pts.Count; i++)
            {
                long k = Key(Mathf.FloorToInt(pts[i].x / square), Mathf.FloorToInt(pts[i].y / square));
                if (!groups.TryGetValue(k, out var l)) groups[k] = l = new List<int>();
                l.Add(i);
            }
            // the same share f in every square; the total kept grows with f, so bisect it to the target
            int target = Mathf.RoundToInt(keepShare * pts.Count);
            int Count(float f) { int s = 0; foreach (var g in groups.Values) s += Quota(g.Count, f); return s; }
            float lo = 0f, hi = 1f;
            for (int it = 0; it < 40; it++) { float mid = 0.5f * (lo + hi); if (Count(mid) < target) lo = mid; else hi = mid; }
            var minD = new Dictionary<int, float>();
            foreach (var g in groups.Values)
            {
                int quota = Quota(g.Count, hi);
                if (quota >= g.Count) { foreach (int i in g) keep[i] = true; continue; }
                // farthest-point order: the lowest hash first, then always the tree farthest from those already kept (ties: lower hash)
                int first = g[0];
                foreach (int i in g) if (Hash(pts[i]) < Hash(pts[first])) first = i;
                keep[first] = true;
                minD.Clear();
                foreach (int i in g) if (i != first) minD[i] = (pts[i] - pts[first]).sqrMagnitude;
                for (int n = 1; n < quota; n++)
                {
                    int best = -1; float bestD = -1f;
                    foreach (var kv in minD)
                        if (kv.Value > bestD || (kv.Value == bestD && Hash(pts[kv.Key]) < Hash(pts[best]))) { best = kv.Key; bestD = kv.Value; }
                    keep[best] = true;
                    minD.Remove(best);
                    foreach (int i in minD.Keys.ToList()) minD[i] = Mathf.Min(minD[i], (pts[i] - pts[best]).sqrMagnitude);
                }
            }
            return keep;
        }

        public struct DataTree { public string File; public int Row; public string Type; public Vector3 Unity; }

        /// <summary>Every tree row of the vegetation CSVs (bushes and shrubs left out), in file and row order.</summary>
        public static List<DataTree> LoadDataTrees()
        {
            var inv = CultureInfo.InvariantCulture;
            var list = new List<DataTree>();
            foreach (var f in Directory.GetFiles("Assets/_Veyra/Data", "vegetation_*.csv").OrderBy(x => x, StringComparer.Ordinal))
            {
                string[] head = null;
                int iType = 0, iX = -1, iY = -1, iZ = -1, row = 0;
                foreach (var line in File.ReadLines(f))
                {
                    var c = line.Split(',');
                    if (head == null)
                    {
                        head = c;
                        iType = Array.IndexOf(head, "type"); iX = Array.IndexOf(head, "unity_x"); iY = Array.IndexOf(head, "unity_y"); iZ = Array.IndexOf(head, "unity_z");
                        if (iType < 0 || iX < 0 || iY < 0 || iZ < 0) throw new InvalidDataException($"{f}: no type / unity_x / unity_y / unity_z column");
                        continue;
                    }
                    row++;
                    if (c.Length <= iZ || !TreeCensus.IsTreeName(c[iType])) continue;
                    list.Add(new DataTree { File = Path.GetFileName(f), Row = row, Type = c[iType],
                        Unity = new Vector3(float.Parse(c[iX], inv), float.Parse(c[iY], inv), float.Parse(c[iZ], inv)) });
                }
            }
            return list;
        }

        public static string Run()
        {
            var inv = CultureInfo.InvariantCulture;
            var ipr = Object.FindAnyObjectByType<InstancedPropRenderer>();
            if (ipr == null) return "treethin: no InstancedPropRenderer in the open scene\n";
            var trees = LoadDataTrees();
            var keep = Select(trees.Select(t => new Vector2(t.Unity.x, t.Unity.z)).ToList(), KeepShare);
            var removed = new HashSet<long>();
            var list = new StringBuilder("file,row,type,unity_x,unity_y,unity_z\n");
            var perFile = new SortedDictionary<string, int[]>(StringComparer.Ordinal);   // kept, removed
            var perType = new SortedDictionary<string, int[]>(StringComparer.Ordinal);
            for (int i = 0; i < trees.Count; i++)
            {
                var t = trees[i];
                if (!perFile.TryGetValue(t.File, out var pf)) perFile[t.File] = pf = new int[2];
                if (!perType.TryGetValue(t.Type, out var pt)) perType[t.Type] = pt = new int[2];
                if (keep[i]) { pf[0]++; pt[0]++; continue; }
                pf[1]++; pt[1]++;
                removed.Add(PosKey(t.Unity.x, t.Unity.z));
                list.Append(t.File).Append(',').Append(t.Row).Append(',').Append(t.Type).Append(',')
                    .Append(t.Unity.x.ToString("0.0", inv)).Append(',').Append(t.Unity.y.ToString("0.00", inv)).Append(',').Append(t.Unity.z.ToString("0.0", inv)).Append('\n');
            }
            Directory.CreateDirectory(Path.GetDirectoryName(ListPath));
            File.WriteAllText(ListPath, list.ToString());
            AssetDatabase.ImportAsset(ListPath);

            // the data position of a placement PropRoadClear moved out with its road ("to" → "from")
            var dataPos = new Dictionary<long, Vector2>();
            if (File.Exists(PropRoadClear.MovesPath))
                foreach (var line in File.ReadAllLines(PropRoadClear.MovesPath).Skip(1))
                {
                    var f = line.Split(',');
                    if (f.Length >= 8) dataPos[PosKey(float.Parse(f[0], inv), float.Parse(f[2], inv))] = new Vector2(float.Parse(f[4], inv), float.Parse(f[6], inv));
                }
            int removedNow = 0, left = 0;
            var perProto = new SortedDictionary<string, int[]>(StringComparer.Ordinal);   // left, removed now
            var cells = new List<InstancedPropRenderer.Cell>();
            foreach (var cell in ipr.Cells)
            {
                var proto = cell.Prototype >= 0 && cell.Prototype < ipr.Prototypes.Length ? ipr.Prototypes[cell.Prototype] : null;
                bool dataTree = proto != null && !proto.IsLamp && TreeCensus.IsTreeName(proto.Name) && proto.Name != InstancedPropRenderer.StreetTreePrototype;
                if (!dataTree || cell.Placements == null) { cells.Add(cell); continue; }
                if (!perProto.TryGetValue(proto.Name, out var pp)) perProto[proto.Name] = pp = new int[2];
                var p = new List<Vector4>(cell.Placements.Length);
                var s = new List<float>(cell.Placements.Length);
                for (int i = 0; i < cell.Placements.Length; i++)
                {
                    var q = cell.Placements[i];
                    var d = dataPos.TryGetValue(PosKey(q.x, q.z), out var moved) ? moved : new Vector2(q.x, q.z);
                    if (removed.Contains(PosKey(d.x, d.y))) { removedNow++; pp[1]++; continue; }
                    p.Add(q);
                    s.Add(cell.Scales != null && i < cell.Scales.Length ? cell.Scales[i] : 1f);
                    left++; pp[0]++;
                }
                if (p.Count == 0) continue;
                cell.Placements = p.ToArray();
                cell.Scales = s.ToArray();
                cells.Add(cell);
            }
            ipr.Cells = cells.ToArray();
            EditorUtility.SetDirty(ipr);

            int kept = keep.Count(k => k);
            var sb = new StringBuilder();
            sb.AppendLine($"W2 tree thinning (seeded, {Square} m squares, keep {KeepShare:P0}, never a square's last tree): data trees {trees.Count:N0}, "
                          + $"kept {kept:N0} ({(float)kept / Mathf.Max(1, trees.Count):P1}), thinned {trees.Count - kept:N0}; list {ListPath}");
            foreach (var kv in perFile) sb.AppendLine($"  {kv.Key}: kept {kv.Value[0]:N0}, thinned {kv.Value[1]:N0}");
            foreach (var kv in perType) sb.AppendLine($"  type {kv.Key}: kept {kv.Value[0]:N0}, thinned {kv.Value[1]:N0}");
            sb.AppendLine($"  InstancedPropRenderer: removed now {removedNow:N0} placements (0 on a re-run), data-tree placements left {left:N0}");
            foreach (var kv in perProto) sb.AppendLine($"    {kv.Key}: left {kv.Value[0]:N0}, removed now {kv.Value[1]:N0}");
            return sb.ToString();
        }
    }
}
