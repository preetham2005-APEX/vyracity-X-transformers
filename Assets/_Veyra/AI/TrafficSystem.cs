using System;
using System.Collections.Generic;
using UnityEngine;
using VeyraCity.Nitro;
using VeyraCity.VehiclePhysics;
using VeyraCity.World;

namespace VeyraCity.AI
{
    /// <summary>
    /// Ambient traffic around the player on the real road network. Cars drive in lane (right-hand traffic)
    /// on kinematic bodies, follow the car ahead, and become free physics objects when hit. Near misses
    /// (passing within ~3 m at speed without contact) are reported to the player's nitro.
    /// </summary>
    public sealed class TrafficSystem : MonoBehaviour
    {
        public int MaxCars = 64;
        [Range(0f, 2f)] public float Density = 1f;
        [Tooltip("Spawns closer than 220 m are only allowed outside the camera view (see TrySpawn)")]
        public float SpawnMin = 55f, SpawnMax = 300f, DespawnDistance = 380f;
        [Tooltip("T1b: share of spawn attempts on the player's own road; no spawn closer than MinSpacing (OwnRoadSpacing on that road) to another car")]
        [Range(0f, 1f)] public float OwnRoadShare = 0.5f;
        public float MinSpacing = 22f, OwnRoadSpacing = 22f;
        public GameObject[] CarPrefabs = Array.Empty<GameObject>();
        public VehicleController PlayerCar;
        /// <summary>BUG-258: other driven cars traffic yields to like the player (the combat director adds its hostiles on spawn and removes them on despawn).</summary>
        public readonly List<VehicleController> YieldTo = new List<VehicleController>();
        public NitroSystem PlayerNitro;
        public bool Active = true;
        public event Action NearMiss;

        static readonly HashSet<string> TrafficClasses = new HashSet<string> { "MW", "EX", "HW", "AR", "CO", "SV", "RU", "MT" };
        readonly List<TrafficCar> cars = new List<TrafficCar>();
        public IReadOnlyList<TrafficCar> Cars => cars;
        TrafficSpray spray;
        readonly Stack<TrafficCar> pool = new Stack<TrafficCar>();
        float spawnTimer;
        static int nextId;
        static readonly Color[] Paints =
        {
            new Color(0.75f, 0.75f, 0.78f), new Color(0.08f, 0.08f, 0.09f), new Color(0.9f, 0.9f, 0.92f), new Color(0.45f, 0.06f, 0.06f),
            new Color(0.10f, 0.18f, 0.38f), new Color(0.32f, 0.34f, 0.36f), new Color(0.55f, 0.48f, 0.36f), new Color(0.12f, 0.28f, 0.22f),
        };

        public int Count => cars.Count;

        public void Clear()
        {
            foreach (var c in cars) Recycle(c, false);
            cars.Clear();
        }

        void Update()
        {
            long fc0 = VeyraCity.Core.FrameCost.Start();
            UpdateBody();
            VeyraCity.Core.FrameCost.Stop("Traffic", fc0);
        }

        void UpdateBody()
        {
            if (!Active || PlayerCar == null)
            {
                if (cars.Count > 0) Clear();
                return;
            }
            Vector3 focus = PlayerCar.transform.position;
            for (int i = cars.Count - 1; i >= 0; i--)
            {
                var c = cars[i];
                bool far = (c.transform.position - focus).sqrMagnitude > DespawnDistance * DespawnDistance;
                if (far || c.Expired)
                {
                    Recycle(c, true);
                    cars.RemoveAt(i);
                }
            }
            if (spray == null) { spray = gameObject.AddComponent<TrafficSpray>(); spray.Traffic = this; }   // rain spray behind traffic
            lightTimer -= Time.deltaTime;
            if (lightTimer <= 0f) { lightTimer = 0.3f; BudgetLights(focus); }
            spawnTimer -= Time.deltaTime;
            int target = Mathf.RoundToInt(MaxCars * Density);
            if (spawnTimer <= 0f && cars.Count < target)
            {
                spawnTimer = 0.12f;
                TrySpawn(focus);
            }
        }

        [Tooltip("At night the nearest few traffic cars get real headlight/tail lights (pools on the road, GTA-style); the rest keep glows")]
        public int RealLightBudget = 6;
        public float RealLightRadius = 130f;
        float lightTimer;
        readonly List<(float d, CarLampFX l)> lightCandidates = new List<(float, CarLampFX)>();

        void BudgetLights(Vector3 focus)
        {
            float night = WorldEnvironment.Instance != null ? WorldEnvironment.Instance.NightFactor : 0f;
            lightCandidates.Clear();
            foreach (var c in cars)
            {
                if (c == null || !c.TryGetComponent<CarLampFX>(out var l) || !l.HasLamps) continue;
                l.RealLightsOn = false;
                float d = (c.transform.position - focus).sqrMagnitude;
                if (night > 0.05f && d < RealLightRadius * RealLightRadius) lightCandidates.Add((d, l));
            }
            lightCandidates.Sort((a, b) => a.d.CompareTo(b.d));
            for (int i = 0; i < lightCandidates.Count && i < RealLightBudget; i++)
            {
                var l = lightCandidates[i].l;
                if (!l.HasRealLights) l.AddRealLights();
                l.RealLightsOn = true;
            }
        }

        void FixedUpdate()
        {
            long fc0 = VeyraCity.Core.FrameCost.Start();
            FixedUpdateBody();
            VeyraCity.Core.FrameCost.Stop("TrafficPhysics", fc0);
        }

        void FixedUpdateBody()
        {
            if (!Active) return;
            float dt = Time.fixedDeltaTime;
            foreach (var c in cars) c.Step(dt, cars, PlayerCar, YieldTo);
            DetectNearMisses();
            UpdateBubble(dt);
        }

        [Tooltip("P5: traffic within this distance of the driven car is a dynamic body (a hit has mass on both sides); back to kinematic beyond DemoteRadius")]
        public float PromoteRadius = 28f, DemoteRadius = 40f;
        float bubbleTimer;

        /// <summary>
        /// P5: a car still in its lane (not crashed) within 8 m of <paramref name="at"/> was touched in the last 0.5 s: a driver there is
        /// held up by traffic (a queue, a car waiting to turn), not stuck (<c>StuckRecovery.HeldInTraffic</c>).
        /// </summary>
        public bool TouchingInLane(Vector3 at)
        {
            foreach (var c in cars)
                if (!c.Crashed && c.TimeSinceContact < 0.5f && (c.transform.position - at).sqrMagnitude < 64f) return true;
            return false;
        }

        /// <summary>Promotes the cars around the driven car to dynamic bodies and returns far, undisturbed ones to kinematic lane followers (hysteresis between the radii).</summary>
        void UpdateBubble(float dt)
        {
            bubbleTimer -= dt;
            if (bubbleTimer > 0f || PlayerCar == null) return;
            bubbleTimer = 0.2f;
            Vector3 focus = PlayerCar.transform.position;
            foreach (var c in cars)
            {
                if (c.Crashed) continue;
                float d2 = (c.transform.position - focus).sqrMagnitude;
                if (!c.Dynamic) { if (d2 < PromoteRadius * PromoteRadius) c.Promote(); }
                else if (d2 > DemoteRadius * DemoteRadius && c.TimeSinceContact > 3f) c.Demote();
            }
        }

        void DetectNearMisses()
        {
            if (PlayerCar == null || PlayerNitro == null) return;
            var pt = PlayerCar.transform;
            float pv = PlayerCar.State.Speed;
            if (pv < 60f / 3.6f) return;
            foreach (var c in cars)
            {
                if (c.Crashed) continue;
                var local = pt.InverseTransformPoint(c.transform.position);
                float side = Mathf.Abs(local.x);
                if (local.z > -8f && local.z < 8f && side < 3.4f && side > 1.2f && c.TimeSinceContact > 1f)
                {
                    if (!c.NearArmed) c.NearArmed = true;
                }
                if (c.NearArmed && local.z < -6f)
                {
                    c.NearArmed = false;
                    if (c.TimeSinceContact > 1f)
                    {
                        PlayerNitro.ReportNearMiss(c.Id);
                        NearMiss?.Invoke();
                    }
                }
                if (local.z > 12f || side > 6f) c.NearArmed = false;
            }
        }

        void TrySpawn(Vector3 focus)
        {
            // Iteration 2: some attempts (OwnRoadShare; half before T1b) go onto the player's own road, ahead or behind, so the street
            // you are driving on has traffic (uniform spawning spread cars over side streets); T1b: fewer, and further apart there
            bool onOwnRoad = WorldData.NearestRoad(focus, 30f, out var own);
            for (int attempt = 0; attempt < 6; attempt++)
            {
                Vector3 probe;
                bool ownAttempt = onOwnRoad && UnityEngine.Random.value < OwnRoadShare;
                if (ownAttempt)
                {
                    float ds = UnityEngine.Random.Range(90f, 260f) * (UnityEngine.Random.value < 0.6f ? 1f : -1f);
                    probe = own.RoadPath.Path.PositionAt(own.S + ds);
                }
                else
                {
                    float ang = UnityEngine.Random.value * Mathf.PI * 2f;
                    float r = UnityEngine.Random.Range(SpawnMin, SpawnMax);
                    probe = focus + new Vector3(Mathf.Cos(ang) * r, 0f, Mathf.Sin(ang) * r);
                }
                if (!WorldData.NearestRoad(probe, 60f, out var hit)) continue;
                var road = hit.RoadPath;
                if (!TrafficClasses.Contains(road.Data.cls)) continue;
                if (Mathf.Abs(hit.Point.y - focus.y) > 60f) continue;
                if (road.StructureAt(hit.Segment) == StructureKind.Tunnel) continue;
                var cam = Camera.main;
                if (cam != null)
                {
                    var vp = cam.WorldToViewportPoint(hit.Point);
                    // in view: only far enough away that the haze softens the pop-in
                    if (vp.z > 0f && vp.x > -0.1f && vp.x < 1.1f && vp.y > -0.1f && vp.y < 1.1f && vp.z < 140f) continue;
                }
                bool crowded = false;
                float spacing = ownAttempt || (onOwnRoad && hit.Road == own.Road) ? OwnRoadSpacing : MinSpacing;
                foreach (var c in cars)
                    if ((c.transform.position - hit.Point).sqrMagnitude < spacing * spacing) { crowded = true; break; }
                if (crowded) continue;

                int dir = UnityEngine.Random.value < 0.5f ? 1 : -1;
                int lanes = Mathf.Max(1, road.Data.lanes);
                int lane = UnityEngine.Random.Range(0, lanes);
                float offset = road.LaneOffset(lane);
                var car = pool.Count > 0 ? pool.Pop() : CreateCar();
                car.gameObject.SetActive(true);
                float speed = road.Data.speedKmh / 3.6f * UnityEngine.Random.Range(0.85f, 1.05f);
                car.Begin(road, hit.S, dir, offset, speed, Paints[UnityEngine.Random.Range(0, Paints.Length)]);
                cars.Add(car);
                return;
            }
        }

        /// <summary>QA scenarios (P0): one traffic car at an exact place on a road, instead of the random spawner (set <see cref="Density"/> to 0).</summary>
        public TrafficCar SpawnQa(RoadPath road, float s, int direction, float laneOffset, float speed, int model = 0)
        {
            var car = CreateCar(model);   // a fresh car of that model (index into CarPrefabs, wrapped), never a pooled one: QA runs must repeat
            car.gameObject.SetActive(true);
            car.Begin(road, s, direction, laneOffset, speed, Paints[0]);
            cars.Add(car);
            return car;
        }

        TrafficCar CreateCar(int model = -1)
        {
            GameObject go;
            if (CarPrefabs != null && CarPrefabs.Length > 0)
            {
                go = Instantiate(CarPrefabs[model >= 0 ? model % CarPrefabs.Length : UnityEngine.Random.Range(0, CarPrefabs.Length)], transform);
                if (go.GetComponentInChildren<Collider>() == null) { var box = go.AddComponent<BoxCollider>(); box.size = new Vector3(1.8f, 1.4f, 4.4f); box.center = new Vector3(0f, 0.9f, 0f); }   // P5: sits on its wheels (the box was centred on the origin, half in the road)
            }
            else go = ProceduralCar.Build(transform, UnityEngine.Random.Range(0, 3));
            foreach (var col in go.GetComponentsInChildren<Collider>(true)) col.gameObject.layer = VeyraCity.Core.VeyraLayers.Vehicle;   // P1: wheels see the road, not this car
            var rb = go.GetComponent<Rigidbody>();
            if (rb == null) rb = go.AddComponent<Rigidbody>();
            rb.mass = 1350f;
            rb.isKinematic = true;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            VehicleBodySettings.Active.ApplySolver(rb);   // P3: slow depenetration, more solver iterations
            if (go.GetComponent<RollingBody>() == null) go.AddComponent<RollingBody>();   // P5: wheels for when it is dynamic or crashed
            if (go.GetComponent<TippedHull>() == null) go.AddComponent<TippedHull>();     // T1: something to lie on when it rolls over
            var tc = go.GetComponent<TrafficCar>();
            if (tc == null) tc = go.AddComponent<TrafficCar>();
            tc.Id = ++nextId;
            // Head/tail lamp glow at night; stopped or crawling cars show brake lights (GTA-style freeway light streams).
            var lamps = go.GetComponent<CarLampFX>();
            if (lamps == null)
            {
                lamps = go.AddComponent<CarLampFX>();
                var car = tc;
                lamps.Bind(() => car.Speed, () => car.Braking || car.Speed < 3f ? 1f : 0f, false);
            }
            CarCreated?.Invoke(go);
            return tc;
        }

        /// <summary>CB11: every new traffic car, once set up (GameFlow gives it a VehicleHealth; AI cannot reference Gameplay).</summary>
        public Action<GameObject> CarCreated;

        void Recycle(TrafficCar c, bool pooled)
        {
            if (c == null) return;
            c.gameObject.SetActive(false);
            if (pooled) pool.Push(c); else Destroy(c.gameObject);
        }
    }
}
