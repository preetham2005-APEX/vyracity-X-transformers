using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using VeyraCity.VehiclePhysics;
using VeyraCity.World;

namespace VeyraCity.AI
{
    /// <summary>
    /// Street trees along city sidewalks (GTA's tree-lined avenues; our kerbs were bare). Uses the broadleaf tree
    /// prototypes the world builder already made for <see cref="InstancedPropRenderer"/>, places them every ~14 m on
    /// both sides of collector and arterial roads (skipping junctions, bridges and building footprints), and draws
    /// the ones near the player with GPU instancing. Trunk colliders (Phase B, D2 request): a pool of capsules
    /// (r 0.25 m × scale, 3.2 m high, layer Default) follows the trees within <see cref="ColliderRadius"/> of the player.
    /// W2: superseded where the Editor has baked the street trees (StreetTreeBake: the same rule at 23 m, as InstancedPropRenderer
    /// placements with static trunk capsules); then this component stays idle. Kept for scenes without the baked prototype.
    /// </summary>
    public sealed class StreetTrees : MonoBehaviour
    {
        public VehicleController Player;
        public float Spacing = 14f, DrawRadius = 260f;
        [Tooltip("Trees nearer than this cast shadows and use the full mesh; farther ones use the low LOD without shadows")]
        public float NearRadius = 85f;
        public bool Active = true;
        [Tooltip("Trees within this distance of the player get a trunk capsule from the pool")]
        public float ColliderRadius = 70f;
        const int MaxColliders = 160;
        readonly List<CapsuleCollider> pool = new List<CapsuleCollider>(MaxColliders);
        public int ActiveColliders { get; private set; }

        static readonly HashSet<string> TreeClasses = new HashSet<string> { "CO", "AR" };
        readonly Dictionary<long, List<Matrix4x4>> grid = new Dictionary<long, List<Matrix4x4>>();
        readonly List<Matrix4x4> visible = new List<Matrix4x4>();
        readonly List<Matrix4x4> far = new List<Matrix4x4>();
        readonly Matrix4x4[] batch = new Matrix4x4[1023];
        InstancedPropRenderer.Prototype proto;
        const float Cell = 100f;
        bool built;
        IEnumerator buildJob;
        /// <summary>Candidate positions placed between yields (BUG-170): each one costs road queries + a raycast.</summary>
        const int YieldEvery = 4;
        float timer;
        static readonly RaycastHit[] hits = new RaycastHit[8];

        static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;

        /// <summary>
        /// Builds the slot table a few positions at a time (BUG-170). Placing every tree in one frame cost 225 ms and
        /// drove the 2,037 ms worst frame of iteration 41; the work is the same, only spread over frames by
        /// <see cref="FrameBudget.Pump"/>. Trees appear over the first seconds behind the menu, as before.
        /// </summary>
        IEnumerator BuildSteps()
        {
            var ipr = InstancedPropRenderer.Instance;
            if (ipr == null) { built = true; yield break; }
            // W2: the street trees are baked into the InstancedPropRenderer in the Editor (StreetTreeBake), with static trunk capsules
            if (System.Array.Exists(ipr.Prototypes, p => p != null && p.Name == InstancedPropRenderer.StreetTreePrototype))
            {
                built = true;
                Debug.Log("[StreetTrees] baked in the InstancedPropRenderer (W2): idle");
                yield break;
            }
            foreach (var p in ipr.Prototypes)
            {
                if (p == null || p.Mesh == null || p.IsLamp) continue;
                string n = p.Name != null ? p.Name.ToLowerInvariant() : "";
                if (!n.Contains("tree") || n.Contains("pine") || n.Contains("conifer") || n.Contains("palm")) continue;
                proto = p;
                break;
            }
            if (proto == null) { built = true; Debug.Log("[StreetTrees] no broadleaf tree prototype found"); yield break; }
            var roads = WorldData.Roads;
            int count = 0, sinceYield = 0;
            for (int r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                if (!TreeClasses.Contains(road.Data.cls) || road.Path.Closed) continue;
                float len = road.Path.Length;
                int k = 0;
                for (float s = 18f; s < len - 18f; s += Spacing, k++)
                {
                    if (++sinceYield >= YieldEvery) { sinceYield = 0; yield return null; }
                    var p = road.Path.PositionAt(s);
                    var t = road.Path.TangentAt(s);
                    var right = new Vector3(t.z, 0f, -t.x).normalized;
                    int hint = road.Path.SegmentAt(s);   // binary search (iteration 9: Project(window 0) scanned every segment)
                    if (road.StructureAt(hint) != StructureKind.None) continue;
                    for (int side = -1; side <= 1; side += 2)
                    {
                        var rng = new System.Random(r * 4099 + k * 17 + side);
                        if (rng.NextDouble() < 0.15) continue;   // a few gaps (driveways, shop fronts)
                        var pos = p + right * side * (road.HalfWidthAt(s) + 2.4f);   // RD3: the kerb here
                        if (NearOtherRoad(pos, t, r)) continue;
                        if (!Ground(pos, out var ground)) continue;
                        float scale = 0.8f + (float)rng.NextDouble() * 0.45f;
                        var m = Matrix4x4.TRS(ground, Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f), Vector3.one * scale);
                        long key = Key(Mathf.FloorToInt(ground.x / Cell), Mathf.FloorToInt(ground.z / Cell));
                        if (!grid.TryGetValue(key, out var list)) grid[key] = list = new List<Matrix4x4>();
                        list.Add(m);
                        count++;
                    }
                }
            }
            built = true;
            Debug.Log($"[StreetTrees] {count} street trees ({proto.Name})");
        }

        static bool NearOtherRoad(Vector3 pos, Vector3 along, int road)
        {
            // no array here: this runs once per candidate position and the garbage showed up in the worst frames
            if (WorldData.NearestRoad(pos, 5f, out var a) && a.Road != road) return true;
            if (WorldData.NearestRoad(pos + along * 8f, 5f, out var b) && b.Road != road) return true;
            if (WorldData.NearestRoad(pos - along * 8f, 5f, out var c) && c.Road != road) return true;
            return false;
        }

        /// <summary>Ground under the point; false inside a building footprint (UBX collider) or over water.</summary>
        static bool Ground(Vector3 pos, out Vector3 ground)
        {
            ground = pos;
            int n = Physics.RaycastNonAlloc(pos + Vector3.up * 80f, Vector3.down, hits, 200f, VeyraCity.Core.VeyraLayers.WorldMask, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            Collider top = null;
            for (int i = 0; i < n; i++)
                if (hits[i].distance < best) { best = hits[i].distance; top = hits[i].collider; ground = hits[i].point; }
            if (top == null) return false;
            if (top.name.StartsWith("UBX") || top.name.StartsWith("UCX")) return false;
            return ground.y > 0.5f;
        }

        void Update()
        {
            long fc0 = VeyraCity.Core.FrameCost.Start();
            UpdateBody();
            VeyraCity.Core.FrameCost.Stop("StreetTrees", fc0);
        }

        void UpdateBody()
        {
            // iteration 10: build the slot tables right after the scene loads (behind the menu), on staggered frames,
            // instead of on the first frame of free roam
            // BUG-170: pump the build within a frame budget instead of doing it all on one frame.
            if (!built && Active && Time.frameCount > 5)
            {
                if (buildJob == null) buildJob = BuildSteps();
                if (!VeyraCity.Core.FrameBudget.Pump(buildJob)) buildJob = null;
            }
            if (!Active || Player == null) return;
            timer -= Time.deltaTime;
            if (timer <= 0f)
            {
                timer = 0.5f;
                visible.Clear();
                far.Clear();
                if (proto != null)
                {
                    Vector3 f = Player.transform.position;
                    int cx = Mathf.FloorToInt(f.x / Cell), cz = Mathf.FloorToInt(f.z / Cell);
                    int reach = Mathf.CeilToInt(DrawRadius / Cell);
                    float r2 = DrawRadius * DrawRadius, n2 = NearRadius * NearRadius;
                    for (int x = cx - reach; x <= cx + reach; x++)
                        for (int z = cz - reach; z <= cz + reach; z++)
                            if (grid.TryGetValue(Key(x, z), out var list))
                                foreach (var m in list)
                                {
                                    Vector3 p = m.GetColumn(3);
                                    float d2 = (p - f).sqrMagnitude;
                                    if (d2 < n2) visible.Add(m);
                                    else if (d2 < r2) far.Add(m);
                                }
                    UpdateColliders(f);
                }
            }
            if (proto == null) return;
            var bounds = new Bounds(Player.transform.position, Vector3.one * (DrawRadius * 2.2f));
            // iteration 4: shadows and the full mesh only near the car (iteration 3 drew ~1,500 full trees into every
            // shadow cascade: p99 25 → 50 ms)
            Draw(proto.Mesh, proto.Materials, visible, ShadowCastingMode.On, bounds);
            bool low = proto.LowMesh != null && proto.LowMaterials != null && proto.LowMaterials.Length > 0;
            Draw(low ? proto.LowMesh : proto.Mesh, low ? proto.LowMaterials : proto.Materials, far, ShadowCastingMode.Off, bounds);
        }

        /// <summary>Moves pooled trunk capsules onto the trees nearest the player (visible holds every tree within NearRadius).</summary>
        void UpdateColliders(Vector3 f)
        {
            float c2 = ColliderRadius * ColliderRadius;
            int used = 0;
            for (int i = 0; i < visible.Count && used < MaxColliders; i++)
            {
                var m = visible[i];
                Vector3 p = m.GetColumn(3);
                if ((p - f).sqrMagnitude > c2) continue;
                float scale = ((Vector3)m.GetColumn(1)).magnitude;
                if (used >= pool.Count)
                {
                    var go = new GameObject("TreeTrunk") { layer = 0 };
                    go.transform.SetParent(transform, false);
                    var cap = go.AddComponent<CapsuleCollider>();
                    cap.direction = 1;
                    pool.Add(cap);
                }
                var c = pool[used++];
                c.transform.position = p;
                c.radius = 0.25f * scale;
                c.height = 3.2f * scale;
                c.center = new Vector3(0f, c.height * 0.5f, 0f);
                if (!c.enabled) c.enabled = true;
            }
            for (int i = used; i < pool.Count; i++) if (pool[i].enabled) pool[i].enabled = false;
            ActiveColliders = used;
        }

        void Draw(Mesh mesh, Material[] mats, List<Matrix4x4> list, ShadowCastingMode shadows, Bounds bounds)
        {
            if (mesh == null || mats == null || list.Count == 0) return;
            for (int sub = 0; sub < mesh.subMeshCount && sub < mats.Length; sub++)
            {
                var mat = mats[sub];
                if (mat == null) continue;
                var rp = new RenderParams(mat) { shadowCastingMode = shadows, receiveShadows = true, worldBounds = bounds };
                for (int start = 0; start < list.Count; start += batch.Length)
                {
                    int count = Mathf.Min(batch.Length, list.Count - start);
                    list.CopyTo(start, batch, 0, count);
                    Graphics.RenderMeshInstanced(rp, mesh, sub, batch, count);
                }
            }
        }
    }
}
