using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using VeyraCity.VehiclePhysics;
using VeyraCity.World;

namespace VeyraCity.AI
{
    /// <summary>
    /// Cars parked along the kerbs of city streets (collector, service and arterial roads), the GTA V street-life cue
    /// the iteration-1 captures were missing. Slots are generated once from the road network and are deterministic
    /// (the same car, model and colour is there every time you come back); only slots near the player are
    /// instantiated, from a pool. Parked cars are kinematic until something hits them, then they become physics
    /// bodies and get shoved like in GTA.
    /// </summary>
    public sealed class ParkedCars : MonoBehaviour
    {
        public GameObject[] Prefabs = Array.Empty<GameObject>();
        public VehicleController Player;
        public bool Active = true;
        public float SpawnRadius = 140f, DespawnRadius = 175f;
        public int MaxCars = 70;
        [Range(0f, 1f)] public float Occupancy = 0.42f;
        public float Spacing = 10.5f;

        public static readonly HashSet<string> ParkingClasses = new HashSet<string> { "CO", "SV", "AR" };
        static readonly Color[] Paints =
        {
            new Color(0.75f, 0.75f, 0.78f), new Color(0.08f, 0.08f, 0.09f), new Color(0.9f, 0.9f, 0.92f), new Color(0.45f, 0.06f, 0.06f),
            new Color(0.10f, 0.18f, 0.38f), new Color(0.32f, 0.34f, 0.36f), new Color(0.55f, 0.48f, 0.36f), new Color(0.12f, 0.28f, 0.22f),
        };

        struct Slot { public Vector3 Pos; public Vector3 Dir; public int Model; public Color Paint; public float Grade; }
        readonly List<Slot> slots = new List<Slot>();

        /// <summary>QA (P5 rest test): the kerbside slots built so far, their direction and the road grade under them.</summary>
        public bool Built => built;
        public int SlotCount => slots.Count;
        public Vector3 SlotPosition(int i) => slots[i].Pos;
        public Vector3 SlotDirection(int i) => slots[i].Dir;
        public float SlotGrade(int i) => slots[i].Grade;
        readonly Dictionary<long, List<int>> grid = new Dictionary<long, List<int>>();
        readonly Dictionary<int, GameObject> live = new Dictionary<int, GameObject>();
        /// <summary>The parked cars spawned now (QA: T1b street-life counts).</summary>
        public IEnumerable<GameObject> Live => live.Values;
        readonly Dictionary<int, Stack<GameObject>> pools = new Dictionary<int, Stack<GameObject>>();
        const float Cell = 100f;
        bool built;
        IEnumerator buildJob;
        /// <summary>Kerbside slots tested between yields (BUG-170): each one costs a road query and a raycast.</summary>
        const int YieldEvery = 4;
        float timer;

        static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;

        /// <summary>
        /// T1b: the street-life level (StreetLifeProfile). Occupancy is drawn when the slot table is built, so a new occupancy rebuilds
        /// it (a lower one keeps a subset of the same slots: each draw is seeded per slot).
        /// </summary>
        public void SetLevel(float occupancy, int maxCars)
        {
            MaxCars = maxCars;
            if (Mathf.Approximately(occupancy, Occupancy)) return;
            Occupancy = occupancy;
            if (live.Count > 0) ClearAll();
            slots.Clear();
            grid.Clear();
            built = false;
            buildJob = null;
        }

        /// <summary>
        /// Builds the kerbside slot table a few positions at a time (BUG-170). The whole-city build cost 167 ms on
        /// one frame; the work is identical, only spread by <see cref="FrameBudget.Pump"/>. Cars are spawned and
        /// recycled from the slots near the player each tick, so a partly built table just parks fewer cars at first.
        /// </summary>
        IEnumerator BuildSteps()
        {
            if (Prefabs == null || Prefabs.Length == 0) { built = true; yield break; }
            var roads = WorldData.Roads;
            int sinceYield = 0, noRoom = 0;
            for (int r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                if (!ParkingClasses.Contains(road.Data.cls) || road.Path.Closed) continue;
                if (road.Data.width < 7f) continue;      // too narrow to park and still drive
                // S1: a parked car (centre 0.95 m inside the kerb, 1.9 m wide) must leave the driving lanes clear: its inner side stays
                // outside the outermost lane of RoadPath.LaneOffset's layout, or that road gets no parking
                int lanes = Mathf.Max(1, road.Data.lanes);
                if (road.HalfWidth - 1.9f < lanes * Mathf.Min(3.4f, road.Data.width / (2f * lanes))) { noRoom++; continue; }
                float len = road.Path.Length;
                int k = 0;
                for (float s = 22f; s < len - 22f; s += Spacing, k++)
                {
                    if (++sinceYield >= YieldEvery) { sinceYield = 0; yield return null; }
                    var p = road.Path.PositionAt(s);
                    var t = road.Path.TangentAt(s);
                    var right = new Vector3(t.z, 0f, -t.x).normalized;
                    int hint = road.Path.SegmentAt(s);   // binary search (iteration 9: Project(window 0) scanned every segment)
                    if (road.StructureAt(hint) != StructureKind.None) continue;   // no parking on bridges or in tunnels
                    // iteration 9 (autopilot stuck on parked cars, R_BRIDGES): none within 40 m of a bridge or tunnel
                    // (raised approach ramps) and none on a grade steeper than 4 %
                    if (NearStructure(road, s, 40f)) continue;
                    float grade = Mathf.Abs(road.Path.PositionAt(Mathf.Min(len, s + 6f)).y - road.Path.PositionAt(Mathf.Max(0f, s - 6f)).y) / 12f;
                    if (grade > 0.04f) continue;
                    for (int side = -1; side <= 1; side += 2)
                    {
                        var rng = new System.Random(r * 7919 + k * 31 + side * 3);
                        if (rng.NextDouble() > Occupancy) continue;
                        // centre 0.95 m inside the kerb: a 1.9 m car then stays clear of an 11 m collector's 3.5 m lane
                        var pos = p + right * side * (road.HalfWidthAt(s) - 0.95f);   // RD3: the kerb here (kept stretches are narrower)
                        if (NearJunction(pos, right * side, t, r)) continue;
                        var dir = side > 0 ? t : -t;                        // right-hand traffic: parked with the flow
                        int idx = slots.Count;
                        slots.Add(new Slot { Pos = pos, Dir = new Vector3(dir.x, 0f, dir.z).normalized, Model = rng.Next(Prefabs.Length), Paint = Paints[rng.Next(Paints.Length)], Grade = grade });
                        long key = Key(Mathf.FloorToInt(pos.x / Cell), Mathf.FloorToInt(pos.z / Cell));
                        if (!grid.TryGetValue(key, out var list)) grid[key] = list = new List<int>();
                        list.Add(idx);
                    }
                }
            }
            built = true;
            Debug.Log($"[ParkedCars] {slots.Count} kerbside slots on {roads.Count} roads; {noRoom} parking roads skipped: no room beside the driving lanes");
        }

        static bool NearStructure(RoadPath road, float s, float reach)
        {
            for (float o = -reach; o <= reach; o += 10f)
            {
                float so = Mathf.Clamp(s + o, 0f, road.Path.Length);
                int h = road.Path.SegmentAt(so);
                if (road.StructureAt(h) != StructureKind.None) return true;
            }
            return false;
        }

        /// <summary>Another road close to the slot (sideways or along the kerb) means a junction or a driveway: skip.</summary>
        static bool NearJunction(Vector3 pos, Vector3 outward, Vector3 along, int road)
        {
            foreach (var probe in new[] { pos + outward * 4f, pos + along * 9f, pos - along * 9f })
                if (WorldData.NearestRoad(probe, 6f, out var hit) && hit.Road != road) return true;
            return false;
        }

        void Update()
        {
            long fc0 = VeyraCity.Core.FrameCost.Start();
            UpdateBody();
            VeyraCity.Core.FrameCost.Stop("ParkedCars", fc0);
        }

        void UpdateBody()
        {
            // iteration 10: build the slot tables right after the scene loads (behind the menu), on staggered frames,
            // instead of on the first frame of free roam
            // BUG-170: pump the build within a frame budget instead of doing it all on one frame.
            if (!built && Active && Time.frameCount > 3)
            {
                if (buildJob == null) buildJob = BuildSteps();
                if (!VeyraCity.Core.FrameBudget.Pump(buildJob)) buildJob = null;
            }
            if (!Active || Player == null) { if (live.Count > 0) ClearAll(); return; }
            timer -= Time.deltaTime;
            if (timer > 0f) return;
            timer = 0.12f;   // iteration 9: small batches often instead of everything every 0.4 s (streaming hitches)
            Vector3 focus = Player.transform.position;
            UpdateBubble(focus);
            // recycle far cars
            gone.Clear();
            foreach (var kv in live)
                if (kv.Value == null || (kv.Value.transform.position - focus).sqrMagnitude > DespawnRadius * DespawnRadius) gone.Add(kv.Key);
            foreach (int idx in gone) Recycle(idx);
            // candidate slots, nearest first
            want.Clear();
            int cx = Mathf.FloorToInt(focus.x / Cell), cz = Mathf.FloorToInt(focus.z / Cell);
            int reach = Mathf.CeilToInt(SpawnRadius / Cell);
            for (int x = cx - reach; x <= cx + reach; x++)
                for (int z = cz - reach; z <= cz + reach; z++)
                {
                    if (!grid.TryGetValue(Key(x, z), out var list)) continue;
                    foreach (int idx in list)
                    {
                        if (live.ContainsKey(idx)) continue;
                        var sl = slots[idx];
                        float d2 = (sl.Pos - focus).sqrMagnitude;
                        if (d2 > SpawnRadius * SpawnRadius) continue;
                        if (Mathf.Abs(sl.Pos.y - focus.y) > 25f) continue;
                        want.Add((d2, idx));
                    }
                }
            want.Sort((a, b) => a.d2.CompareTo(b.d2));
            // budget: up to 4 pooled reuses and 1 fresh instantiation per tick
            int reused = 0, created = 0;
            foreach (var (_, idx) in want)
            {
                if (live.Count >= MaxCars || reused >= 4) break;
                var sl = slots[idx];
                bool pooled = pools.TryGetValue(sl.Model, out var pool) && pool.Count > 0;
                if (!pooled && created >= 1) continue;
                live[idx] = Spawn(sl);
                if (pooled) reused++; else created++;
            }
        }

        [Tooltip("P5: a parked car within this distance of the driven car is a dynamic body held by its parking brake (a hit moves it, mass on both sides); undisturbed ones go back beyond DemoteRadius")]
        public float PromoteRadius = 26f, DemoteRadius = 38f;

        /// <summary>CB11: every new parked car, once set up (GameFlow gives it a VehicleHealth; AI cannot reference Gameplay).</summary>
        public Action<GameObject> CarCreated;

        /// <summary>Makes the parked cars around the driven car dynamic (parking brake on) and returns far cars that were not moved to kinematic.</summary>
        void UpdateBubble(Vector3 focus)
        {
            foreach (var kv in live)
            {
                var go = kv.Value;
                if (go == null) continue;
                var body = go.GetComponent<Rigidbody>();
                float d2 = (go.transform.position - focus).sqrMagnitude;
                if (body.isKinematic)
                {
                    if (d2 < PromoteRadius * PromoteRadius) { body.isKinematic = false; var rolling = go.GetComponent<RollingBody>(); if (rolling != null) rolling.Brake = 1f; }
                }
                else if (d2 > DemoteRadius * DemoteRadius)
                {
                    // back to a kinematic car only when it was not moved: still in its slot (within 15 cm, 3 degrees) and at rest
                    var sl = slots[kv.Key];
                    var flat = go.transform.position - sl.Pos; flat.y = 0f;
                    if (flat.sqrMagnitude < 0.15f * 0.15f && body.linearVelocity.sqrMagnitude < 0.01f && Vector3.Angle(go.transform.forward, sl.Dir) < 3f)
                    {
                        body.linearVelocity = Vector3.zero; body.angularVelocity = Vector3.zero; body.isKinematic = true;
                    }
                }
            }
        }

        readonly List<int> gone = new List<int>();
        readonly List<(float d2, int idx)> want = new List<(float, int)>();

        /// <summary>QA scenarios (P0): one parked car at an exact place (the caller destroys it; the system does not track it).</summary>
        public GameObject SpawnQa(Vector3 position, Vector3 forward)
        {
            var go = Spawn(new Slot { Pos = position, Dir = forward, Model = 0, Paint = new Color(0.55f, 0.1f, 0.1f) });
            // a test car is not in `live`, so the bubble never sees it: it is as the game would have it with a driven car in range (dynamic, parking brake on)
            go.GetComponent<Rigidbody>().isKinematic = false;
            return go;
        }

        GameObject Spawn(Slot sl)
        {
            if (!pools.TryGetValue(sl.Model, out var pool)) pools[sl.Model] = pool = new Stack<GameObject>();
            GameObject go;
            if (pool.Count > 0) go = pool.Pop();
            else
            {
                go = Instantiate(Prefabs[sl.Model], transform);
                if (go.GetComponentInChildren<Collider>() == null) { var box = go.AddComponent<BoxCollider>(); box.size = new Vector3(1.8f, 1.4f, 4.4f); box.center = new Vector3(0f, 0.9f, 0f); }   // P5: sits on its wheels
                foreach (var col in go.GetComponentsInChildren<Collider>(true)) col.gameObject.layer = VeyraCity.Core.VeyraLayers.Vehicle;   // P1: wheels see the road, not this car
                if (go.GetComponent<RollingBody>() == null) go.AddComponent<RollingBody>().Brake = 1f;   // P5: wheels and a parking brake for when it is dynamic
                if (go.GetComponent<TippedHull>() == null) go.AddComponent<TippedHull>();                  // T1: something to lie on when it rolls over
                var rb = go.GetComponent<Rigidbody>();
                if (rb == null) rb = go.AddComponent<Rigidbody>();
                rb.mass = 1350f;
                rb.interpolation = RigidbodyInterpolation.Interpolate;
                VeyraCity.VehiclePhysics.VehicleBodySettings.Active.ApplySolver(rb);   // P3: slow depenetration, more solver iterations
                go.AddComponent<ParkedCar>();
                CarCreated?.Invoke(go);
            }
            var body = go.GetComponent<Rigidbody>();
            if (!body.isKinematic) { body.linearVelocity = Vector3.zero; body.angularVelocity = Vector3.zero; }   // a kinematic body takes no velocity (it warned on every reuse)
            body.isKinematic = true;
            var rollingBody = go.GetComponent<RollingBody>();
            if (rollingBody != null) rollingBody.Brake = 1f;
            Vector3 p = sl.Pos;
            // S1: from 3 m above its own street, not 33 m: street slots under R1 / C1 put parked cars on the motorway deck
            float street = WorldData.GroundHeight(p + Vector3.up * 3f, p.y, VeyraCity.Core.VeyraLayers.WorldMask, 0f);
            if (Mathf.Abs(WorldData.GroundHeight(p + Vector3.up * 3f, p.y) - street) > 1.5f) VeyraCity.Core.FrameCost.Count("ParkedCars.underDeck");
            p.y = street + 0.02f;
            go.transform.SetPositionAndRotation(p, Quaternion.LookRotation(sl.Dir, Vector3.up));
            body.position = go.transform.position;
            body.rotation = go.transform.rotation;
            go.SetActive(true);
            Paint(go, sl.Paint);
            return go;
        }

        void Recycle(int idx)
        {
            if (!live.TryGetValue(idx, out var go)) return;
            live.Remove(idx);
            if (go == null) return;
            go.SetActive(false);
            if (!pools.TryGetValue(slots[idx].Model, out var pool)) pools[slots[idx].Model] = pool = new Stack<GameObject>();
            pool.Push(go);
        }

        void ClearAll()
        {
            foreach (int idx in new List<int>(live.Keys)) Recycle(idx);
        }

        // Created lazily: Unity forbids creating engine objects in a MonoBehaviour's static/field initialisers (BUG-091).
        static MaterialPropertyBlock block;

        /// <summary>Tints paint materials only (M_Paint_*, Traffic_Body*), per material slot.</summary>
        static void Paint(GameObject go, Color c)
        {
            block ??= new MaterialPropertyBlock();
            foreach (var r in go.GetComponentsInChildren<Renderer>())
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null || !(mats[i].name.StartsWith("M_Paint") || mats[i].name.StartsWith("Traffic_Body"))) continue;
                    block.Clear();
                    block.SetColor("_BaseColor", c);
                    r.SetPropertyBlock(block, i);
                }
            }
        }
    }
}
