using System.Collections.Generic;
using UnityEngine;
using VeyraCity.VehiclePhysics;
using VeyraCity.World;

namespace VeyraCity.AI
{
    /// <summary>One traffic car: lane following on a road polyline until hit, then free physics.</summary>
    public sealed class TrafficCar : MonoBehaviour
    {
        RoadPath road;
        float s;
        int dir;
        float offset;
        float cruise;
        float speed;
        Rigidbody rb;
        float crashedTime;
        MaterialPropertyBlock mpb;
        Renderer[] paintRenderers;
        int[] paintSlots;
        int roadIndex = -1;
        // junction turn (iteration 7): a Bezier from the end of this road onto a connected one, instead of vanishing
        bool turning;
        Vector3 tP0, tP1, tP2, tP3;
        float tU, tLen, turnSpeed;
        RoadPath nextRoad;
        int nextRoadIndex, nextDir;
        float nextS;
        static readonly List<WorldData.RoadHit> roadHits = new List<WorldData.RoadHit>();

        RollingBody rolling;
        bool dynamic;
        int projHint;
        /// <summary>T1 (BUG-191): the surface under the lane point, every step, lane and junction curve alike.</summary>
        readonly GroundFollower ground = new GroundFollower();
        /// <summary>The junction curve's reference height runs from the lane polyline at its start to the next road's at its end.</summary>
        float turnRef0, turnRef3;
        /// <summary>The car's height above its ground (QA: <c>-veyraTrafficHeightTest</c>); the surface offset from the polyline.</summary>
        public float GroundOffset => ground.Offset;
        public Collider GroundCollider => ground.Last;

        /// <summary>P5: the body is dynamic and driven by a velocity-tracking servo along its lane (inside the bubble around a driven car), so a hit has mass on both sides.</summary>
        public bool Dynamic => dynamic;
        /// <summary>On a junction curve between two roads.</summary>
        public bool Turning => turning;
        /// <summary>
        /// QA only (the junction shunt's before/after numbers): false brings back the first P5 draft, in which a car within 20 m of a
        /// road end or on a junction curve stayed kinematic (an infinite mass again) even inside the bubble.
        /// </summary>
        public static bool DynamicJunctions = true;
        public bool Crashed { get; private set; }
        public bool Expired { get; private set; }
        /// <summary>CB 3.3: weapon hits taken since this car last began, and whether they wrecked it.</summary>
        public int Hits { get; private set; }
        public bool Wrecked { get; private set; }
        public bool NearArmed;
        public int Id;
        public float TimeSinceContact { get; private set; } = 99f;
        public Vector3 Forward { get; private set; }
        public float Speed => Crashed ? 0f : speed;
        /// <summary>Where this car was last placed (cached: the car-following loop reads it 64x per car per step; iteration 11).</summary>
        public Vector3 Pos { get; private set; }
        /// <summary>Slowing down (signal, queue, turn): drives the brake lamps (iteration 7).</summary>
        public bool Braking { get; private set; }

        public void Begin(RoadPath r, float startS, int direction, float laneOffset, float cruiseSpeed, Color paint)
        {
            rb = GetComponent<Rigidbody>();
            road = r;
            roadIndex = IndexOf(r);
            turning = false;
            planned = false;
            s = startS;
            dir = direction;
            offset = laneOffset;
            cruise = cruiseSpeed;
            speed = cruiseSpeed;
            Crashed = false;
            CrashReason = null;
            Expired = false;
            Hits = 0;
            Wrecked = false;
            flinch = flinchTotal = swerveTarget = swerveNow = 0f;
            NearArmed = false;
            TimeSinceContact = 99f;
            if (!rb.isKinematic) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            rb.isKinematic = true;
            dynamic = false;
            ground.Reset();
            if (rolling == null) rolling = GetComponent<RollingBody>();
            if (rolling != null) { rolling.Brake = 0f; rolling.Steer = 0f; }
            hasPos = false;
            Place(0f, out var pos, out var rot);
            rb.position = pos;
            rb.rotation = rot;
            transform.SetPositionAndRotation(pos, rot);
            Pos = pos;
            if (paintRenderers == null)
            {
                // Tint only paint materials (M_Paint_*, Traffic_Body*), per material slot: glass, chrome, lights,
                // tyres and textured liveries (taxi, police) keep their own colours.
                var list = new List<Renderer>();
                var slots = new List<int>();
                foreach (var rend in GetComponentsInChildren<Renderer>())
                {
                    var mats = rend.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++)
                        if (mats[i] != null && (mats[i].name.StartsWith("M_Paint") || mats[i].name.StartsWith("Traffic_Body"))) { list.Add(rend); slots.Add(i); }
                }
                paintRenderers = list.ToArray();
                paintSlots = slots.ToArray();
                mpb = new MaterialPropertyBlock();
            }
            mpb.SetColor("_BaseColor", paint);
            for (int i = 0; i < paintRenderers.Length; i++) paintRenderers[i].SetPropertyBlock(mpb, paintSlots[i]);
        }

        /// <summary>The lane point at s, standing on the surface under it (<see cref="GroundFollower"/>), pitched along the way it moves.</summary>
        void Place(float dt, out Vector3 pos, out Quaternion rot)
        {
            var path = road.Path;
            var p = path.PositionAt(s);
            var t = path.TangentAt(s) * dir;
            var right = new Vector3(t.z, 0f, -t.x).normalized;
            pos = p + right * Lane;
            pos.y = ground.Height(pos, p.y, dt, road.Data.id);
            Forward = Pitched(t, pos);
            rot = Quaternion.LookRotation(Forward, Vector3.up);
        }

        bool hasPos;

        /// <summary>
        /// Travel direction along <paramref name="dirAlong"/> (its horizontal part), climbing as the car's own height changed since its last
        /// position (the surface, not the raw polyline, sets the pitch on an eased ramp); the polyline's slope after a jump or at a start.
        /// </summary>
        Vector3 Pitched(Vector3 dirAlong, Vector3 pos)
        {
            var flat = new Vector3(dirAlong.x, 0f, dirAlong.z);
            float h = flat.magnitude;
            if (h < 1e-4f) return Forward;
            flat /= h;
            float slope = dirAlong.y / h;
            if (hasPos)
            {
                Vector3 d = pos - Pos;
                float moved = new Vector2(d.x, d.z).magnitude;
                if (moved > 0.02f && moved < 3f) slope = d.y / moved;
            }
            hasPos = true;
            return new Vector3(flat.x, slope, flat.z).normalized;
        }

        /// <summary>Car following for a driven car <paramref name="v"/> (the player or a hostile): shortens <paramref name="gap"/> when it is
        /// ahead in our lane or merging into it.</summary>
        void YieldFor(VehicleController v, Vector3 me, ref float gap)
        {
            var vel = v.Body != null ? v.Body.linearVelocity : Vector3.zero;
            var d = v.transform.position - me;
            var rightV = new Vector3(Forward.z, 0f, -Forward.x);
            float along = Vector3.Dot(d, Forward);
            float lateral = Vector3.Dot(d, rightV);
            // P5: also yield to a driven car beside us that is merging into our lane (its sideways speed brings it closer to the
            // lane within a second), not only to one straight ahead
            float latPredicted = lateral + Vector3.Dot(vel, rightV);
            bool inLane = Mathf.Abs(lateral) < 2.2f && along > 0f;
            // merging: alongside or ahead of us (a car behind us needs no braking from us, and two cars each waiting for the other
            // deadlock) and really closing on the lane (more than 0.8 m/s sideways): we ease off to about 5 m/s, we do not stop
            bool merging = along > -1f && along < 25f && Mathf.Abs(latPredicted) < 2.2f && Mathf.Abs(lateral) < 5f
                           && Mathf.Abs(latPredicted) < Mathf.Abs(lateral) - 0.8f;
            if (along < gap && inLane) gap = along;
            else if (merging) gap = Mathf.Min(gap, Mathf.Max(along, 0f) + 16f);
        }

        public void Step(float dt, List<TrafficCar> all, VehicleController player, List<VehicleController> yieldTo = null)
        {
            TimeSinceContact += dt;
            if (Crashed)
            {
                crashedTime += dt;
                if (crashedTime > 10f) Expired = true;
                return;
            }
            // Car following: slow for anything ahead in our lane.
            float gap = 60f;
            var me = Crashed ? transform.position : Pos;
            foreach (var o in all)
            {
                if (o == this) continue;
                var d = (o.Crashed ? o.transform.position : o.Pos) - me;
                float along = Vector3.Dot(d, Forward);
                if (along <= 0f || along > gap) continue;
                float lateral = Vector3.Dot(d, new Vector3(Forward.z, 0f, -Forward.x));
                if (Mathf.Abs(lateral) < 2f) gap = along;
            }
            if (player != null) YieldFor(player, me, ref gap);
            // BUG-258: the combat director's hostiles get the same yield as the player (a wreck stays listed until it is cleared away)
            if (yieldTo != null)
                foreach (var v in yieldTo)
                    if (v != null) YieldFor(v, me, ref gap);
            // Stop at a red signal (or amber, if there is room) at the end we are driving toward: queues at the lights.
            var lights = TrafficLights.Instance;
            if (!turning && lights != null && roadIndex >= 0 && !road.Path.Closed)
            {
                int end = dir > 0 ? 1 : 0;
                int state = lights.StateFor(roadIndex, end, out float stopAt);
                float toLine = (dir > 0 ? road.Path.Length - s : s) - stopAt;   // painted stop line, outside the crossing road
                if ((state == 0 || (state == 1 && toLine > 14f)) && toLine > -1f && toLine < 70f) gap = Mathf.Min(gap, toLine + 8f);
            }
            float desired = gap < 60f ? Mathf.Min(cruise, Mathf.Max(0f, (gap - 8f) * 0.6f)) : cruise;
            if (turning) desired = Mathf.Min(desired, turnSpeed);
            if (flinch > 0f || swerveNow != 0f)
            {
                // CB12: a shot driver brakes, swerving away from the shot for the first half of the flinch, then eases back into the lane
                flinch = Mathf.Max(0f, flinch - dt);
                float half = Mathf.Max(0.1f, 0.5f * flinchTotal);
                swerveNow = Mathf.MoveTowards(swerveNow, flinch > half ? swerveTarget : 0f, Mathf.Max(0.5f, Mathf.Abs(swerveTarget) / half) * dt);
                if (flinch > 0f) desired = 0f;
            }
            Braking = desired < speed - 0.4f || speed < 0.5f;
            if (dynamic) { StepDynamic(dt, desired); return; }
            speed = Mathf.MoveTowards(speed, desired, (desired < speed ? 7f : 2.5f) * dt);
            if (turning) { StepTurn(dt); return; }
            s += speed * dt * dir;
            var path = road.Path;
            if (!path.Closed && (s < 1f || s > path.Length - 1f))
            {
                s = Mathf.Clamp(s, 1f, path.Length - 1f);
                if (!BeginTurn()) { Expired = true; return; }
                StepTurn(dt);
                return;
            }
            s = path.Wrap(s);
            Place(dt, out var pos, out var rot);
            rb.MovePosition(pos);
            Pos = pos;
            rb.MoveRotation(Quaternion.Slerp(rb.rotation, rot, 0.5f));
        }

        static int IndexOf(RoadPath r)
        {
            var roads = WorldData.Roads;
            for (int i = 0; i < roads.Count; i++) if (roads[i] == r) return i;
            return -1;
        }

        /// <summary>Sideways acceleration (m/s²) a junction curve is taken at: comfortable, and well inside the tyres' grip.</summary>
        const float TurnLateralAccel = 3.5f;
        /// <summary>Braking (m/s²) a dynamic car plans for on its way to the speed of the junction curve ahead.</summary>
        const float ApproachDecel = 3f;
        /// <summary>A dynamic car starts its junction curve this far (m) before the road's end, as a driver does, so the curve has room
        /// for a radius a car can steer (a kinematic car starts at the end).</summary>
        const float DynamicTurnLead = 6f;
        bool planned;
        Vector3 planD0, planD1;
        float planCap;

        /// <summary>Starts the junction curve onto the planned road from where the car is (planned ahead by a dynamic car, or now).</summary>
        bool BeginTurn()
        {
            if (!planned && !PlanTurn()) return false;
            turnRef0 = road.Path.PositionAt(Mathf.Clamp(s, 0f, road.Path.Length)).y;   // the reference Place used last: no pop
            LayCurve(transform.position);
            turnSpeed = CurveSpeed();
            planned = false;
            turning = true;
            return true;
        }

        /// <summary>The speed for the current curve: at most the planned cap, and a comfortable sideways acceleration on its tightest bend.</summary>
        float CurveSpeed() => Mathf.Max(2.5f, Mathf.Min(planCap, Mathf.Sqrt(TurnLateralAccel * TightestRadius())));

        /// <summary>
        /// The curve from <paramref name="from"/> onto the next road's lane, leaving along this road's direction and arriving along the next
        /// road's. Its handles point at the corner where the two lane lines meet (two thirds of the way: the cubic form of a parabola), so it
        /// cannot fold back on itself however close that corner is; the old handles (0.45 of the chord along each lane) overshot a near
        /// corner and made a 1.3 m kink no car can steer. A near-straight continuation has no corner and keeps handles along its lanes.
        /// </summary>
        void LayCurve(Vector3 from)
        {
            tP0 = from;
            float L = Vector3.Distance(tP0, tP3);
            tP1 = tP0 + planD0 * (L * 0.45f);
            tP2 = tP3 - planD1 * (L * 0.45f);
            float cross = planD0.x * planD1.z - planD0.z * planD1.x;
            if (Mathf.Abs(cross) > 0.2f)
            {
                float wx = tP3.x - tP0.x, wz = tP3.z - tP0.z;
                float t0 = (wx * planD1.z - wz * planD1.x) / cross, t3 = (planD0.x * wz - planD0.z * wx) / cross;
                if (t0 > 0.5f && t3 > 0.5f)
                {
                    Vector3 corner = tP0 + planD0 * t0;
                    corner.y = 0.5f * (tP0.y + tP3.y);
                    tP1 = tP0 + (corner - tP0) * (2f / 3f);
                    tP2 = tP3 + (corner - tP3) * (2f / 3f);
                }
            }
            tLen = 0f;
            Vector3 prev = tP0;
            for (int i = 1; i <= 8; i++) { Bezier(i / 8f, out var p, out _); tLen += Vector3.Distance(prev, p); prev = p; }
            tLen = Mathf.Max(1f, tLen);
            tU = 0f;
        }

        /// <summary>Radius (m) of the tightest bend of the current curve (horizontal, sampled).</summary>
        float TightestRadius()
        {
            float kMax = 1e-4f;
            for (int i = 0; i <= 8; i++)
            {
                float u = i / 8f, w = 1f - u;
                Vector3 d1 = 3f * w * w * (tP1 - tP0) + 6f * w * u * (tP2 - tP1) + 3f * u * u * (tP3 - tP2);
                Vector3 d2 = 6f * w * (tP2 - 2f * tP1 + tP0) + 6f * u * (tP3 - 2f * tP2 + tP1);
                float sp = Mathf.Sqrt(d1.x * d1.x + d1.z * d1.z);
                if (sp > 1e-3f) kMax = Mathf.Max(kMax, Mathf.Abs(d1.x * d2.z - d1.z * d2.x) / (sp * sp * sp));
            }
            return 1f / kMax;
        }

        /// <summary>
        /// Picks a connected road at the end of this one (no U-turns) and lays the curve onto its lane from this lane's end. The curve's
        /// speed comes from its tightest bend: a right turn from lane to lane is a hook of about 5 m radius, where the old 7 m/s needed
        /// more grip than the tyres have (a kinematic car rode it anyway; a dynamic one ran wide).
        /// </summary>
        bool PlanTurn()
        {
            var path = road.Path;
            Vector3 d0 = path.TangentAt(dir > 0 ? path.Length - 2f : 2f) * dir;
            d0.y = 0f;
            if (d0.sqrMagnitude < 1e-4f) return false;
            d0.Normalize();
            Vector3 endP = path.PositionAt(dir > 0 ? path.Length : 0f);
            WorldData.RoadsAt(endP + d0 * 6f, -7f, 3f, roadHits);
            int pick = -1, pickDir = 0, n = 0;
            float pickS = 0f;
            Vector3 pickD = d0;
            foreach (var h in roadHits)
            {
                if (h.Road == roadIndex) continue;
                var other = WorldData.Roads[h.Road];
                float len = other.Path.Length;
                for (int dd = -1; dd <= 1; dd += 2)
                {
                    float sIn = h.S + dd * 12f;
                    if (!other.Path.Closed && (sIn < 15f || sIn > len - 15f)) continue;   // room to drive on
                    sIn = other.Path.Wrap(sIn);
                    Vector3 d1 = other.Path.TangentAt(sIn) * dd;
                    d1.y = 0f;
                    if (d1.sqrMagnitude < 1e-4f) continue;
                    d1.Normalize();
                    if (Vector3.Dot(d0, d1) < -0.3f) continue;   // no U-turns
                    n++;
                    if (Random.Range(0, n) == 0) { pick = h.Road; pickDir = dd; pickS = sIn; pickD = d1; }
                }
            }
            if (pick < 0) return false;
            PlanOnto(WorldData.Roads[pick], pick, pickDir, pickS, d0, pickD);
            return true;
        }

        /// <summary>QA / tests (T1): plan the junction curve at this road's end onto <paramref name="next"/> at <paramref name="atS"/>.</summary>
        public void QaPlanTurn(RoadPath next, float atS, int nextDirection)
        {
            var path = road.Path;
            Vector3 d0 = path.TangentAt(dir > 0 ? path.Length - 2f : 2f) * dir, d1 = next.Path.TangentAt(atS) * nextDirection;
            d0.y = 0f; d1.y = 0f;
            PlanOnto(next, IndexOf(next), nextDirection, atS, d0.normalized, d1.normalized);
        }

        void PlanOnto(RoadPath next, int pick, int pickDir, float pickS, Vector3 d0, Vector3 pickD)
        {
            var path = road.Path;
            nextRoad = next;
            nextRoadIndex = pick;
            nextDir = pickDir;
            nextS = pickS;
            var right1 = new Vector3(pickD.z, 0f, -pickD.x);
            tP3 = nextRoad.Path.PositionAt(nextS) + right1 * offset + Vector3.up * 0.02f;
            turnRef3 = nextRoad.Path.PositionAt(nextS).y;
            planD0 = d0;
            planD1 = pickD;
            float sharp = 1f - Mathf.Clamp01(Vector3.Dot(d0, pickD));   // 0 straight on, 1 right angle
            planCap = Mathf.Lerp(cruise, 7f, sharp);
            // the speed a dynamic car brakes to: that of the curve it will start DynamicTurnLead before the end of its lane
            float lead = Mathf.Min(DynamicTurnLead, 0.5f * path.Length);
            LayCurve(LanePoint(path, dir > 0 ? path.Length - lead : lead, dir) + Vector3.up * 0.02f);
            turnSpeed = CurveSpeed();
            planned = true;
        }

        void StepTurn(float dt)
        {
            tU += speed * dt / tLen;
            if (tU >= 1f)
            {
                EndTurn();
                Place(dt, out var pos, out var rot);
                rb.MovePosition(pos);
                Pos = pos;
                rb.MoveRotation(rot);
                return;
            }
            Bezier(tU, out var p, out var tan);
            // T1: on the surface under the curve, like Place (the Bezier's own height ran from the car's start to the next lane + 2 cm)
            float sm = tU * tU * (3f - 2f * tU);
            p.y = ground.Height(p, Mathf.Lerp(turnRef0, turnRef3, sm), dt, road.Data.id, nextRoad != null ? nextRoad.Data.id : null);
            if (tan.sqrMagnitude > 1e-4f) Forward = Pitched(tan, p);
            rb.MovePosition(p);
            Pos = p;
            rb.MoveRotation(Quaternion.Slerp(rb.rotation, Quaternion.LookRotation(Forward, Vector3.up), 0.5f));
        }

        /// <summary>The junction curve at <paramref name="u"/> (0..1): position and derivative.</summary>
        void Bezier(float u, out Vector3 p, out Vector3 d)
        {
            float w = 1f - u;
            p = w * w * w * tP0 + 3f * w * w * u * tP1 + 3f * w * u * u * tP2 + u * u * u * tP3;
            d = 3f * w * w * (tP1 - tP0) + 6f * w * u * (tP2 - tP1) + 3f * u * u * (tP3 - tP2);
        }

        /// <summary>The junction curve is done: the car is on the next road.</summary>
        void EndTurn()
        {
            road = nextRoad;
            roadIndex = nextRoadIndex;
            dir = nextDir;
            s = nextS;
            turning = false;
            projHint = road.Path.SegmentAt(s);
        }

        void OnCollisionEnter(Collision c)
        {
            TimeSinceContact = 0f;
            if (Crashed) return;
            // P5: a dynamic car takes a nudge with its own mass and lane servo (StepDynamic crashes it when it is shoved out of its
            // lane or spun), so a driver queued behind it can push without wrecking it; a kinematic car has no mass to give, so any
            // contact with a body still makes it a crash
            if (c.impulse.magnitude < 900f && (c.rigidbody == null || dynamic)) return;
            if (c.collider.gameObject.layer == VeyraCity.Core.VeyraLayers.Debris) return;   // CB17: a wreck's flying debris never crashes a car
            Crash(c.rigidbody != null ? "contact with " + c.rigidbody.name : "contact with " + c.collider.name);
        }

        /// <summary>Why the car last left its lane (contact, weapon hit, or what the lane servo measured): tests and the event log.</summary>
        public string CrashReason { get; private set; }

        /// <summary>Leaves the lane: from here the car is a loose body carrying its driving speed (expires after 10 s).</summary>
        void Crash(string reason)
        {
            if (rb == null) rb = GetComponent<Rigidbody>();
            CrashReason = reason;
            if (VeyraCity.Core.VehicleEventLog.Enabled) VeyraCity.Core.VehicleEventLog.Event("traffic_crash", name, transform.position, reason);
            Crashed = true;
            crashedTime = 0f;
            if (rb.isKinematic) { var v = Forward * speed; rb.isKinematic = false; rb.linearVelocity = v; }   // the lane path's velocity; a dynamic car keeps its own
            dynamic = true;
            if (rolling == null) rolling = GetComponent<RollingBody>();
            if (rolling != null) { rolling.Brake = 0.6f; rolling.Steer = 0f; }   // panic brake, wheels straight: it rolls to a stop
        }

        /// <summary>
        /// P5: becomes a dynamic body carrying its lane speed (the system promotes cars within the bubble around a driven car), so a first
        /// contact finds a body with mass instead of an immovable wall; <see cref="StepDynamic"/> keeps it in its lane, junction curves included.
        /// </summary>
        public void Promote()
        {
            if (dynamic || Crashed || (turning && !DynamicJunctions)) return;
            if (rb == null) rb = GetComponent<Rigidbody>();
            if (rolling == null) rolling = GetComponent<RollingBody>();
            projHint = road.Path.SegmentAt(s);
            rb.isKinematic = false;
            // T4 (BUG-193): the lane speed along the ground under the car, not along the follower's pitch: a follower pitched off the
            // surface on a junction curve handed the body a vertical speed that drove it into its springs (R_STREETS: 0.059 / 0.110 m)
            var n = Physics.Raycast(rb.position + Vector3.up * 2f, Vector3.down, out var gh, 4f, VeyraCity.Core.VeyraLayers.WorldMask, QueryTriggerInteraction.Ignore) ? gh.normal : Vector3.up;
            rb.linearVelocity = PromotionVelocity(Forward, speed, n);
            rb.angularVelocity = Vector3.zero;
            if (rolling != null) rolling.Brake = 0f;
            dynamic = true;
        }

        /// <summary>T4 (BUG-193): a promoted car's starting velocity: its lane speed along the ground plane (normal n) in its heading.</summary>
        public static Vector3 PromotionVelocity(Vector3 forward, float speed, Vector3 n)
        {
            var along = Vector3.ProjectOnPlane(forward, n);
            return along.sqrMagnitude > 1e-6f ? along.normalized * speed : forward * speed;
        }

        /// <summary>P5: back to a kinematic lane follower where it stands (far from every driven car and undisturbed).</summary>
        public void Demote()
        {
            if (!dynamic || Crashed) return;
            speed = Mathf.Clamp(Vector3.Dot(rb.linearVelocity, Forward), 0f, cruise);
            if (turning)
            {
                // the kinematic follower takes the rest of the curve from where the car is, so it does not jump back onto the old curve
                Vector3 flatFwd = new Vector3(Forward.x, 0f, Forward.z).normalized, d1 = (tP3 - tP2).normalized;
                tP0 = rb.position;
                float L = Vector3.Distance(tP0, tP3);
                tP1 = tP0 + flatFwd * (L * 0.45f);
                tP2 = tP3 - d1 * (L * 0.45f);
                tLen = Mathf.Max(1f, L * 1.15f);
                tU = 0f;
            }
            else s = road.Path.Project(rb.position, ref projHint, 0);
            if (turning) turnRef0 = rb.position.y;   // the rest of the curve starts where the car stands
            ground.Reset();   // T1: the next step snaps to the surface the car already stands on
            hasPos = false;
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rb.isKinematic = true;
            dynamic = false;
        }

        /// <summary>Strongest push (m/s²) the lane servo of a dynamic car applies: gentle, so a collision overpowers it.</summary>
        const float ServoAccel = 4.5f;

        /// <summary>
        /// A dynamic lane follower: a velocity servo toward the lane's speed and a yaw servo toward a point ahead on the lane, or on the
        /// junction curve a kinematic car would ride; a shove it cannot absorb makes it a crash.
        /// </summary>
        void StepDynamic(float dt, float desired)
        {
            Vector3 pos = rb.position, target, laneDir;
            float lateralError;
            if (turning && TurnTarget(pos, out target, out lateralError, out laneDir)) desired = Mathf.Min(desired, turnSpeed);
            else
            {
                var path = road.Path;
                s = path.Project(pos, ref projHint, 40);
                if (!DynamicJunctions && !path.Closed && (s < 20f || s > path.Length - 20f)) { Demote(); return; }
                float remain = path.Closed ? float.MaxValue : dir > 0 ? path.Length - s : s;
                // the junction curve starts DynamicTurnLead before the end (only when no light or queue holds the car, so a red light is
                // never turned through), or at the end like a kinematic car
                if (remain < 1f || (planned && remain < DynamicTurnLead && desired > 0.5f))
                {
                    if (!BeginTurn()) { Expired = true; return; }
                    TurnTarget(pos, out target, out lateralError, out laneDir);
                    desired = Mathf.Min(desired, turnSpeed);
                }
                else
                {
                    // the junction ahead is planned 30 m out, so the car brakes (gently, inside the servo's 4.5 m/s²) to the speed of
                    // the curve it will take; with nothing to turn onto it slows to 7 m/s (it ends there)
                    if (remain < 30f && !planned) PlanTurn();
                    if (planned) desired = Mathf.Min(desired, Mathf.Sqrt(turnSpeed * turnSpeed + 2f * ApproachDecel * Mathf.Max(0f, remain - DynamicTurnLead)));
                    else if (remain < 25f) desired = Mathf.Min(desired, 7f + 0.35f * remain);
                    target = LanePoint(path, path.Wrap(s + dir * Ahead()), dir);
                    lateralError = Mathf.Abs(path.LateralOffset(pos, s) - Lane * dir);
                    laneDir = path.TangentAt(s) * dir;
                }
            }
            // stopped in a queue or at a light the foot is on the brake (the tyres hold it, not only the gentle servo): a driver
            // queued behind it cannot push it along
            if (rolling != null) rolling.Brake = desired < 0.3f && speed < 1f ? 1f : 0f;
            Servo(desired, pos, target, lateralError, laneDir);
        }

        /// <summary>How far ahead the servo aims: shorter on a junction curve, where a far point lies past the apex and cuts the corner.</summary>
        float Ahead() => turning ? 4f + 0.3f * Mathf.Max(0f, speed) : 6f + 0.5f * Mathf.Max(0f, speed);

        Vector3 LanePoint(PolylinePath path, float at, int direction)
        {
            Vector3 tan = path.TangentAt(at) * direction;
            return path.PositionAt(at) + new Vector3(tan.z, 0f, -tan.x).normalized * Lane;
        }

        /// <summary>
        /// The servo target of a dynamic car on its junction curve, and how far it is off the curve. The curve parameter follows the car
        /// (two Newton steps toward the nearest point); false once the curve is done (the car is then on the next road).
        /// </summary>
        bool TurnTarget(Vector3 pos, out Vector3 target, out float lateralError, out Vector3 laneDir)
        {
            for (int k = 0; k < 2; k++)
            {
                Bezier(tU, out var p, out var d);
                d.y = 0f;
                Vector3 e = pos - p; e.y = 0f;
                if (d.sqrMagnitude > 1e-4f) tU = Mathf.Clamp01(tU + Vector3.Dot(e, d) / d.sqrMagnitude);
            }
            if (tU >= 0.999f)
            {
                EndTurn();
                VeyraCity.Core.FrameCost.Count("Traffic.dynamicTurns");
                target = pos; lateralError = 0f; laneDir = Forward;
                return false;
            }
            Bezier(tU, out var onCurve, out laneDir);
            Vector3 off = pos - onCurve; off.y = 0f;
            lateralError = off.magnitude;
            float uAhead = tU + Ahead() / tLen;
            if (uAhead <= 1f) Bezier(uAhead, out target, out _);
            else target = LanePoint(nextRoad.Path, nextRoad.Path.Wrap(nextS + nextDir * (uAhead - 1f) * tLen), nextDir);
            return true;
        }

        /// <summary>Largest front-wheel angle the lane servo steers, radians.</summary>
        const float MaxSteer = 0.6f;

        /// <summary>
        /// Drives and brakes along the car (at most <see cref="ServoAccel"/>) and steers the front wheels (<see cref="RollingBody.Steer"/>)
        /// onto the arc through the aim point (pure pursuit); the tyres do the turning, as on a real car.
        /// </summary>
        void Servo(float desired, Vector3 pos, Vector3 target, float lateralError, Vector3 laneDir)
        {
            Vector3 fwdFlat = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
            Vector3 toTarget = target - pos; toTarget.y = 0f;
            float vFwd = Vector3.Dot(rb.linearVelocity, fwdFlat);
            rb.AddForce(fwdFlat * (Mathf.Clamp((desired - vFwd) / 0.6f, -ServoAccel, ServoAccel) * rb.mass), ForceMode.Force);
            float alpha = toTarget.sqrMagnitude > 0.01f ? Vector3.SignedAngle(fwdFlat, toTarget, Vector3.up) * Mathf.Deg2Rad : 0f;
            if (rolling != null) rolling.Steer = Mathf.Clamp(Mathf.Atan(rolling.Wheelbase * 2f * Mathf.Sin(alpha) / Mathf.Max(2f, toTarget.magnitude)), -MaxSteer, MaxSteer);
            Forward = transform.forward;
            Pos = pos;
            speed = Mathf.Max(0f, vFwd);
            // spun = pointing far from where the lane goes at the car (the steering error toward the aim point is not that: on a curve the
            // aim point lies around the corner). On a junction curve only the lateral error and the spin count: the measured cars kept
            // within 0.3 m of the curve while its tangent swung 0.9 rad away from them where a lane-to-lane hook bends hardest.
            laneDir.y = 0f;
            float laneErr = laneDir.sqrMagnitude > 1e-4f ? Vector3.Angle(fwdFlat, laneDir) * Mathf.Deg2Rad : 0f;
            float spin = Mathf.Abs(rb.angularVelocity.y);
            if (lateralError > 3f || (!turning && laneErr > 0.9f) || spin > 1.8f)   // shoved out of its lane or spinning
            {
                if (TimeSinceContact > 1f) VeyraCity.Core.FrameCost.Count("Traffic.servoCrash");   // nothing touched it: the servo itself lost the car
                Crash(string.Format(System.Globalization.CultureInfo.InvariantCulture, "servo{0}: lateral {1:0.0} m, heading off the lane {2:0.00} rad, spin {3:0.00} rad/s, speed {4:0.0} m/s, steer {5:0.00}{6}{7}",
                    turning ? " on a junction curve" : "", lateralError, laneErr, spin, speed, rolling != null ? rolling.Steer : 0f,
                    turning ? string.Format(System.Globalization.CultureInfo.InvariantCulture, ", curve u {0:0.00}, tightest bend {1:0.0} m", tU, TightestRadius()) : "",
                    TimeSinceContact > 1f ? "" : " (after a contact)"));
            }
        }

        /// <summary>
        /// A weapon hit (CB12): the bounded push <paramref name="push"/> (N·s, from <c>LaserImpacts.Push</c>) acts at <paramref name="at"/>
        /// when the car is a dynamic body (a kinematic one has no mass to push), and either way the driver flinches: brakes for
        /// <paramref name="flinchSeconds"/>, swerving <paramref name="swerveMetres"/> away from the shot and back. The car stays in its lane
        /// (it used to crash out of it on the first hit); hit number <paramref name="hitsToWreck"/> (0 = never) disables it: it
        /// panic-brakes out of its lane, with no lift, and is pooled 10 s later. Returns true on the hit that disabled it.
        /// </summary>
        public bool Hit(Vector3 at, Vector3 push, int hitsToWreck = 0, float flinchSeconds = 1.2f, float swerveMetres = 0.8f)
        {
            if (rb == null) rb = GetComponent<Rigidbody>();
            TimeSinceContact = 0f;   // disturbed: the bubble does not demote it for a while
            VeyraCity.Core.VehicleEventLog.Impulse("weapon hit on traffic", rb, at, push);
            if (!rb.isKinematic) rb.AddForceAtPosition(push, at, ForceMode.Impulse);
            Hits++;
            if (!Crashed)
            {
                Vector3 rightV = new Vector3(Forward.z, 0f, -Forward.x);
                flinch = flinchTotal = flinchSeconds;
                swerveTarget = (Vector3.Dot(push, rightV) >= 0f ? 1f : -1f) * swerveMetres;   // along the push: away from the shooter
            }
            if (Wrecked || hitsToWreck <= 0 || Hits < hitsToWreck) return false;
            Wrecked = true;
            if (!Crashed) Crash("weapon hits: disabled");
            crashedTime = 0f;
            return true;
        }

        /// <summary>CB11: destroyed (its health ran out): out of its lane, panic-braking, pooled 10 s later; no lift.</summary>
        public void Wreck()
        {
            if (Wrecked) return;
            Wrecked = true;
            if (!Crashed) Crash("destroyed");
            crashedTime = 0f;
        }

        float flinch, flinchTotal, swerveTarget, swerveNow;
        /// <summary>CB12: the driver is reacting to a weapon hit (braking, swerving away from the shot and back into the lane).</summary>
        public bool Flinching => flinch > 0f;
        /// <summary>Where the car drives: its lane, plus the swerve of a flinch.</summary>
        float Lane => offset + swerveNow;

        void OnCollisionStay(Collision c) => TimeSinceContact = 0f;
    }
}
