using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using VeyraCity.EditorTools;
using VeyraCity.World;

namespace VeyraCity.Tests
{
    /// <summary>
    /// W2: the tree thinning rule (<see cref="TreeThinning"/>) keeps about 60 % of the trees, never empties a 25 m square, keeps lone
    /// trees, spreads what it keeps, gives the same answer every time and in any input order; on the real placement data it keeps
    /// 58-62 % and the derived list in the project matches the rule. The trunks the colliders are sized from are measurable.
    /// </summary>
    public class TreeThinningTests
    {
        static List<Vector2> Forest()
        {
            var pts = new List<Vector2>();
            var rng = new System.Random(7);
            for (int x = 0; x < 50; x++)
                for (int z = 0; z < 50; z++)   // a dense stand: every 4 m, jittered, 200 x 200 m
                    pts.Add(new Vector2(1000f + x * 4f + (float)rng.NextDouble(), 2000f + z * 4f + (float)rng.NextDouble()));
            for (int i = 0; i < 20; i++) pts.Add(new Vector2(-500f + i * 100f, -800f));   // lone trees 100 m apart
            return pts;
        }

        static long Square(Vector2 p) => ((long)Mathf.FloorToInt(p.x / TreeThinning.Square) << 32) ^ (uint)Mathf.FloorToInt(p.y / TreeThinning.Square);

        [Test]
        public void Thinning_KeepsAboutSixtyPercent_NoBaldSquares_LoneTreesStay()
        {
            var pts = Forest();
            var keep = TreeThinning.Select(pts, TreeThinning.KeepShare);
            float share = keep.Count(k => k) / (float)pts.Count;
            Assert.That(share, Is.InRange(0.57f, 0.63f), "kept share");
            var squares = pts.Select(Square).Distinct().ToList();
            var keptSquares = pts.Where((p, i) => keep[i]).Select(Square).Distinct().ToList();
            Assert.AreEqual(squares.Count, keptSquares.Count, "every 25 m square that had a tree keeps one");
            for (int i = 2500; i < pts.Count; i++) Assert.IsTrue(keep[i], $"lone tree {i} stays");
        }

        [Test]
        public void Thinning_IsDeterministic_InAnyOrder_AndSpreadsTheKeptTrees()
        {
            var pts = Forest();
            var a = TreeThinning.Select(pts, TreeThinning.KeepShare);
            var b = TreeThinning.Select(pts, TreeThinning.KeepShare);
            CollectionAssert.AreEqual(a, b, "same input, same answer");
            var order = Enumerable.Range(0, pts.Count).Reverse().ToList();
            var c = TreeThinning.Select(order.Select(i => pts[i]).ToList(), TreeThinning.KeepShare);
            for (int k = 0; k < order.Count; k++) Assert.AreEqual(a[order[k]], c[k], "the input order does not matter");
            // spread: on a grid a random 60 % pick leaves most trees a 4 m neighbour (mean nearest neighbour about x1.03); the
            // farthest-point pick spreads them out
            float Nn(List<Vector2> l) => l.Average(p => l.Where(q => q != p).Min(q => (q - p).magnitude));
            var dense = pts.Take(2500).ToList();
            float before = Nn(dense), after = Nn(dense.Where((p, i) => a[i]).ToList());
            Assert.Greater(after, before * 1.1f, $"mean nearest neighbour {before:0.00} -> {after:0.00} m");
        }

        [Test]
        public void Thinning_OnThePlacementData_KeepsSixtyPercent_AndTheDerivedListMatches()
        {
            var trees = TreeThinning.LoadDataTrees();
            Assert.Greater(trees.Count, 1000, "data trees");
            var keep = TreeThinning.Select(trees.Select(t => new Vector2(t.Unity.x, t.Unity.z)).ToList(), TreeThinning.KeepShare);
            float share = keep.Count(k => k) / (float)trees.Count;
            Assert.That(share, Is.InRange(0.58f, 0.62f), "kept share of the data trees");
            var squares = trees.Select(t => Square(new Vector2(t.Unity.x, t.Unity.z))).Distinct().Count();
            var keptSquares = trees.Where((t, i) => keep[i]).Select(t => Square(new Vector2(t.Unity.x, t.Unity.z))).Distinct().Count();
            Assert.AreEqual(squares, keptSquares, "no 25 m square of the data loses its last tree");
            Assume.That(File.Exists(TreeThinning.ListPath), "the derived list is built by the treethin step");
            int listed = File.ReadLines(TreeThinning.ListPath).Count() - 1;
            Assert.AreEqual(keep.Count(k => !k), listed, "Data/Derived/tree_thinning.csv lists exactly the thinned trees");
        }

        [Test]
        public void GroundHeight_IsTheGroundUnderATrunk_NotTheTrunksTop()
        {
            // W2: every tree has a trunk capsule; spawns and placements probe the ground with WorldData.GroundHeight
            var ground = new GameObject("Ground");
            ground.AddComponent<BoxCollider>().size = new Vector3(10f, 1f, 10f);
            ground.transform.position = new Vector3(5000f, -0.5f, 5000f);
            var trunk = new GameObject("Trunks_test");
            var cap = trunk.AddComponent<CapsuleCollider>();
            cap.radius = 0.3f; cap.height = 6f; cap.center = new Vector3(0f, 3f, 0f);
            trunk.transform.position = new Vector3(5000f, 0f, 5000f);
            var lamp = new GameObject("Lamp");
            var pole = lamp.AddComponent<CapsuleCollider>();
            pole.radius = 0.15f; pole.height = 10f; pole.center = new Vector3(0f, 5f, 0f);
            lamp.transform.position = new Vector3(5003f, 0f, 5000f);
            try
            {
                Physics.SyncTransforms();
                Assert.AreEqual(0f, WorldData.GroundHeight(new Vector3(5000f, 0f, 5000f), -99f), 0.01f, "under the trunk");
                Assert.AreEqual(0f, WorldData.GroundHeight(new Vector3(5003f, 0f, 5000f), -99f), 0.01f, "under the lamp pole");
                Assert.AreEqual(-99f, WorldData.GroundHeight(new Vector3(5100f, 0f, 5000f), -99f), 0.01f, "nothing under: the fallback");
            }
            finally { Object.DestroyImmediate(ground); Object.DestroyImmediate(trunk); Object.DestroyImmediate(lamp); }
        }

        [Test]
        public void EveryTreeModel_HasAMeasurableTrunk()
        {
            // the models the tree prototypes draw (TreeSwap): their LOD0 bark submesh sizes the trunk capsules
            foreach (var model in new[] { "VC_Tree_Pine", "VC_Tree_Broadleaf", "VC_Tree_Broadleaf2", "VC_Tree_Palm" })
            {
                string path = $"Assets/_Veyra/Art/Models/Vegetation/{model}.fbx";
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Assert.IsNotNull(go, path);
                var mf = go.GetComponentsInChildren<MeshFilter>(true).FirstOrDefault(m => m.name.EndsWith("_LOD0"));
                Assert.IsNotNull(mf, $"{path}: a _LOD0 mesh");
                Assert.IsTrue(TreeCensus.MeasureTrunk(mf.sharedMesh, mf.GetComponent<MeshRenderer>().sharedMaterials, out float r, out float h), $"{path}: a bark submesh");
                Assert.That(r, Is.InRange(0.1f, 0.8f), $"{path}: trunk radius {r:0.00} m");
                Assert.GreaterOrEqual(h, 2.5f, $"{path}: trunk height {h:0.0} m");
                Debug.Log($"[W2] {model}: trunk r {r:0.00} m, h {h:0.0} m");
            }
        }
    }
}
