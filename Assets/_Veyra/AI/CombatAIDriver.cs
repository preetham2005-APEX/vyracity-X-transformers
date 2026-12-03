using System;
using System.Collections.Generic;
using UnityEngine;
using VeyraCity.Core;
using VeyraCity.Nitro;
using VeyraCity.VehiclePhysics;
using VeyraCity.World;

namespace VeyraCity.AI
{
    /// <summary>T6: tuning of a hostile driver (embedded in the versioned <c>CombatEncounterProfile</c> asset; the code defaults ship).</summary>
    [Serializable]
    public sealed class CombatAITuning
    {
        [Tooltip("Engage inside this distance (with a line of sight, or always inside EngageAlways), m")] public float EngageRange = 100f, EngageAlways = 40f;
        [Tooltip("The gap the hostile holds behind the player, m: at skill 0 and at skill 1 (the brief: 20-50 m)")] public float HoldGapLow = 38f, HoldGapHigh = 24f;
        [Tooltip("Fire only inside this cone from the car's nose, degrees, and range, m (the turret yaws ±35)")] public float FireConeDeg = 24f, FireRange = 120f;
        [Tooltip("Seconds the player must stay in the cone with a line of sight before the first shot: skill 0, skill 1")] public float ReactionLow = 0.9f, ReactionHigh = 0.25f;
        [Tooltip("Aim error, degrees: skill 0, skill 1 (re-rolled at each aim scan)")] public float AimErrorLow = 3.2f, AimErrorHigh = 0.9f;
        [Tooltip("Bursts: stop firing below this share of the cell, start again above it (skill 0, skill 1)")] public float BurstStop = 0.1f, BurstStartLow = 0.95f, BurstStartHigh = 0.6f;
        [Tooltip("Break away below this share of health (once per life), for this long, s, with nitro")] public float EvadeBelow = 0.3f, EvadeSeconds = 7f;
        // iteration 3: 36 m/s plus a 1.2 catch-up and nitro outran the look-ahead: hostiles hit traffic at 30-49 m/s relative
        [Tooltip("Top speed in the city, m/s, and the share of the tyres' grip used in corners: skill 0, skill 1")] public float TopSpeed = 31f, GripLow = 0.7f, GripHigh = 0.9f;
        [Tooltip("Stuck: under this speed (m/s) for this long (s) while it wants to move, it reverses with the wheel turned for RecoverSeconds")] public float StuckSpeed = 1.2f, StuckAfter = 1.1f, RecoverSeconds = 1.6f;
        [Tooltip("Obstacle look-ahead: base distance, m, plus this many seconds of speed; avoidance sphere radius, m")] public float LookBase = 6f, LookSeconds = 2f, LookRadius = 0.8f;
        [Tooltip("Catch-up: further than this from the player (m) it runs this much over its top speed, on nitro on the straights")] public float CatchUpBeyond = 110f, CatchUpTopScale = 1.08f;
        [Tooltip("Pass runs: after holding behind the player this long (s; skill 0, skill 1) it runs past them for PassSeconds, PassLead m/s faster, one lane over (LaneShift m)")]
        public float PassEveryLow = 14f, PassEveryHigh = 8f, PassSeconds = 6f, PassLead = 9f, LaneShift = 3.4f;
        [Tooltip("A car ahead in its lane slower than OvertakeBelow m/s (queued, parked out) with the next lane clear: it pulls out for OvertakeSeconds at OvertakeSpeed m/s at most")]
        public float OvertakeBelow = 3f, OvertakeSeconds = 2.5f, OvertakeSpeed = 11f;
        [Tooltip("Ahead of the player it eases off this much under the player's speed, m/s, so the player comes past (and gets its shots)")] public float AheadEaseOff = 6f;
    }

    /// <summary>
    /// T6 (AI2, BUG-181): a hostile car that hunts and shoots the player, through the same physics path as the player: it produces a
    /// <see cref="DriverIntent"/> for its <c>VehicleDriver</c> (with the AI assist preset) and a <see cref="CombatIntent"/> for its weapon.
    /// <list type="bullet">
    /// <item>Approach: a road route to the player (<see cref="RoadGraph.Route"/>, refreshed every few seconds) followed with pure pursuit,
    /// at a speed limited by the route's curvature ahead, as <see cref="AIRacerDriver"/> drives a racing line.</item>
    /// <item>Engage (near, with a line of sight): it follows the player's own trail and holds a gap behind them (skill: 24-38 m), turret out;
    /// it fires only with a line of sight and the player inside its cone, after a reaction time, in bursts the cell can pay for. The aim
    /// error and reaction come from <see cref="Skill"/> (the weapon applies the error). Every 8-14 s (skill) it makes a pass run, one lane
    /// over, alongside and past the player; ahead of the player it eases off along the road until the player comes by (the player's
    /// forward weapon gets its turn), then it drops in behind again.</item>
    /// <item>Far away it catches up: over its top speed and on nitro on the straights.</item>
    /// <item>Evade: low on health, it breaks away once, on nitro, routing away from the player.</item>
    /// <item>Recover: stuck, it reverses with the wheel turned, then carries on.</item>
    /// </list>
    /// Forward sphere casts on the Vehicle layer and the world slow it and steer it round traffic and obstacles; throttle, brake and
    /// steering move smoothly (no bang-bang). It never targets pedestrians: it only knows its <see cref="Target"/>.
    /// </summary>
    public sealed class CombatAIDriver : MonoBehaviour, IDriverIntentSource, ICombatIntentSource
    {
        public enum Mode { Approach, Engage, Evade, Recover }

        public VehicleController Vehicle { get; private set; }
        /// <summary>The car it hunts (the player); null while the player is wrecked: it cruises and holds fire.</summary>
        public VehicleController Target;
        public Mode State { get; private set; }
        [Range(0f, 1f)] public float Skill = 0.5f;
        public NitroSystem Nitro;
        /// <summary>Its health 0..1, its cell 0..1 and whether its turret is out (set by the encounter director: AI cannot see Gameplay).</summary>
        public Func<float> Health01, Energy01;
        public Func<bool> Armed;
        public CombatAITuning Tuning = new CombatAITuning();
        /// <summary>T6 follow-up (BUG-257): the city's traffic (<c>TrafficSystem.Cars</c>), set by the encounter director: it slows for a
        /// car crossing its path. Null: no traffic to read.</summary>
        public IReadOnlyList<TrafficCar> Traffic { get; set; }   // a property: a MonoBehaviour field of this type trips UAC1009
        /// <summary>T6 follow-up (BUG-257): this step it held back for a car crossing its path.</summary>
        public bool YieldingToCrossing { get; private set; }

        /// <summary>Aim error for its weapon, degrees, from <see cref="Skill"/>.</summary>
        public float AimErrorDeg => Mathf.Lerp(Tuning.AimErrorLow, Tuning.AimErrorHigh, Skill);
        /// <summary>A clear line from its roof to the target at the last check (10 Hz).</summary>
        public bool HasLineOfSight { get; private set; }
        public bool Firing { get; private set; }
        /// <summary>T6: it has the player in its cone with a line of sight and its turret out (it fires when its cell and reaction allow).</summary>
        public bool HasShot { get; private set; }
        /// <summary>Seconds it has been stuck now, and the longest so far (the arena test's "AI stuck" figure).</summary>
        public float StuckSeconds { get; private set; }
        public float MaxStuckSeconds { get; private set; }
        public float DistanceToTarget { get; private set; } = 999f;
        public float TargetSpeed { get; private set; }

        readonly List<Vector3> route = new List<Vector3>();
        readonly Vector3[] trail = new Vector3[48];   // the target's positions, every TrailStep s (12 s)
        int trailHead, trailCount;
        float trailTimer, routeTimer, losTimer, inConeFor, toggleCooldown, stuckFor, recoverLeft, recoverSteer, evadeLeft;
        bool evaded, bursting = true, toggleRequest;
        float holdFor, passLeft, overtakeLeft;
        static int lastRouteFrame = -1;   // one route search per frame across all hostiles (a search costs a few ms)
        /// <summary>T6: seconds left of the current pass run (0 when holding or approaching).</summary>
        public bool Passing => passLeft > 0f;
        /// <summary>T6 follow-up: pulling out round a stopped or queued car, in the next lane.</summary>
        public bool Overtaking => overtakeLeft > 0f;
        float thr, brk, steer, wheelbase = 2.6f, maxSteerRad = 0.6f, mu = 1f;
        int routeIndex;
        Vector3 routeGoal;
        const float TrailStep = 0.25f, LaneOffset = 1.7f;
        static readonly RaycastHit[] hits = new RaycastHit[8];

        public void Init(VehicleController v, VehicleController target, float skill, CombatAITuning tuning, NitroSystem nitro)
        {
            Vehicle = v;
            Target = target;
            Skill = Mathf.Clamp01(skill);
            if (tuning != null) Tuning = tuning;
            Nitro = nitro;
            var d = v.Definition;
            if (d != null)
            {
                mu = Mathf.Max(0.5f, Mathf.Min(d.Front.Tyre.Mu * d.Front.Tyre.LateralGripScale, d.Rear.Tyre.Mu * d.Rear.Tyre.LateralGripScale));
                wheelbase = Mathf.Max(2f, d.Wheelbase);
                maxSteerRad = Mathf.Max(10f, d.Steering.MaxAngleDeg) * Mathf.Deg2Rad;
            }
            routeTimer = UnityEngine.Random.Range(0f, 1f);   // hostiles spread their route searches over frames
            State = Mode.Approach;
            evaded = false;
            trailCount = 0;
            route.Clear();
        }

        public CombatIntent ReadCombatIntent()
        {
            var c = new CombatIntent { ToggleTransform = toggleRequest, Fire = Firing };
            toggleRequest = false;
            return c;
        }

        public DriverIntent ReadIntent()
        {
            if (Vehicle == null) return default;
            long cost = FrameCost.Start();
            var result = Drive();
            FrameCost.Stop("HostileAI", cost);
            return result;
        }

        DriverIntent Drive()
        {
            float dt = Time.fixedDeltaTime;
            var pos = Vehicle.transform.position;
            float v = Vehicle.State.Speed;
            bool hasTarget = Target != null && Target.isActiveAndEnabled;
            Vector3 tPos = hasTarget ? Target.transform.position : routeGoal;
            DistanceToTarget = hasTarget ? Vector3.Distance(pos, tPos) : 999f;
            if (hasTarget) RecordTrail(tPos, dt);
            UpdateSight(dt, hasTarget);
            UpdateMode(dt, hasTarget);

            var intent = new DriverIntent();
            if (State == Mode.Recover)
            {
                recoverLeft -= dt;
                intent.Brake = 1f;   // held at a standstill it engages reverse (input spec)
                intent.Steer = recoverSteer;
                thr = 0f; brk = 1f; steer = recoverSteer;
                Firing = false;
                YieldingToCrossing = false;
                if (recoverLeft <= 0f) State = Mode.Approach;
                return intent;
            }

            // where to go and how fast
            Vector3 aim;
            float want;
            float look = Mathf.Clamp(6f + v * 0.6f, 8f, 32f);
            float theirs = hasTarget && Target.Body != null ? Target.Body.linearVelocity.magnitude : 0f;
            bool ahead = hasTarget && theirs > 5f && Vector3.Dot(Target.transform.forward, pos - tPos) > 4f;   // in front of a moving player
            Vector3 left = -Vehicle.transform.right;
            if (State == Mode.Engage && hasTarget && !ahead && TrailAim(pos, look, out aim, out float trailCurve))
            {
                if (passLeft > 0f)   // a pass run: one lane over, alongside and past the player
                {
                    passLeft -= dt;
                    aim += left * Tuning.LaneShift;
                    want = Mathf.Min(theirs + Tuning.PassLead, trailCurve + 3f);
                }
                else
                {
                    float gap = Mathf.Lerp(Tuning.HoldGapLow, Tuning.HoldGapHigh, Skill);
                    want = Mathf.Min(theirs + Mathf.Clamp((DistanceToTarget - gap) * 0.5f, -8f, 12f), trailCurve);
                    holdFor += dt;
                    if (holdFor > Mathf.Lerp(Tuning.PassEveryLow, Tuning.PassEveryHigh, Skill) && trailCurve > theirs + 4f && NextLaneClear(pos, LookRange(v + OncomingSpeed)))
                    { passLeft = Tuning.PassSeconds; holdFor = 0f; }   // T6 follow-up: only into a clear lane
                }
            }
            else
            {
                if (ahead) passLeft = 0f;   // past the player: the run is over
                // ahead of the player (after a pass): along the road ahead of them, easing off until they come by
                Vector3 goal = State == Mode.Evade ? routeGoal : ahead && State == Mode.Engage ? tPos + Target.transform.forward * 150f : tPos;
                routeTimer -= dt;
                bool stale = routeTimer <= 0f || route.Count < 2 || (goal - routeGoal).sqrMagnitude > 40f * 40f && State != Mode.Evade;
                if (stale && Time.frameCount != lastRouteFrame)
                {
                    lastRouteFrame = Time.frameCount;
                    routeTimer = DistanceToTarget < 160f ? 2.5f : 4f;
                    if (State != Mode.Evade) routeGoal = goal;
                    long t0 = FrameCost.Start();
                    if (!RoadGraph.Route(pos, routeGoal, route, out _)) route.Clear();
                    FrameCost.Stop("HostileRoute", t0);
                    routeIndex = 0;
                }
                if (!RouteAim(pos, look, out aim, out want)) { aim = goal; want = 10f; }
                if (ahead && State == Mode.Engage) want = Mathf.Min(want, Mathf.Max(4f, theirs - Tuning.AheadEaseOff));
            }
            bool far = State == Mode.Approach && DistanceToTarget > Tuning.CatchUpBeyond;
            want = Mathf.Min(want, Tuning.TopSpeed * Mathf.Lerp(0.85f, 1f, Skill) * (far ? Tuning.CatchUpTopScale : 1f));
            if (!hasTarget && State != Mode.Evade) want = Mathf.Min(want, 12f);

            // traffic and obstacles ahead: slow to their speed and steer to the freer side, or overtake a slower car when the next lane is clear
            float bias = Avoid(pos, v, ref want);
            float cross = Crossing(pos, v);   // T6 follow-up (BUG-257): a car crossing its path ahead, at a junction
            YieldingToCrossing = cross < want;
            want = Mathf.Min(want, cross);
            if (overtakeLeft > 0f) { overtakeLeft -= dt; aim += left * Tuning.LaneShift; }

            // pure pursuit with yaw damping
            var local = Vehicle.transform.InverseTransformPoint(aim);
            float ld = Mathf.Max(3f, new Vector2(local.x, local.z).magnitude);
            float steerRad = Mathf.Atan2(2f * wheelbase * (local.x / ld), ld) - Vehicle.State.YawRate * 0.02f;
            float wantSteer = Mathf.Clamp(steerRad / maxSteerRad + bias, -1f, 1f);
            if (local.z < 0f && v < 6f) wantSteer = local.x >= 0f ? 1f : -1f;   // the aim point is behind: turn round
            steer = Mathf.MoveTowards(steer, wantSteer, 3.5f * dt);
            intent.Steer = steer;

            // smooth throttle and brake (no bang-bang)
            TargetSpeed = want;
            float err = want - v;
            float wantThr = err > 0f ? Mathf.Clamp01(0.35f + err * 0.25f) : 0f;
            float wantBrk = err < -1f ? Mathf.Clamp01(-err * 0.15f) : 0f;
            if (Mathf.Abs(steer) > 0.7f && v > 14f) wantThr *= 0.6f;
            thr = Mathf.MoveTowards(thr, wantThr, 2.5f * dt);
            brk = Mathf.MoveTowards(brk, wantBrk, 4f * dt);
            intent.Throttle = thr;
            intent.Brake = brk;
            intent.Nitro = Nitro != null && Nitro.Amount > 6f && Mathf.Abs(steer) < 0.35f && err > 3f
                           && (State == Mode.Evade || passLeft > 0f || far);   // breaking away, passing, catching up

            UpdateStuck(dt, v, want);
            return intent;
        }

        void RecordTrail(Vector3 p, float dt)
        {
            trailTimer -= dt;
            if (trailTimer > 0f && trailCount > 0) return;
            trailTimer = TrailStep;
            trail[trailHead] = p;
            trailHead = (trailHead + 1) % trail.Length;
            if (trailCount < trail.Length) trailCount++;
        }

        Vector3 TrailAt(int age) => trail[(trailHead - 1 - age + trail.Length * 2) % trail.Length];   // 0 = newest

        /// <summary>A point <paramref name="look"/> m ahead along the target's trail from the trail point nearest us (false when we are
        /// more than 20 m off it), and the speed the trail's bends allow in the next stretch.</summary>
        bool TrailAim(Vector3 pos, float look, out Vector3 aim, out float allowed)
        {
            aim = pos;
            allowed = 99f;
            if (trailCount < 3) return false;
            int nearest = -1;
            float best = 20f * 20f;
            for (int a = 0; a < trailCount; a++)
            {
                float d = (TrailAt(a) - pos).sqrMagnitude;
                if (d < best) { best = d; nearest = a; }
            }
            if (nearest < 0) return false;
            float run = 0f;
            Vector3 prev = TrailAt(nearest), prevDir = Vector3.zero;
            aim = prev;
            float grip = mu * 9.81f * Mathf.Lerp(Tuning.GripLow, Tuning.GripHigh, Skill);
            for (int a = nearest - 1; a >= 0; a--)
            {
                Vector3 p = TrailAt(a), seg = p - prev;
                float len = seg.magnitude;
                if (len < 0.3f) continue;
                Vector3 dir = seg / len;
                if (prevDir != Vector3.zero)
                {
                    float k = Vector3.Angle(prevDir, dir) * Mathf.Deg2Rad / len;
                    allowed = Mathf.Min(allowed, Mathf.Sqrt(grip / Mathf.Max(k, 1e-4f) + 2f * 6f * run));   // corner speed squared plus braking room
                }
                prevDir = dir;
                run += len;
                if (run <= look) aim = p;
                prev = p;
                if (run > look + 60f) break;
            }
            return true;
        }

        /// <summary>The route point <paramref name="look"/> m ahead of the nearest one (a lane's width right of the centre line) and the speed
        /// the bends ahead allow with braking room (v = sqrt(grip / curvature), as <see cref="AIRacerDriver"/>).</summary>
        bool RouteAim(Vector3 pos, float look, out Vector3 aim, out float allowed)
        {
            aim = pos;
            allowed = 99f;
            if (route.Count < 2) return false;
            float best = float.MaxValue;
            int from = routeIndex;
            for (int i = from; i < Mathf.Min(route.Count, from + 12); i++)
            {
                float d = (route[i] - pos).sqrMagnitude;
                if (d < best) { best = d; routeIndex = i; }
            }
            float grip = mu * 9.81f * Mathf.Lerp(Tuning.GripLow, Tuning.GripHigh, Skill), brake = mu * 9.81f * 0.75f;
            float run = 0f;
            aim = route[route.Count - 1];
            bool aimSet = false;
            for (int i = routeIndex; i + 1 < route.Count && run < look + 120f; i++)
            {
                Vector3 seg = route[i + 1] - route[i];
                float len = seg.magnitude;
                if (len < 1e-3f) continue;
                if (!aimSet && run + len >= look)
                {
                    Vector3 dir = seg / len;
                    aim = route[i] + dir * (look - run) + new Vector3(dir.z, 0f, -dir.x) * LaneOffset;   // keep right
                    aimSet = true;
                }
                if (i + 2 < route.Count)
                {
                    Vector3 next = route[i + 2] - route[i + 1];
                    float nl = next.magnitude;
                    if (nl > 1e-3f)
                    {
                        float k = Vector3.Angle(seg, next) * Mathf.Deg2Rad / Mathf.Max(2f, 0.5f * (len + nl));
                        float vCorner = Mathf.Sqrt(grip / Mathf.Max(k, 1e-4f));
                        allowed = Mathf.Min(allowed, Mathf.Sqrt(vCorner * vCorner + 2f * brake * Mathf.Max(0f, run + len - 6f)));
                    }
                }
                run += len;
            }
            float left = Vector3.Distance(pos, route[route.Count - 1]);
            if (left < 25f) allowed = Mathf.Min(allowed, 6f + left * 0.5f);   // the route's end
            return true;
        }

        /// <summary>Forward sphere cast for traffic and obstacles (not the target, not the ground): limits <paramref name="want"/> to what
        /// stops in time and returns a steering bias toward the freer side.</summary>
        float Avoid(Vector3 pos, float v, ref float want)
        {
            var t = Vehicle.transform;
            // T6 follow-up (hostiles hit traffic at 21-26 m/s in the merged arena): every traffic car read as stopped (a kinematic body reports
            // no velocity), so they pulled out round moving cars, and an overtake ignored what was ahead until 6 m. Now: the lane speed, the
            // next lane checked along the road, the stopping limit kept while overtaking, and a look-ahead at least the stopping distance.
            // In the next lane (an overtake or a pass run) it looks as far as an oncoming car closes in, and goes back when one comes.
            float near = Tuning.LookBase + v * Tuning.LookSeconds;
            float range = LookRange(passLeft > 0f || overtakeLeft > 0f ? v + OncomingSpeed : v);
            Vector3 from = pos + t.up * 0.9f + t.forward * 1.5f;
            if (!Cast(from, t.forward, range, out float dist, out Rigidbody other)) return 0f;
            float along = other != null ? Vector3.Dot(VelocityOf(other), t.forward) : 0f;
            if (along < -2f) overtakeLeft = passLeft = 0f;   // a car coming at it: it is in that car's lane, so back to its own
            float theirs = Mathf.Max(0f, along);
            Cast(from, Quaternion.AngleAxis(-22f, t.up) * t.forward, range, out float leftFree, out _);
            Cast(from, Quaternion.AngleAxis(22f, t.up) * t.forward, range, out float rightFree, out _);
            bool stoppedCar = other != null && along > -2f && theirs < Tuning.OvertakeBelow && dist > 6f;
            if (stoppedCar && leftFree >= range - 0.01f && NextLaneClear(pos, LookRange(v + OncomingSpeed)))
                overtakeLeft = Tuning.OvertakeSeconds;   // pull out round a queued or stopped car when the next lane is clear along the road
            float stop = theirs + Mathf.Sqrt(2f * ObstacleDecel * Mathf.Max(0f, dist - 5f));   // what still stops behind it
            if (overtakeLeft > 0f && dist > 6f) { want = Mathf.Min(want, Mathf.Min(Tuning.OvertakeSpeed, stop)); return 0f; }   // slowly, and never into what is ahead
            want = Mathf.Min(want, stop);
            float side = rightFree >= leftFree ? 1f : -1f;
            return side * 0.4f * (1f - Mathf.Clamp01(dist / near));   // no swerve for what is beyond the old look-ahead
        }

        /// <summary>T6 follow-up: the braking the obstacle speed limit and look-ahead assume, m/s^2.</summary>
        const float ObstacleDecel = 5f;

        /// <summary>T6 follow-up: an obstacle's velocity; a kinematic traffic car moved by MovePosition reports none, so its lane speed is read.</summary>
        static Vector3 VelocityOf(Rigidbody rb) => rb.isKinematic && rb.TryGetComponent<TrafficCar>(out var tc) ? tc.Forward * tc.Speed : rb.linearVelocity;

        /// <summary>T6 follow-up: the oncoming speed allowed for before it pulls into the next lane, m/s (city traffic, about 54 km/h).</summary>
        const float OncomingSpeed = 15f;

        /// <summary>T6 follow-up: how far ahead it looks at this closing speed: at least the stopping distance at ObstacleDecel.</summary>
        float LookRange(float v) => Mathf.Max(Tuning.LookBase + v * Tuning.LookSeconds, Tuning.LookBase + v * 0.6f + v * v / (2f * ObstacleDecel));

        /// <summary>T6 follow-up: the next lane over (LaneShift to the left) is clear along the road this far: checked before an overtake or a pass run.</summary>
        bool NextLaneClear(Vector3 pos, float range)
        {
            var t = Vehicle.transform;
            return !Cast(pos + t.up * 0.9f + t.forward * 1.5f - t.right * Tuning.LaneShift, t.forward, range, out _, out _);
        }

        /// <summary>T6 follow-up (BUG-257): the lowest <see cref="CrossingLimit"/> over the traffic.</summary>
        float Crossing(Vector3 pos, float v)
        {
            float limit = float.MaxValue;
            if (Traffic == null) return limit;
            var fwd = Vehicle.transform.forward;
            for (int i = 0; i < Traffic.Count; i++)
            {
                var tc = Traffic[i];
                if (tc != null) limit = Mathf.Min(limit, CrossingLimit(pos, fwd, v, tc.Crashed ? tc.transform.position : tc.Pos, tc.Forward, tc.Speed));
            }
            return limit;
        }

        /// <summary>T6 follow-up (BUG-257): crossing traffic. Each car is taken at its current speed and heading. If it and this car would
        /// come within CrossGap of each other inside CrossHorizon seconds, the result is the speed that still stops CrossMargin short of
        /// where that happens. MaxValue for a car heading within 30 degrees of this car's line (its own lane or the next, which Avoid
        /// handles), for one behind it or far away, and for one that passes clear: so it still runs an empty red light.</summary>
        public static float CrossingLimit(Vector3 pos, Vector3 fwd, float v, Vector3 otherPos, Vector3 otherFwd, float otherSpeed)
        {
            Vector3 r = otherPos - pos;
            r.y = 0f;
            fwd.y = 0f;
            if (r.sqrMagnitude > CrossRange * CrossRange || Vector3.Dot(r, fwd) < 0f) return float.MaxValue;   // far away or behind: most cars, before any square root
            otherFwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f || otherFwd.sqrMagnitude < 1e-4f) return float.MaxValue;
            fwd.Normalize();
            otherFwd.Normalize();
            if (Mathf.Abs(Vector3.Dot(otherFwd, fwd)) > 0.87f) return float.MaxValue;
            Vector3 w = otherFwd * otherSpeed - fwd * v;   // its velocity relative to this car
            float w2 = w.sqrMagnitude;
            if (w2 < 0.25f) return float.MaxValue;
            float t = -Vector3.Dot(r, w) / w2;   // when they are closest
            if (t <= 0f || t > CrossHorizon || (r + w * t).sqrMagnitude > CrossGap * CrossGap) return float.MaxValue;
            return Mathf.Sqrt(2f * ObstacleDecel * Mathf.Max(0f, v * t - CrossMargin));
        }

        /// <summary>T6 follow-up (BUG-257): crossing traffic is read this far (m) and this far ahead (s). A meeting is the two cars' centres
        /// within CrossGap m, and it stops CrossMargin m short of it.</summary>
        const float CrossRange = 150f, CrossHorizon = 4f, CrossGap = 4.5f, CrossMargin = 6f;

        bool Cast(Vector3 from, Vector3 dir, float range, out float dist, out Rigidbody other)
        {
            dist = range;
            other = null;
            int n = Physics.SphereCastNonAlloc(from, Tuning.LookRadius, dir, hits, range, VeyraLayers.WorldMask | (1 << VeyraLayers.Vehicle), QueryTriggerInteraction.Ignore);
            bool any = false;
            for (int i = 0; i < n; i++)
            {
                var h = hits[i];
                var rb = h.collider.attachedRigidbody;
                if (rb != null && (rb == Vehicle.Body || (Target != null && rb == Target.Body))) continue;
                if (h.normal.y > 0.6f || h.distance <= 0f) continue;   // the road, a ramp, or a sweep that started inside a kerb
                if (h.distance < dist) { dist = h.distance; other = rb; any = true; }
            }
            return any;
        }

        void UpdateSight(float dt, bool hasTarget)
        {
            losTimer -= dt;
            if (losTimer > 0f && !HasShot) return;   // every step while it has a shot, else at 10 Hz
            losTimer = 0.1f;
            HasLineOfSight = false;
            if (!hasTarget || DistanceToTarget > Tuning.FireRange + 30f) return;
            Vector3 from = Vehicle.transform.position + Vehicle.transform.up * 1.7f, to = Target.Body.worldCenterOfMass;
            Vector3 d = to - from;
            float len = d.magnitude;
            if (len < 1e-3f) return;
            d /= len;
            int n = Physics.RaycastNonAlloc(from, d, hits, len + 1f, VeyraLayers.CombatMask, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            Rigidbody first = null;
            for (int i = 0; i < n; i++)
            {
                var rb = hits[i].collider.attachedRigidbody;
                if (rb == Vehicle.Body) continue;
                if (hits[i].distance < best) { best = hits[i].distance; first = rb; }
            }
            HasLineOfSight = first == Target.Body;
        }

        void UpdateMode(float dt, bool hasTarget)
        {
            toggleCooldown -= dt;
            float health = Health01 != null ? Health01() : 1f;
            if (State == Mode.Evade)
            {
                evadeLeft -= dt;
                if (evadeLeft <= 0f || DistanceToTarget > 160f) State = Mode.Approach;
            }
            else if (State != Mode.Recover)
            {
                if (!evaded && health < Tuning.EvadeBelow && hasTarget)
                {
                    evaded = true;
                    State = Mode.Evade;
                    evadeLeft = Tuning.EvadeSeconds;
                    var pos = Vehicle.transform.position;
                    Vector3 away = pos - Target.transform.position;
                    away.y = 0f;
                    routeGoal = pos + (away.sqrMagnitude > 1f ? away.normalized : Vehicle.transform.forward) * 300f;
                    route.Clear();   // routed in Drive, within the one-search-a-frame budget
                    routeTimer = 0f;
                }
                else State = hasTarget && (DistanceToTarget < Tuning.EngageAlways || DistanceToTarget < Tuning.EngageRange && HasLineOfSight) ? Mode.Engage : Mode.Approach;
            }
            // turret out within reach, in again when evading; fire only with a line of sight and the target in the cone, after the reaction time
            bool armed = Armed != null && Armed();
            bool wantArmed = hasTarget && State != Mode.Evade && DistanceToTarget < 140f;
            if (armed != wantArmed && toggleCooldown <= 0f) { toggleRequest = true; toggleCooldown = 2f; }
            bool inCone = hasTarget && HasLineOfSight && DistanceToTarget <= Tuning.FireRange
                          && Vector3.Angle(Vehicle.transform.forward, Target.transform.position - Vehicle.transform.position) <= Tuning.FireConeDeg;
            inConeFor = inCone ? inConeFor + dt : 0f;
            float energy = Energy01 != null ? Energy01() : 1f;
            if (bursting && energy < Tuning.BurstStop) bursting = false;
            else if (!bursting && energy > Mathf.Lerp(Tuning.BurstStartLow, Tuning.BurstStartHigh, Skill)) bursting = true;
            HasShot = armed && State != Mode.Evade && inCone;
            Firing = HasShot && inConeFor >= Mathf.Lerp(Tuning.ReactionLow, Tuning.ReactionHigh, Skill) && bursting;
        }

        void UpdateStuck(float dt, float v, float want)
        {
            bool tryingToMove = want > 3f && thr > 0.3f;
            if (v < Tuning.StuckSpeed && tryingToMove) { stuckFor += dt; StuckSeconds += dt; }
            else if (v > 3f) { stuckFor = 0f; StuckSeconds = 0f; }
            MaxStuckSeconds = Mathf.Max(MaxStuckSeconds, StuckSeconds);
            if (stuckFor > Tuning.StuckAfter)
            {
                stuckFor = 0f;
                State = Mode.Recover;
                recoverLeft = Tuning.RecoverSeconds;
                recoverSteer = steer >= 0f ? -1f : 1f;   // reversing with the wheel the other way swings the nose clear
            }
        }

        /// <summary>The director placed the car again (a flip or a long stuck): start afresh.</summary>
        public void ResetAfterPlacement()
        {
            State = Mode.Approach;
            StuckSeconds = stuckFor = 0f;
            thr = brk = steer = 0f;
            holdFor = passLeft = overtakeLeft = 0f;
            route.Clear();
            routeTimer = 0f;
        }
    }
}
