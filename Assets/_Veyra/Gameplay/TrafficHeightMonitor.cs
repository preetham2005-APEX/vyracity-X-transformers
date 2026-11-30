using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using VeyraCity.AI;
using VeyraCity.Core;
using VeyraCity.VehiclePhysics;
using VeyraCity.World;

namespace VeyraCity.Gameplay
{
    /// <summary>
    /// QA (T1 / T1b): <c>-veyraTrafficHeightTest &lt;dir&gt;</c>, usually with <c>-autotest 0 -route R_STREETS -veyraAutotestTraffic</c>.
    /// Every 0.5 s, per traffic car: kinematic / dynamic, distance to the player, and the gap from its origin (its wheels' ground) to the
    /// world surface under it (BUG-191: far cars floated up to 3.5 m or sank); every promotion's vertical drop over the next 1.5 s; every
    /// crash with its road and station (BUG-190: A1 s 1560-1640). Every 1 s the street-life counts (T1b): live traffic, traffic within
    /// 150 m, oncoming cars passing the player, live parked cars, parked cars within 100 m. Writes traffic_height.csv, promotions.csv,
    /// crashes.csv, street_life.csv and summary.txt into the folder (flushed every second).
    /// </summary>
    public sealed class TrafficHeightMonitor : MonoBehaviour
    {
        public TrafficSystem Traffic;
        public ParkedCars Parked;
        public System.Func<VehicleController> Player;
        public string Dir;

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly RaycastHit[] hits = new RaycastHit[12];
        StreamWriter heights, life, promos, crashes;
        float nextHeight, nextLife, t0;
        readonly Dictionary<TrafficCar, bool> wasDynamic = new Dictionary<TrafficCar, bool>();
        readonly Dictionary<TrafficCar, bool> wasCrashed = new Dictionary<TrafficCar, bool>();
        readonly Dictionary<TrafficCar, float> along = new Dictionary<TrafficCar, float>();
        /// <summary>Promotions being watched: the gap to the surface at promotion, the smallest since, the last position (a jump = respawn).</summary>
        readonly List<(TrafficCar car, float t, float gap0, float minGap, Vector3 last)> drops = new List<(TrafficCar, float, float, float, Vector3)>();
        // summary
        readonly int[] bandSamples = new int[4], bandBad = new int[4];
        readonly float[] bandWorst = new float[4];
        int noGround, promotions, badDrops, crashCount, crashA1;
        float worstDrop;
        long lifeSamples; double sumLive, sum150, sumParked, sumParked100; int oncoming;
        // T4: every parked car once, its inner side against its road's edge line
        readonly HashSet<GameObject> parkedChecked = new HashSet<GameObject>();
        StreamWriter parkedLog;
        int parkedWidened, parkedInside, parkedOther;
        float parkedWorst;

        void Start()
        {
            Directory.CreateDirectory(Dir);
            heights = new StreamWriter(Path.Combine(Dir, "traffic_height.csv")) { AutoFlush = false };
            heights.WriteLine("t,car,state,dist_m,gap_m,x,y,z,road,s,model,follower_on,ground_on");
            life = new StreamWriter(Path.Combine(Dir, "street_life.csv"));
            life.WriteLine("t,live_traffic,traffic_150m,oncoming_total,live_parked,parked_100m,frame_ms");
            promos = new StreamWriter(Path.Combine(Dir, "promotions.csv"));
            promos.WriteLine("t,car,gap_at_promotion,smallest_gap_after,drop_m,settled_gap_m,model,x,z");
            crashes = new StreamWriter(Path.Combine(Dir, "crashes.csv"));
            crashes.WriteLine("t,car,x,y,z,road,s,reason");
            parkedLog = new StreamWriter(Path.Combine(Dir, "parked_edge.csv"));
            parkedLog.WriteLine("t,road,s,lateral_m,inner_side_m,edge_line_m,margin_m,widened,x,z");
            t0 = Time.time;
            Debug.Log($"[TrafficHeight] logging to {Dir}");
        }

        static int Band(float d) => d < 30f ? 0 : d < 100f ? 1 : d < 200f ? 2 : 3;
        static readonly string[] BandName = { "< 30 m", "30-100 m", "100-200 m", ">= 200 m" };

        void Update()
        {
            var player = Player != null ? Player() : null;
            if (Traffic == null || player == null) return;
            float t = Time.time - t0;
            Vector3 pp = player.transform.position, pf = player.transform.forward;
            var cars = Traffic.Cars;
            for (int i = 0; i < cars.Count; i++)
            {
                var c = cars[i];
                if (c == null) continue;
                bool dyn = c.Dynamic && !c.Crashed;
                wasDynamic.TryGetValue(c, out bool wasDyn);
                if (dyn && !wasDyn && Ground(c.transform.position, out float g0)) { float gp = c.transform.position.y - g0; drops.Add((c, t, gp, gp, c.transform.position)); }
                wasDynamic[c] = dyn;
                wasCrashed.TryGetValue(c, out bool wasCr);
                if (c.Crashed && !wasCr) LogCrash(c, t);
                wasCrashed[c] = c.Crashed;
                // an oncoming pass: a car driving against the player crosses from ahead of it to behind it, within 20 m sideways
                Vector3 d = c.Pos - pp;
                float a = Vector3.Dot(d, pf), lat = Mathf.Abs(Vector3.Dot(d, new Vector3(pf.z, 0f, -pf.x)));
                if (along.TryGetValue(c, out float prev) && prev > 0f && a <= 0f && lat < 20f && Vector3.Dot(c.Forward, pf) < -0.5f) oncoming++;
                along[c] = a;
            }
            for (int i = drops.Count - 1; i >= 0; i--)
            {
                var (car, ts, gap0, minGap, last) = drops[i];
                var cp = car != null ? car.transform.position : Vector3.zero;
                // recycled and spawned elsewhere, or back to a lane follower: not a promotion's fall any more
                if (car == null || !car.isActiveAndEnabled || !car.Dynamic || new Vector2(cp.x - last.x, cp.z - last.z).sqrMagnitude > 25f) { drops.RemoveAt(i); continue; }
                float settled = Ground(cp, out float gy) ? cp.y - gy : float.NaN;
                if (!float.IsNaN(settled)) minGap = Mathf.Min(minGap, settled);
                if (t - ts < 1.5f && !car.Crashed) { drops[i] = (car, ts, gap0, minGap, cp); continue; }
                float drop = gap0 - minGap;   // how far it fell towards the surface under it (a downhill road is no fall)
                promotions++;
                worstDrop = Mathf.Max(worstDrop, drop);
                if (drop > 0.05f) badDrops++;
                promos.WriteLine($"{ts.ToString("0.0", Inv)},{car.Id},{gap0.ToString("0.000", Inv)},{minGap.ToString("0.000", Inv)},{drop.ToString("0.000", Inv)},{settled.ToString("0.000", Inv)},{car.name},{cp.x.ToString("0", Inv)},{cp.z.ToString("0", Inv)}");
                drops.RemoveAt(i);
            }
            if (t >= nextHeight)
            {
                nextHeight = t + 0.5f;
                foreach (var c in cars)
                {
                    if (c == null || c.Crashed) continue;
                    Vector3 p = c.Dynamic ? c.transform.position : c.Pos;
                    float dist = Vector3.Distance(p, pp);
                    if (!Ground(p, out float g)) { noGround++; continue; }
                    float gap = p.y - g;
                    string where = "";
                    if (Mathf.Abs(gap) > 0.05f)   // the outliers carry where they are and what the follower and this probe stood on
                    {
                        string rd = "", st = "";
                        if (WorldData.NearestRoad(p, 30f, out var rh)) { rd = WorldData.Roads[rh.Road].Data.id; st = rh.S.ToString("0", Inv); }
                        where = $",{p.x.ToString("0.0", Inv)},{p.y.ToString("0.00", Inv)},{p.z.ToString("0.0", Inv)},{rd},{st},{c.name},{Name(c.GroundCollider)},{Name(groundHit)}";
                    }
                    int b = Band(dist);
                    bandSamples[b]++;
                    bandWorst[b] = Mathf.Max(bandWorst[b], Mathf.Abs(gap));
                    if (Mathf.Abs(gap) > 0.05f) bandBad[b]++;
                    heights.WriteLine($"{t.ToString("0.0", Inv)},{c.Id},{(c.Dynamic ? "D" : c.Turning ? "KT" : "K")},{dist.ToString("0", Inv)},{gap.ToString("0.000", Inv)}{where}");
                }
            }
            if (t >= nextLife)
            {
                nextLife = t + 1f;
                int n150 = 0, park = 0, park100 = 0;
                foreach (var c in cars) if (c != null && (c.Pos - pp).sqrMagnitude < 150f * 150f) n150++;
                if (Parked != null)
                    foreach (var go in Parked.Live)
                    {
                        if (go == null) continue;
                        park++;
                        if ((go.transform.position - pp).sqrMagnitude < 100f * 100f) park100++;
                        if (parkedChecked.Add(go)) CheckParked(go, t);
                    }
                lifeSamples++; sumLive += cars.Count; sum150 += n150; sumParked += park; sumParked100 += park100;
                life.WriteLine($"{t.ToString("0", Inv)},{cars.Count},{n150},{oncoming},{park},{park100},{(Time.unscaledDeltaTime * 1000f).ToString("0.0", Inv)}");
                heights.Flush(); life.Flush(); promos.Flush(); crashes.Flush(); parkedLog.Flush();
                WriteSummary(t);
            }
        }

        Collider groundHit;

        static string Name(Collider c)
        {
            if (c == null) return "";
            var t = c.transform;
            return (t.parent != null ? t.parent.name + "/" : "") + t.name;
        }

        /// <summary>The world surface under p: the hit nearest p's height within 2 m above to 4 m below.</summary>
        bool Ground(Vector3 p, out float y)
        {
            y = 0f;
            groundHit = null;
            int n = Physics.RaycastNonAlloc(p + Vector3.up * 2f, Vector3.down, hits, 6f, VeyraLayers.WorldMask, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            for (int i = 0; i < n; i++) { float d = Mathf.Abs(hits[i].point.y - p.y); if (d < best) { best = d; y = hits[i].point.y; groundHit = hits[i].collider; } }
            return best < float.MaxValue;
        }

        /// <summary>
        /// T4: a parked car's inner side (a 1.9 m car, as <see cref="ParkedCars"/> places it) against the edge line RoadRenderBuilder
        /// paints: just outside the outer travel lane on a widened undivided road, 0.35 m inside the kerb on the others (0.15 m wide).
        /// </summary>
        void CheckParked(GameObject go, float t)
        {
            var p = go.transform.position;
            if (!WorldData.NearestRoad(p, 15f, out var rh)) return;
            var road = WorldData.Roads[rh.Road];
            float hw = road.HalfWidthAt(rh.S), inner = rh.Distance - 0.95f;
            bool widened = road.Widened && !road.Divided;
            float travel = widened ? Mathf.Max(1, road.Data.lanes) * road.LaneWidth : 0f;
            float edge = (widened && hw - travel >= 1f ? travel + 0.1f : hw - 0.35f) + 0.075f;   // the line's outer side
            float margin = inner - edge;
            if (widened) { parkedWidened++; if (margin < 0f) { parkedInside++; parkedWorst = Mathf.Min(parkedWorst, margin); } }
            else parkedOther++;
            parkedLog.WriteLine($"{t.ToString("0", Inv)},{road.Data.id},{rh.S.ToString("0", Inv)},{rh.Distance.ToString("0.00", Inv)},{inner.ToString("0.00", Inv)}," +
                                $"{edge.ToString("0.00", Inv)},{margin.ToString("0.00", Inv)},{(widened ? 1 : 0)},{p.x.ToString("0", Inv)},{p.z.ToString("0", Inv)}");
        }

        void LogCrash(TrafficCar c, float t)
        {
            crashCount++;
            var p = c.transform.position;
            string road = "", s = "";
            if (WorldData.NearestRoad(p, 20f, out var hit))
            {
                road = WorldData.Roads[hit.Road].Data.id;
                s = hit.S.ToString("0", Inv);
                if (road == "A1" && hit.S >= 1560f && hit.S <= 1640f) crashA1++;
            }
            crashes.WriteLine($"{t.ToString("0.0", Inv)},{c.Id},{p.x.ToString("0.0", Inv)},{p.y.ToString("0.00", Inv)},{p.z.ToString("0.0", Inv)},{road},{s},\"{c.CrashReason}\"");
        }

        void WriteSummary(float t)
        {
            var sb = new StringBuilder($"Traffic height + street life, {t:0} s\n");
            if (Traffic != null)
                sb.AppendLine($"settings in use: traffic {Traffic.MaxCars} x {Traffic.Density:0.00}, own-road share {Traffic.OwnRoadShare:0.00}, spacing {Traffic.MinSpacing:0} / {Traffic.OwnRoadSpacing:0} m" +
                              (Parked != null ? $"; parked occupancy {Parked.Occupancy:0.00}, max {Parked.MaxCars}" : ""));
            bool pass = true;
            for (int b = 0; b < 4; b++)
            {
                sb.AppendLine($"gap {BandName[b],-10} samples {bandSamples[b],6}  worst |gap| {bandWorst[b]:0.000} m  over 0.05 m {bandBad[b]}");
                pass &= bandBad[b] == 0;
            }
            sb.AppendLine($"no surface under the car (outside loaded cells or between surfaces on a junction curve): {noGround}");
            sb.AppendLine($"promotions {promotions}, worst drop {worstDrop:0.000} m, drops over 0.05 m {badDrops}");
            sb.AppendLine($"traffic crashes {crashCount}, of them on A1 s 1560-1640: {crashA1}");
            pass &= badDrops == 0 && crashA1 == 0;
            sb.AppendLine($"parked cars (T4): {parkedWidened} on widened roads, {parkedInside} with the inner side over the edge line (worst {parkedWorst:0.00} m); " +
                          $"{parkedOther} on roads not widened yet (their edge line is at the kerb)");
            pass &= parkedInside == 0;
            float minutes = Mathf.Max(1f / 60f, t / 60f);
            if (lifeSamples > 0)
                sb.AppendLine($"street life (averages over {lifeSamples} s): live traffic {sumLive / lifeSamples:0.0}, traffic within 150 m {sum150 / lifeSamples:0.0}, " +
                              $"oncoming passes {oncoming / minutes:0.0} per minute ({oncoming}), live parked {sumParked / lifeSamples:0.0}, parked within 100 m {sumParked100 / lifeSamples:0.0}");
            sb.AppendLine(pass ? "RESULT: PASS" : "RESULT: FAIL");
            File.WriteAllText(Path.Combine(Dir, "summary.txt"), sb.ToString());
        }

        void OnDestroy()
        {
            if (heights == null) return;
            WriteSummary(Time.time - t0);
            heights.Dispose(); life.Dispose(); promos.Dispose(); crashes.Dispose(); parkedLog.Dispose();
            heights = null;
        }
    }
}
