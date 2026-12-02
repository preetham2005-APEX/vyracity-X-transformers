using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VeyraCity.World;

namespace VeyraCity.EditorTools
{
    /// <summary>
    /// Card C3 (BUG-043): instanced props have no GameObjects and so no colliders; cars drove through lamps and trees.
    /// "Veyra/Physics/Build Prop Colliders" adds static colliders under World/PropColliders/&lt;prototype&gt;_&lt;cell&gt;:
    /// lamps → capsule on the pole (r 0.15 m, full height), one object each; bushes, grass and small decoration get none (card:
    /// decorative props &lt; 0.5 m have no collider).
    /// W2 (the user: "if you hit trees you stop"): EVERY tree of the InstancedPropRenderer (the placement-data trees and the baked
    /// street trees) gets a trunk capsule, wherever it stands (C3 gave one only to trees within 15 m of a carriageway, so cars drove
    /// through park and forest trees). The capsule is sized from the prototype's trunk (<see cref="TreeCensus.MeasureTrunk"/>: the
    /// radius of its lowest ring, at least <see cref="MinTrunkRadius"/>; the full trunk height) times the placement's scale, and its lower
    /// cap is buried, so a bumper meets a vertical trunk at any height (nothing to ride up). Pooled per 50 m square: one static object
    /// (Trunks_&lt;x&gt;_&lt;z&gt;) holds the capsules of its square, so tens of thousands of trunks are a few thousand objects that stream
    /// with their cell. Layer Default, like the lamps (the vehicle body collides with it; the chase camera treats it as static world).
    /// Idempotent: the root is rebuilt on every run.
    /// </summary>
    public static class PropColliderBuilder
    {
        public const float MinTrunkRadius = 0.2f, Square = 50f;

        [MenuItem("Veyra/Physics/Build Prop Colliders")]
        static void Menu() => Debug.Log(Build(true));

        public static string Build(bool save)
        {
            var ipr = Object.FindAnyObjectByType<InstancedPropRenderer>();
            if (ipr == null) return "no InstancedPropRenderer in the open scene";
            var scene = EditorSceneManager.GetActiveScene();
            GameObject world = null;
            foreach (var r in scene.GetRootGameObjects()) if (r.name == "World") world = r;
            if (world == null) return "no World root";
            var old = world.transform.Find("PropColliders");
            if (old != null) Object.DestroyImmediate(old.gameObject);
            var root = new GameObject("PropColliders") { isStatic = true }.transform;
            root.SetParent(world.transform, false);
            int lamps = 0, trees = 0, squares = 0, skipped = 0;
            var trunk = new Dictionary<int, (float r, float h, bool measured)>();
            var sizes = new StringBuilder();
            for (int ci = 0; ci < ipr.Cells.Length; ci++)
            {
                var cell = ipr.Cells[ci];
                if (cell.Prototype < 0 || cell.Prototype >= ipr.Prototypes.Length || cell.Placements == null) continue;
                var proto = ipr.Prototypes[cell.Prototype];
                bool lamp = proto.IsLamp, tree = !lamp && TreeCensus.IsTreeName(proto.Name);
                if (!lamp && !tree) { skipped += cell.Placements.Length; continue; }
                if (tree && !trunk.ContainsKey(cell.Prototype))
                {
                    bool ok = TreeCensus.MeasureTrunk(proto.Mesh, proto.Materials, out float tr, out float th);
                    trunk[cell.Prototype] = ok ? (Mathf.Max(tr, MinTrunkRadius), Mathf.Max(th, 3f), true) : (0.25f, 3f, false);
                    var t = trunk[cell.Prototype];
                    sizes.Append($"{proto.Name} r {t.r:0.00} m h {t.h:0.0} m{(ok ? "" : " (no bark submesh: default)")}; ");
                }
                float lampHeight = proto.Mesh != null ? proto.Mesh.bounds.size.y : 10f;
                var cellRoot = new GameObject($"{proto.Name}_{ci}") { isStatic = true }.transform;
                cellRoot.SetParent(root, false);
                var squareRoots = new Dictionary<long, Transform>();
                for (int i = 0; i < cell.Placements.Length; i++)
                {
                    var p = cell.Placements[i];
                    float scale = cell.Scales != null && i < cell.Scales.Length ? cell.Scales[i] : 1f;
                    var pos = new Vector3(p.x, p.y, p.z);
                    if (lamp)
                    {
                        var go = new GameObject("Lamp") { isStatic = true };
                        go.transform.SetParent(cellRoot, false);
                        go.transform.position = pos;
                        var cap = go.AddComponent<CapsuleCollider>();
                        cap.direction = 1;
                        cap.radius = 0.15f * scale;
                        cap.height = lampHeight * scale;
                        cap.center = new Vector3(0f, cap.height / 2f, 0f);
                        lamps++;
                        continue;
                    }
                    int gx = Mathf.FloorToInt(pos.x / Square), gz = Mathf.FloorToInt(pos.z / Square);
                    long key = ((long)gx << 32) ^ (uint)gz;
                    if (!squareRoots.TryGetValue(key, out var sq))
                    {
                        sq = new GameObject($"Trunks_{gx}_{gz}") { isStatic = true }.transform;
                        sq.SetParent(cellRoot, false);
                        sq.position = new Vector3(gx * Square, 0f, gz * Square);
                        squareRoots[key] = sq;
                        squares++;
                    }
                    var (r0, h0, _) = trunk[cell.Prototype];
                    float r = r0 * scale, h = h0 * scale;
                    var c = sq.gameObject.AddComponent<CapsuleCollider>();
                    c.direction = 1;
                    c.radius = r;
                    c.height = h + 2f * r;                                    // the cylinder runs from the ground to the trunk top ...
                    c.center = pos - sq.position + new Vector3(0f, 0.5f * h, 0f);   // ... and the lower cap is under the ground
                    trees++;
                }
            }
            EditorSceneManager.MarkSceneDirty(scene);
            if (save) EditorSceneManager.SaveScene(scene);
            return $"prop colliders: {lamps:N0} lamp capsules, {trees:N0} tree-trunk capsules on {squares:N0} square objects ({Square} m), "
                   + $"{skipped:N0} props without a collider; trunks: {sizes}";
        }
    }
}
