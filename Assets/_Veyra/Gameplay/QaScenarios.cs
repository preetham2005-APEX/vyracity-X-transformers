using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using VeyraCity.AI;
using VeyraCity.Assists;
using VeyraCity.Core;
using VeyraCity.Racing;
using VeyraCity.VehiclePhysics;
using VeyraCity.World;
using VeyraCity.World.Streaming;

namespace VeyraCity.Gameplay
{
    /// <summary>
    /// P0 scripted QA scenarios for a Development player, run with no input and ending the player with an exit code
    /// (0 = ran to the end; 1 = a check failed and <c>-veyraQaStrict</c> is on; 2/3 = it could not run / timed out):
    /// <list type="bullet">
    /// <item><c>-veyraRaceStartTest N</c>: N race starts with the throttle held through the grid and countdown; logs how far the
    /// car moved before GO, and the nudges, airborne events and vertical speed of the start.</item>
    /// <item><c>-veyraShuntTest</c>: the player runs into moving traffic, a parked car and a stationary AI car at 20 / 40 / 70 km/h
    /// and 0 / 30 / 60 / 90 degrees on the Falcon Airfield runway; logs vertical speed, body rise, lifted time and wheel contacts on bodies.</item>
    /// <item><c>-veyraCameraTour</c>: every camera mode on every catalog car in a street and on the runway; a contact sheet per
    /// site, and every frame the camera is inside a static collider or within 0.2 m of its own car.</item>
    /// <item><c>-veyraTrafficRestTest</c> (P5): 60 s beside the parked cars of the steepest and of a flat kerbside slot with the
    /// bubble active (no creep, no jitter), then 12 s of half throttle queued behind a stopped traffic car (no automatic placement).</item>
    /// </list>
    /// Common: <c>-veyraQaDir dir</c> (default Logs/QA beside the build), <c>-veyraQaStrict</c>. The scenarios switch the
    /// <see cref="VehicleEventLog"/> on; their numbers are the baseline the physics cards (P1-P7) are judged against.
    /// </summary>
    public sealed class QaScenarios : MonoBehaviour
    {
        const float WatchdogSeconds = 1800f;
        const float GridDriftLimitM = 0.05f, ShuntMaxVy = 1.5f, ShuntMaxRise = 0.25f, ShuntMaxEjection = 2f;

        GameFlow gf;
        string dir;
        bool strict;
        int failed, exceptions;
        readonly StringBuilder summary = new StringBuilder();

        public static void Install(GameFlow flow, string[] args)
        {
            if (TreeHitScenario.Install(flow, args)) return;   // W2: -veyraTreeHitTest (its own file)
            if (TurretScenario.Install(flow, args)) return;   // C3: -veyraTurretTest (its own file)
            int raceStarts = 0;
            bool shunt = false, tour = false, rest = false, strict = false, picker = false;
            string dir = null;
            for (int i = 0; i < args.Length; i++)
            {
                string next = i + 1 < args.Length ? args[i + 1] : null;
                switch (args[i])
                {
                    case "-veyraRaceStartTest": raceStarts = int.TryParse(next, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? Mathf.Clamp(n, 1, 500) : 5; break;
                    case "-veyraShuntTest": shunt = true; break;
                    case "-veyraCameraTour": tour = true; break;
                    case "-veyraCarPickerTest": picker = true; break;   // C1
                    case "-veyraTrafficRestTest": rest = true; break;
                    case "-veyraQaStrict": strict = true; break;
                    case "-veyraQaDir": if (next != null) dir = next; break;
                }
            }
            if (raceStarts == 0 && !shunt && !tour && !rest && !picker) return;
            var q = flow.gameObject.AddComponent<QaScenarios>();
            q.gf = flow;
            q.strict = strict;
            q.dir = dir ?? Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "Logs", "QA");
            q.StartCoroutine(q.Run(raceStarts, shunt, tour, rest, picker));
        }

        // ------------------------------------------------------------------ plumbing
        IEnumerator Run(int raceStarts, bool shunt, bool tour, bool rest, bool picker = false)
        {
            Directory.CreateDirectory(dir);
            VehicleEventLog.Enable();
            Application.runInBackground = true;
            Application.logMessageReceived += OnLog;
            StartCoroutine(Watchdog());
            while (gf.Current == GameFlow.State.Boot) yield return null;
            Say($"start: raceStarts={raceStarts} shunt={shunt} cameraTour={tour} trafficRest={rest} carPicker={picker} quality={QualitySettings.names[QualitySettings.GetQualityLevel()]} dir={dir}");
            gf.BeginAutomatedFreeRoam(12f);
            yield return null;
            yield return null;
            if (CellStreamer.Active)
            {
                float s0 = Time.realtimeSinceStartup;
                while (!CellStreamer.Settled && Time.realtimeSinceStartup - s0 < 90f) yield return null;
            }
            if (gf.PlayerCar == null) { Finish(2, "no player car after entering free roam"); yield break; }
            if (gf.PlayerHealth != null) gf.PlayerHealth.Restore(1e6f);   // CB11: these modes measure physics; 42 shunts must not wreck the car
            if (raceStarts > 0) yield return RaceStarts(raceStarts);
            if (shunt) yield return Shunt();
            if (rest) yield return TrafficRest();
            if (tour) yield return CameraTour();
            if (picker) yield return CarPicker();
            Finish(strict && failed > 0 ? 1 : 0, null);
        }

        IEnumerator Watchdog()
        {
            yield return new WaitForSecondsRealtime(WatchdogSeconds);
            Finish(3, $"timed out after {WatchdogSeconds:0} s");
        }

        void OnLog(string message, string stack, LogType type) { if (type == LogType.Exception) exceptions++; }

        void Say(string line)
        {
            Debug.Log("[QA] " + line);
            summary.AppendLine(line);
        }

        void Check(string name, bool ok, string detail)
        {
            if (!ok) failed++;
            Say($"CHECK {name}: {(ok ? "PASS" : "FAIL")} ({detail})");
        }

        void Finish(int code, string reason)
        {
            if (reason != null) Say("ABORT: " + reason);
            Say($"done: exit {code}, {failed} failed checks, {exceptions} exceptions; vehicle events: {VehicleEventLog.Summary()}");
            try { File.WriteAllText(Path.Combine(dir, "qa_summary.txt"), summary.ToString()); } catch (Exception e) { Debug.LogWarning("[QA] could not write the summary: " + e.Message); }
            Application.logMessageReceived -= OnLog;
            Application.Quit(code);
        }

        static string F(float v) => v.ToString("0.000", CultureInfo.InvariantCulture);

        static float Ground(Vector3 p) => WorldData.GroundHeight(p + Vector3.up * 3f, p.y);

        /// <summary>The flattest 280 m of the Falcon Airfield runway: the test pad. Centre, direction.</summary>
        internal static bool FindPad(out Vector3 centre, out Vector3 along, out RoadPath road, out float sCentre)   // C3: TurretScenario uses it too
        {
            centre = Vector3.zero; along = Vector3.forward; road = null; sCentre = 0f;
            foreach (var r in WorldData.Roads) if (r.Data.id == "RWY") road = r;
            if (road == null) return false;
            var path = road.Path;
            float bestS = 150f, bestDy = float.MaxValue;
            for (float s = 150f; s < path.Length - 450f; s += 25f)
            {
                float dy = Mathf.Abs(path.PositionAt(s + 280f).y - path.PositionAt(s).y);
                if (dy < bestDy) { bestDy = dy; bestS = s; }
            }
            sCentre = bestS + 140f;
            centre = path.PositionAt(sCentre);
            along = Vector3.ProjectOnPlane(path.TangentAt(sCentre), Vector3.up).normalized;
            return true;
        }

        // ------------------------------------------------------------------ race starts
        IEnumerator RaceStarts(int n)
        {
            var races = Career.QuickRaces();
            var csv = new StringBuilder("start,race,grid_drift_m,max_vy_mps,nudges,respawns,airborne,bump_stops,teleports,went_racing,rivals,rivals_interpolated,rival_frames,rival_stalled_frames\n");
            var race = gf.GetComponent<RaceSession>();
            int badDrift = 0, nudged = 0, airborne = 0, rivalCount = 0, rivalsInterp = 0, rivalFrames = 0, rivalStalled = 0;
            float worstDrift = 0f;
            for (int i = 0; i < n; i++)
            {
                var def = races[i % Mathf.Min(8, races.Count)];
                var route = WorldData.Route(def.RouteId);
                if (route == null) continue;
                yield return CellStreamer.WaitUntilReady(route.Path.PositionAt(0f), 700f);
                gf.StartRace(def, null, null);
                CellStreamer.Focus(null);
                yield return null;
                var car = gf.PlayerCar;
                // the throttle is held from here through the grid and the countdown (the revving the lock allows)
                gf.PlayerDriver.Bind(car, new ScriptedDriver { Intent = new DriverIntent { Throttle = 1f } }, gf.Database.Casual);
                var stuck = car.GetComponent<StuckRecovery>();
                var grid = race.GridPose(Mathf.Clamp(def.Opponents, 0, 7));
                int nudges0 = stuck != null ? stuck.Prompts : 0, resp0 = stuck != null ? stuck.Respawns : 0;
                int air0 = VehicleEventLog.Count("airborne_start", car.name), bump0 = VehicleEventLog.Count("bump_stop", car.name), tp0 = VehicleEventLog.Count("teleport", car.name);
                float t0 = Time.time, drift = 0f, maxVy = 0f;
                while (race.State != RaceSession.Phase.Racing && Time.time - t0 < 15f)
                {
                    yield return new WaitForFixedUpdate();
                    var p = car.Body.position;
                    drift = Mathf.Max(drift, new Vector2(p.x - grid.position.x, p.z - grid.position.z).magnitude);
                    if (Time.time - t0 > 1f) maxVy = Mathf.Max(maxVy, Mathf.Abs(car.Body.linearVelocity.y));
                }
                bool racing = race.State == RaceSession.Phase.Racing;
                float tGo = Time.time;
                while (Time.time - tGo < 1.5f) { yield return new WaitForFixedUpdate(); maxVy = Mathf.Max(maxVy, Mathf.Abs(car.Body.linearVelocity.y)); }
                // the rivals' drawn motion: frames on which a rival moving faster than 10 m/s did not move on screen (physics steps slower than frames, no interpolation)
                var rivals = new List<VehicleController>();
                foreach (var vc in FindObjectsByType<VehicleController>()) if (vc != car && vc.isActiveAndEnabled) rivals.Add(vc);
                int interp = 0, moving = 0, stalled = 0;
                var last = new Vector3[rivals.Count];
                for (int k = 0; k < rivals.Count; k++) { if (rivals[k].Body.interpolation == RigidbodyInterpolation.Interpolate) interp++; last[k] = rivals[k].transform.position; }
                float tFrames = Time.time;
                while (Time.time - tFrames < 1.5f)
                {
                    yield return null;
                    for (int k = 0; k < rivals.Count; k++)
                    {
                        var p = rivals[k].transform.position;
                        if (rivals[k].Body.linearVelocity.sqrMagnitude > 100f) { moving++; if ((p - last[k]).sqrMagnitude < 1e-8f) stalled++; }
                        last[k] = p;
                    }
                }
                rivalCount += rivals.Count; rivalsInterp += interp; rivalFrames += moving; rivalStalled += stalled;
                int nudges = (stuck != null ? stuck.Prompts : 0) - nudges0, resp = (stuck != null ? stuck.Respawns : 0) - resp0;   // "nudges": stuck prompts since P4 (the nudge is gone)
                int air = VehicleEventLog.Count("airborne_start", car.name) - air0, bump = VehicleEventLog.Count("bump_stop", car.name) - bump0, tp = VehicleEventLog.Count("teleport", car.name) - tp0;
                Say($"race start {i + 1}/{n} {def.Id} ({def.RouteId}): moved {F(drift)} m before GO, max |vy| {F(maxVy)} m/s, nudges {nudges}, respawns {resp}, airborne {air}, bump stops {bump}, teleports {tp}, reached GO {racing}; rivals {rivals.Count} ({interp} interpolated), {stalled}/{moving} moving-rival frames did not move on screen");
                csv.AppendLine($"{i + 1},{def.Id},{F(drift)},{F(maxVy)},{nudges},{resp},{air},{bump},{tp},{racing},{rivals.Count},{interp},{moving},{stalled}");
                if (drift > GridDriftLimitM) badDrift++;
                if (nudges > 0) nudged++;
                if (air > 0) airborne++;
                worstDrift = Mathf.Max(worstDrift, drift);
            }
            File.WriteAllText(Path.Combine(dir, "race_start.csv"), csv.ToString());
            Check("race start: no movement before GO", badDrift == 0, $"{badDrift}/{n} starts moved more than {GridDriftLimitM} m, worst {F(worstDrift)} m");
            Check("race start: no stuck nudge or prompt", nudged == 0, $"{nudged}/{n} starts raised a stuck prompt");
            Check("race start: no airborne event", airborne == 0, $"{airborne}/{n} starts went airborne");
            Check("rivals: every rival interpolates", rivalsInterp == rivalCount, $"{rivalsInterp}/{rivalCount} rival bodies");
            float fps = 1f / Mathf.Max(1e-4f, Time.smoothDeltaTime), physHz = 1f / Time.fixedDeltaTime;
            if (fps > physHz * 1.1f && rivalFrames > 0)
                Check("rivals: smooth on screen", rivalStalled <= rivalFrames * 0.05f, $"{rivalStalled}/{rivalFrames} moving-rival frames did not move ({fps:0} FPS vs {physHz:0} Hz physics; about {(1f - physHz / fps) * 100f:0}% would stall without interpolation)");
            else Say($"rivals: smoothness not measurable here ({fps:0} FPS is not above the {physHz:0} Hz physics rate; run with -veyraFixedHz 50): {rivalStalled}/{rivalFrames} stalled");
        }

        // ------------------------------------------------------------------ shunts
        enum Target { Traffic, Parked, Stationary }

        sealed class ShuntRun
        {
            public bool Contact;
            public float ContactY, MaxVy, Rise, Lifted, MaxContactDv, MaxStepDvy, TargetMaxVy, TargetRise, TargetY0;
            public int Wheels, Air;

            public void Reset()
            {
                Contact = false;
                ContactY = MaxVy = Rise = Lifted = MaxContactDv = MaxStepDvy = TargetMaxVy = TargetRise = 0f;
                Wheels = Air = 0;
            }
        }

        /// <summary>
        /// Watches one shunt from the step after the start to 3 s after the first contact (8 s at most) and fills <paramref name="run"/>;
        /// <paramref name="beforeContact"/> runs every step until the contact (the junction case samples its target there).
        /// </summary>
        IEnumerator MeasureShunt(VehicleController car, Rigidbody targetBody, ShuntRun run, Action beforeContact = null)
        {
            yield return new WaitForFixedUpdate();
            int wheels0 = VehicleEventLog.Count("wheel_on_body", car.name), air0 = VehicleEventLog.Count("airborne_start", car.name);
            float tStart = Time.time, tContactSeen = -1f;
            Vector3 prevV = car.Body.linearVelocity;
            while (Time.time - tStart < 8f && (tContactSeen < 0f || Time.time - tContactSeen < 3f))
            {
                yield return new WaitForFixedUpdate();
                var rb = car.Body;
                if (!run.Contact) beforeContact?.Invoke();
                if (run.Contact && tContactSeen < 0f) tContactSeen = Time.time;
                if (run.Contact)
                {
                    run.MaxVy = Mathf.Max(run.MaxVy, Mathf.Abs(rb.linearVelocity.y));
                    run.Rise = Mathf.Max(run.Rise, rb.position.y - run.ContactY);
                    if (car.State.GroundedWheels <= 2) run.Lifted += Time.fixedDeltaTime;
                    run.MaxStepDvy = Mathf.Max(run.MaxStepDvy, Mathf.Abs(rb.linearVelocity.y - prevV.y));
                    if (targetBody != null)
                    {
                        run.TargetMaxVy = Mathf.Max(run.TargetMaxVy, Mathf.Abs(targetBody.linearVelocity.y));
                        run.TargetRise = Mathf.Max(run.TargetRise, targetBody.position.y - run.TargetY0);
                    }
                }
                prevV = rb.linearVelocity;
            }
            run.Wheels = VehicleEventLog.Count("wheel_on_body", car.name) - wheels0;
            run.Air = VehicleEventLog.Count("airborne_start", car.name) - air0;
        }

        IEnumerator Shunt()
        {
            if (!FindPad(out var pad, out var along, out var road, out float sPad)) { Say("shunt test: no RWY road, skipped"); failed++; yield break; }
            yield return CellStreamer.WaitUntilReady(pad, 700f);
            var car = gf.PlayerCar;
            var traffic = gf.GetComponentInChildren<TrafficSystem>(true);
            var parked = gf.GetComponentInChildren<ParkedCars>(true);
            if (parked != null) parked.Active = false;
            traffic.Density = 0f;   // only the cars this test places
            traffic.Active = true;
            var db = gf.Database;
            var dummyEntry = db.Cars[0].Id == gf.Save.CurrentCar && db.Cars.Length > 1 ? db.Cars[1] : db.Cars[0];

            var run = new ShuntRun();
            float wantKmh = 0f;
            Rigidbody aimAt = null;
            var driver = new ScriptedDriver { Vehicle = car };
            driver.Policy = veh =>
            {
                var intent = new DriverIntent();
                // hold the test speed until the first contact, then coast: the shunt is the contact, not a throttle input
                if (!run.Contact) intent.Throttle = Mathf.Clamp01((wantKmh / 3.6f - veh.State.Speed) * 0.3f + 0.12f);
                // the junction case steers at its target (a car on its junction curve); the runway runs drive straight
                if (aimAt != null && !run.Contact)
                {
                    Vector3 to = aimAt.position - veh.transform.position, fwd = veh.transform.forward;
                    to.y = 0f; fwd.y = 0f;
                    intent.Steer = Mathf.Clamp(Vector3.SignedAngle(fwd, to, Vector3.up) / 20f, -1f, 1f);
                }
                return intent;
            };
            gf.PlayerDriver.Bind(car, driver, db.Casual);
            car.Collided += (veh, c) =>
            {
                var other = c.collider != null ? c.collider.attachedRigidbody : null;
                if (other == null || other == veh.Body) return;
                if (!run.Contact) { run.Contact = true; run.ContactY = veh.Body.position.y; }
                run.MaxContactDv = Mathf.Max(run.MaxContactDv, c.impulse.magnitude / Mathf.Max(1f, veh.Body.mass));
            };

            var csv = new StringBuilder("target,kmh,angle_deg,contact,max_vy_mps,rise_m,lifted_s,wheels_on_bodies,max_contact_dv_mps,max_step_dvy_mps,target_max_vy_mps,target_rise_m,airborne\n");
            float worstVy = 0f, worstRise = 0f, worstEject = 0f;
            int wheelContacts = 0, noContact = 0, runs = 0;
            foreach (Target kind in new[] { Target.Traffic, Target.Parked, Target.Stationary })
                foreach (float kmh in new[] { 20f, 40f, 70f })
                    foreach (float angle in new[] { 0f, 30f, 60f, 90f })
                    {
                        run.Reset();
                        wantKmh = kmh;
                        float v = kmh / 3.6f;
                        // the player starts D metres from the impact point I, heading b = the target's heading turned by `angle`
                        Vector3 b = Quaternion.AngleAxis(angle, Vector3.up) * along;
                        float d = Mathf.Max(10f, v * 0.9f + 4f);
                        if (angle > 1f) d = Mathf.Min(d, 16f / Mathf.Sin(angle * Mathf.Deg2Rad));
                        // the traffic target starts behind the pad too (15 km/h, timed to reach it with the player): keep the two cars
                        // 8 m apart at the start. At 20 km/h, 0 deg the old timing put the player 2.5 m behind the target's centre,
                        // inside it, and the run measured the depenetration, not the shunt.
                        if (kind == Target.Traffic)
                            for (int k = 0; k < 20 && (along * (15f / 3.6f) * d / v - b * d).magnitude < 8f; k++) d += 4f;
                        float tContact = d / v;
                        // the last run left the player near the pad, where this target spawns: park it well away first, so the two
                        // never touch before the run starts
                        Vector3 park = pad + along * 120f;
                        park.y = Ground(park) + 0.45f;
                        car.ResetTo(park, Quaternion.LookRotation(along, Vector3.up));
                        yield return new WaitForFixedUpdate();
                        Vector3 spot = pad;
                        Rigidbody targetBody = null;
                        GameObject targetRoot = null;
                        float targetKmh = 0f;
                        switch (kind)
                        {
                            case Target.Traffic:
                                targetKmh = 15f;
                                var tc = traffic.SpawnQa(road, sPad - targetKmh / 3.6f * tContact, 1, 0f, targetKmh / 3.6f, runs);   // the model cycles with the run number: varied, and the same on every run
                                targetRoot = tc.gameObject;
                                targetBody = tc.GetComponent<Rigidbody>();
                                break;
                            case Target.Parked:
                                spot.y = Ground(spot);
                                targetRoot = parked != null && parked.Prefabs.Length > 0 ? parked.SpawnQa(spot, along) : null;
                                targetBody = targetRoot != null ? targetRoot.GetComponent<Rigidbody>() : null;
                                break;
                            default:
                                spot.y = Ground(spot) + 0.45f;
                                var stat = gf.QaSpawnCar(dummyEntry.Id, new Pose(spot, Quaternion.LookRotation(along)));
                                var hold = new ScriptedDriver { Intent = new DriverIntent { Brake = 1f, Handbrake = 1f } };
                                stat.gameObject.AddComponent<VehicleDriver>().Bind(stat, hold, db.AIPreset);
                                targetRoot = stat.gameObject;
                                targetBody = stat.Body;
                                break;
                        }
                        if (targetBody == null) { Say($"shunt {kind} {kmh:0} km/h {angle:0} deg: no target body, skipped"); failed++; continue; }
                        run.TargetY0 = targetBody.position.y;

                        Vector3 start = pad - b * d;
                        start.y = Ground(start) + 0.45f;
                        car.ResetTo(start, Quaternion.LookRotation(b, Vector3.up));
                        car.ForceForwardSpeed(v);
                        run.Reset();   // a touch during the placements is not the shunt
                        yield return MeasureShunt(car, targetBody, run);
                        int wheels = run.Wheels, air = run.Air;
                        Say($"shunt {kind} {kmh:0} km/h {angle:0} deg: contact {run.Contact}, max |vy| {F(run.MaxVy)} m/s, rise {F(run.Rise)} m, lifted {F(run.Lifted)} s, wheel contacts on bodies {wheels}, contact dv {F(run.MaxContactDv)} m/s, max step dvy {F(run.MaxStepDvy)} m/s, target max |vy| {F(run.TargetMaxVy)} m/s, target rise {F(run.TargetRise)} m, airborne {air}");
                        csv.AppendLine($"{kind},{kmh:0},{angle:0},{run.Contact},{F(run.MaxVy)},{F(run.Rise)},{F(run.Lifted)},{wheels},{F(run.MaxContactDv)},{F(run.MaxStepDvy)},{F(run.TargetMaxVy)},{F(run.TargetRise)},{air}");
                        runs++;
                        if (!run.Contact) noContact++;
                        worstVy = Mathf.Max(worstVy, run.MaxVy);
                        worstRise = Mathf.Max(worstRise, run.Rise);
                        worstEject = Mathf.Max(worstEject, run.MaxStepDvy);
                        wheelContacts += wheels;

                        traffic.Clear();
                        if (targetRoot != null) Destroy(targetRoot);
                        yield return new WaitForSeconds(0.3f);
                    }
            // P5 review, the junction case: a traffic car on its junction curve (crawling along it at 0.5 m/s), hit from behind at
            // 20 / 40 / 70 km/h by a player that steers at it. First with the curve kinematic (the first P5 draft: reported, not
            // judged), then dynamic (judged with the limits below, together with the runway runs).
            int junctionRuns = 0, junctionOnCurve = 0, junctionDrives = 0, junctionDrivesOk = 0;
            if (FindJunction(car.transform.position, out var jRoad))
            {
                Vector3 jEnd = jRoad.Path.PositionAt(jRoad.Path.Length), jTan = jRoad.Path.TangentAt(jRoad.Path.Length - 2f);
                jTan.y = 0f; jTan.Normalize();
                // where the player waits while each target spawns: 60 m back along the road (the last run left it at the junction,
                // and a touch there marked the next run as in contact before it began)
                Vector3 jPark = jEnd - jTan * 60f + new Vector3(jTan.z, 0f, -jTan.x) * jRoad.LaneOffset(0);
                yield return CellStreamer.WaitUntilReady(jEnd, 700f);
                jPark.y = GroundNear(jPark) + 0.45f;
                Say($"shunt junction: road {jRoad.Data.id} ({jRoad.Data.cls}) at its end s={jRoad.Path.Length:0}");
                foreach (bool dynamicJunctions in new[] { false, true })
                {
                    TrafficCar.DynamicJunctions = dynamicJunctions;
                    string label = dynamicJunctions ? "Junction" : "JunctionKinematic";
                    foreach (float kmh in new[] { 20f, 40f, 70f })
                    {
                        wantKmh = kmh;
                        float v = kmh / 3.6f;
                        car.ResetTo(jPark, Quaternion.LookRotation(jTan, Vector3.up));
                        yield return new WaitForFixedUpdate();
                        UnityEngine.Random.InitState(4242 + (int)kmh);   // BeginTurn picks the same continuation on every run
                        var tc = traffic.SpawnQa(jRoad, jRoad.Path.Length - 0.5f, 1, jRoad.LaneOffset(0), 0.5f, runs);
                        var targetBody = tc.GetComponent<Rigidbody>();
                        for (int k = 0; k < 100 && !tc.Turning && !tc.Expired; k++) yield return new WaitForFixedUpdate();
                        if (!tc.Turning) { Say($"shunt {label} {kmh:0} km/h: the target did not start a junction curve, skipped"); failed++; traffic.Clear(); continue; }
                        run.TargetY0 = targetBody.position.y;
                        Vector3 b = tc.Forward; b.y = 0f; b.Normalize();
                        Vector3 start = targetBody.position - b * Mathf.Max(10f, v * 0.9f + 4f);
                        start.y = GroundNear(start) + 0.45f;
                        car.ResetTo(start, Quaternion.LookRotation(b, Vector3.up));
                        car.ForceForwardSpeed(v);
                        run.Reset();   // a touch during the placements is not the shunt
                        aimAt = targetBody;
                        bool onCurve = false, wasDynamic = false;
                        yield return MeasureShunt(car, targetBody, run, () => { onCurve = tc.Turning; wasDynamic = tc.Dynamic; });
                        aimAt = null;
                        Say($"shunt {label} {kmh:0} km/h: contact {run.Contact} (target on its curve {onCurve}, dynamic {wasDynamic}), max |vy| {F(run.MaxVy)} m/s, rise {F(run.Rise)} m, lifted {F(run.Lifted)} s, wheel contacts on bodies {run.Wheels}, contact dv {F(run.MaxContactDv)} m/s, max step dvy {F(run.MaxStepDvy)} m/s, target max |vy| {F(run.TargetMaxVy)} m/s, target rise {F(run.TargetRise)} m, airborne {run.Air}");
                        csv.AppendLine($"{label},{kmh:0},0,{run.Contact},{F(run.MaxVy)},{F(run.Rise)},{F(run.Lifted)},{run.Wheels},{F(run.MaxContactDv)},{F(run.MaxStepDvy)},{F(run.TargetMaxVy)},{F(run.TargetRise)},{run.Air}");
                        if (dynamicJunctions)
                        {
                            junctionRuns++;
                            if (onCurve && wasDynamic) junctionOnCurve++;
                            runs++;
                            if (!run.Contact) noContact++;
                            worstVy = Mathf.Max(worstVy, run.MaxVy);
                            worstRise = Mathf.Max(worstRise, run.Rise);
                            worstEject = Mathf.Max(worstEject, run.MaxStepDvy);
                            wheelContacts += run.Wheels;
                        }
                        traffic.Clear();
                        yield return new WaitForSeconds(0.3f);
                    }
                }
                TrafficCar.DynamicJunctions = true;

                // P5 review: a dynamic car drives its junction curve at lane speed (the servo, not the kinematic curve) with the player
                // following 15 m behind, so it stays in the bubble: it must come out on the next road in its lane, not crashed
                for (int seed = 0; seed < 3; seed++)
                {
                    car.ResetTo(jPark, Quaternion.LookRotation(jTan, Vector3.up));
                    yield return new WaitForFixedUpdate();
                    UnityEngine.Random.InitState(777 + seed * 31);   // a different continuation per drive
                    var tc = traffic.SpawnQa(jRoad, jRoad.Path.Length - 45f, 1, jRoad.LaneOffset(0), 11f, runs + seed);
                    var tcBody = tc.GetComponent<Rigidbody>();
                    yield return new WaitForFixedUpdate();
                    Vector3 tf = tc.Forward; tf.y = 0f; tf.Normalize();
                    Vector3 behind = tcBody.position - tf * 15f;
                    behind.y = GroundNear(behind) + 0.45f;
                    car.ResetTo(behind, Quaternion.LookRotation(tf, Vector3.up));
                    car.ForceForwardSpeed(11f);
                    var follow = new ScriptedDriver { Vehicle = car };
                    follow.Policy = veh =>
                    {
                        Vector3 to = tcBody.position - veh.transform.position, fwd = veh.transform.forward;
                        to.y = 0f; fwd.y = 0f;
                        float gap = to.magnitude;
                        var it = new DriverIntent { Steer = Mathf.Clamp(Vector3.SignedAngle(fwd, to, Vector3.up) / 20f, -1f, 1f) };
                        if (gap > 15f) it.Throttle = Mathf.Clamp01((gap - 15f) * 0.15f + 0.1f); else it.Brake = Mathf.Clamp01((15f - gap) * 0.2f);
                        return it;
                    };
                    gf.PlayerDriver.Bind(car, follow, db.Casual);
                    bool curveSeen = false, dynamicOnCurve = true, cameOut = false;
                    float t0 = Time.time;
                    while (Time.time - t0 < 20f && !tc.Crashed && !tc.Expired)
                    {
                        yield return new WaitForFixedUpdate();
                        if (tc.Turning) { curveSeen = true; if (!tc.Dynamic) dynamicOnCurve = false; }
                        else if (curveSeen) { cameOut = true; break; }
                    }
                    bool ok = curveSeen && dynamicOnCurve && cameOut && !tc.Crashed;
                    junctionDrives++;
                    if (ok) junctionDrivesOk++;
                    Say($"junction drive {seed}: curve seen {curveSeen}, dynamic on the whole curve {dynamicOnCurve}, came out on the next road {cameOut}, crashed {tc.Crashed} ({tc.CrashReason ?? "-"}), expired {tc.Expired}, speed out {tc.Speed:0.0} m/s");
                    traffic.Clear();
                    yield return new WaitForSeconds(0.3f);
                }
                gf.PlayerDriver.Bind(car, driver, db.Casual);
            }
            else Say("shunt junction: no level CO/AR road end with a junction curve found");
            Check("shunt: junction contact on the curve with a dynamic car", junctionRuns > 0 && junctionOnCurve == junctionRuns, $"{junctionOnCurve}/{junctionRuns} runs");
            Check("junction drive: dynamic cars complete their junction curve at lane speed", junctionDrives > 0 && junctionDrivesOk == junctionDrives, $"{junctionDrivesOk}/{junctionDrives} drives");

            File.WriteAllText(Path.Combine(dir, "shunt.csv"), csv.ToString());
            Check("shunt: every run made contact", noContact == 0, $"{noContact}/{runs} runs missed the target");
            Check("shunt: player vertical speed", worstVy <= ShuntMaxVy, $"worst {F(worstVy)} m/s, limit {ShuntMaxVy}");
            Check("shunt: player body rise", worstRise <= ShuntMaxRise, $"worst {F(worstRise)} m, limit {ShuntMaxRise}");
            Check("shunt: no wheel on another body", wheelContacts == 0, $"{wheelContacts} wheel contacts on bodies");
            Check("shunt: no ejection by depenetration", worstEject <= ShuntMaxEjection, $"worst single-step vertical dv {F(worstEject)} m/s, limit {ShuntMaxEjection}");
        }

        /// <summary>
        /// The level CO/AR road end nearest to <paramref name="near"/> with a road to turn onto (the search TrafficCar.BeginTurn makes)
        /// and no signal: the junction shunt drives its target onto that curve.
        /// </summary>
        static bool FindJunction(Vector3 near, out RoadPath road)
        {
            road = null;
            var roads = WorldData.Roads;
            var hits = new List<WorldData.RoadHit>();
            var lights = TrafficLights.Instance;
            float best = float.MaxValue;
            for (int i = 0; i < roads.Count; i++)
            {
                var r = roads[i];
                var path = r.Path;
                if (path.Closed || path.Length < 80f || (r.Data.cls != "CO" && r.Data.cls != "AR")) continue;
                if (lights != null && lights.StateFor(i, 1) >= 0) continue;   // no signal pole in the way
                Vector3 end = path.PositionAt(path.Length);
                if (Mathf.Abs(path.PositionAt(path.Length - 25f).y - end.y) > 0.5f) continue;   // level
                if (r.StructureAt(path.SegmentAt(path.Length - 1f)) != StructureKind.None) continue;
                Vector3 d0 = path.TangentAt(path.Length - 2f); d0.y = 0f; d0.Normalize();
                WorldData.RoadsAt(end + d0 * 6f, -7f, 3f, hits);
                bool turnable = false;
                foreach (var h in hits)
                {
                    if (h.Road == i) continue;
                    var other = roads[h.Road].Path;
                    if (other.Closed || (h.S - 12f >= 15f && h.S - 12f <= other.Length - 15f) || (h.S + 12f >= 15f && h.S + 12f <= other.Length - 15f)) { turnable = true; break; }
                }
                if (!turnable) continue;
                float d2 = (end - near).sqrMagnitude;
                if (d2 < best) { best = d2; road = r; }
            }
            return road != null;
        }

        // ------------------------------------------------------------------ traffic at rest (P5)
        /// <summary>Ground under <paramref name="p"/> from 3 m above it (not from 30 m: a street under a deck stays the street).</summary>
        static float GroundNear(Vector3 p) =>
            Physics.Raycast(p + Vector3.up * 3f, Vector3.down, out var hit, 8f, VeyraLayers.WorldMask, QueryTriggerInteraction.Ignore) ? hit.point.y : p.y;

        IEnumerator TrafficRest()
        {
            var car = gf.PlayerCar;
            var db = gf.Database;
            var traffic = gf.GetComponentInChildren<TrafficSystem>(true);
            var parked = gf.GetComponentInChildren<ParkedCars>(true);
            var hold = new ScriptedDriver { Intent = new DriverIntent { Brake = 1f, Handbrake = 1f } };
            gf.PlayerDriver.Bind(car, hold, db.Casual);

            // (a) 60 s beside the parked cars of the steepest and of the flattest kerbside slot, the bubble active: no creep, no jitter
            if (parked == null || parked.Prefabs.Length == 0) { Say("traffic rest: no parked cars, skipped"); failed++; }
            else
            {
                parked.Active = true;
                float t0 = Time.realtimeSinceStartup;
                while (!parked.Built && Time.realtimeSinceStartup - t0 < 120f) yield return null;
                int steep = -1, flat = -1;
                for (int i = 0; i < parked.SlotCount; i++)
                {
                    if (steep < 0 || parked.SlotGrade(i) > parked.SlotGrade(steep)) steep = i;
                    if (flat < 0 || parked.SlotGrade(i) < parked.SlotGrade(flat)) flat = i;
                }
                if (steep < 0) { Say("traffic rest: no kerbside slots, skipped"); failed++; }
                else
                {
                    yield return ParkedRest(car, parked, "steepest", steep);
                    yield return ParkedRest(car, parked, "flat", flat);
                }
            }

            // (b) queued behind a stopped traffic car, then 12 s of half throttle: the toast may come, an automatic placement must not
            if (traffic == null || !FindPad(out var pad, out var along, out var road, out float sPad)) { Say("traffic rest: queue case skipped (no traffic or no runway)"); failed++; yield break; }
            if (parked != null) parked.Active = false;
            yield return CellStreamer.WaitUntilReady(pad, 700f);
            traffic.Density = 0f;
            traffic.Active = true;
            var stopped = traffic.SpawnQa(road, sPad, 1, 0f, 0f, 0);   // cruise 0: a car held by the queue ahead of it
            var stoppedBody = stopped.GetComponent<Rigidbody>();
            yield return new WaitForFixedUpdate();
            Vector3 stoppedAt = stoppedBody.position, start = stoppedAt - along * 5.6f;
            start.y = Ground(start) + 0.45f;
            car.ResetTo(start, Quaternion.LookRotation(along, Vector3.up));
            var stuck = car.GetComponent<StuckRecovery>();
            int placements0 = stuck != null ? stuck.Respawns : 0, prompts0 = stuck != null ? stuck.Prompts : 0;
            bool touched = false;
            Action<VehicleController, Collision> onHit = (veh, c) => { if (c.rigidbody == stoppedBody) touched = true; };
            car.Collided += onHit;
            var queue = new ScriptedDriver { Vehicle = car };
            // rolls up at walking pace (a gentle touch, not a shunt), then keeps half throttle on against the stopped car
            queue.Policy = veh => touched ? new DriverIntent { Throttle = 0.5f } : new DriverIntent { Throttle = Mathf.Clamp01((0.5f - veh.State.Speed) * 0.6f) };
            gf.PlayerDriver.Bind(car, queue, db.Casual);
            float t1 = Time.time;
            while (!touched && Time.time - t1 < 20f) yield return new WaitForFixedUpdate();
            Vector3 from = car.Body.position;
            float tTouch = Time.time;
            while (touched && Time.time - tTouch < 12f) yield return new WaitForFixedUpdate();
            car.Collided -= onHit;
            int placements = (stuck != null ? stuck.Respawns : 0) - placements0, prompts = (stuck != null ? stuck.Prompts : 0) - prompts0;
            Say($"traffic rest queue: contact {touched}; 12 s of half throttle: player progress {F(Vector3.Distance(car.Body.position, from))} m, the stopped car moved {F(Vector3.Distance(stoppedBody.position, stoppedAt))} m (dynamic {stopped.Dynamic}, crashed {stopped.Crashed}), prompts {prompts}, automatic placements {placements}");
            Check("queue: the player touched the stopped car", touched, touched ? "yes" : "no contact in 20 s");
            Check("queue: no automatic placement", placements == 0, $"{placements} placements (prompts {prompts})");
            Check("queue: the stopped car stays in its lane", !stopped.Crashed, stopped.Crashed ? "crashed" : "in its lane");
            gf.PlayerDriver.Bind(car, hold, db.Casual);
            traffic.Clear();
        }

        IEnumerator ParkedRest(VehicleController car, ParkedCars parked, string label, int slot)
        {
            Vector3 at = parked.SlotPosition(slot), along = parked.SlotDirection(slot);
            Vector3 left = new Vector3(-along.z, 0f, along.x);   // parked on the right of the flow: the lane is on its left
            Vector3 p = at + left * 2.8f - along * 6f;
            yield return CellStreamer.WaitUntilReady(p, 700f);
            p.y = GroundNear(p) + 0.45f;
            car.ResetTo(p, Quaternion.LookRotation(along, Vector3.up));
            yield return new WaitForSeconds(4f);   // the parked cars around spawn (0.12 s batches) and turn dynamic in the bubble
            var bodies = new List<Rigidbody>();
            foreach (var pc in FindObjectsByType<ParkedCar>(FindObjectsInactive.Exclude))
            {
                var b = pc.GetComponent<Rigidbody>();
                if (b != null && !b.isKinematic && (b.position - car.Body.position).sqrMagnitude < 26f * 26f) bodies.Add(b);
            }
            yield return new WaitForSeconds(2f);   // the last of them settle on their springs (a promoted car sinks the 2 cm it was spawned above)
            var watched = new List<(Rigidbody body, Vector3 start)>();
            foreach (var b in bodies) if (b != null) watched.Add((b, b.position));
            float maxMove = 0f, maxSpeed = 0f, tEnd = Time.time + 60f;
            while (Time.time < tEnd)
            {
                yield return new WaitForFixedUpdate();
                foreach (var (b, start) in watched)
                {
                    if (b == null) continue;
                    maxMove = Mathf.Max(maxMove, (b.position - start).magnitude);
                    maxSpeed = Mathf.Max(maxSpeed, b.linearVelocity.magnitude);
                }
            }
            float groundGrade = Mathf.Abs(GroundNear(at + along * 3f) - GroundNear(at - along * 3f)) / 6f;
            Say($"traffic rest {label}: slot at ({F(at.x)}, {F(at.z)}), road grade {parked.SlotGrade(slot) * 100f:0.0} %, ground grade {groundGrade * 100f:0.0} %, {watched.Count} dynamic parked cars within 26 m for 60 s: max move {F(maxMove)} m, max speed {F(maxSpeed)} m/s");
            Check($"parked rest ({label}): dynamic parked cars watched", watched.Count > 0, $"{watched.Count} cars");
            Check($"parked rest ({label}): no creep", maxMove < 0.05f, $"max move {F(maxMove)} m in 60 s, limit 0.05");
            Check($"parked rest ({label}): no jitter", maxSpeed < 0.05f, $"max speed {F(maxSpeed)} m/s, limit 0.05");
        }

        // ------------------------------------------------------------------ camera tour
        IEnumerator CameraTour()
        {
            var cam = FindAnyObjectByType<ChaseCamera>();
            if (cam == null) { Say("camera tour: no ChaseCamera, skipped"); failed++; yield break; }
            var camera = cam.GetComponent<Camera>();
            var street = new Pose(gf.PlayerCar.transform.position, gf.PlayerCar.transform.rotation);
            if (!FindPad(out var pad, out var along, out _, out _)) { Say("camera tour: no RWY road, pad skipped"); failed++; }
            var sites = new List<(string name, Pose pose)> { ("street", street) };
            if (pad != Vector3.zero) sites.Add(("pad", new Pose(pad, Quaternion.LookRotation(along))));
            var combat = new ScriptedCombat();
            gf.combatTrigger = combat;
            var cars = new List<CarEntry>();
            foreach (var c in gf.Database.Cars) if (c.Definition != null) cars.Add(c);
            string[] columns = { "chase", "close", "bonnet", "look_back", "chase_assault", "close_assault" };
            const int tw = 320, th = 180;
            var buf = new Collider[16];
            int staticFrames = 0, ownFrames = 0, shots = 0;
            var violations = new StringBuilder("site,car,view,static_frames,own_frames,first_static,first_own\n");
            var hoodEyes = new StringBuilder("site,car,hood_eye_y,eye_over_body_m\n");   // T5
            foreach (var site in sites)
            {
                yield return CellStreamer.WaitUntilReady(site.pose.position, 700f);
                var sheet = new Texture2D(tw * columns.Length, th * cars.Count, TextureFormat.RGB24, false);
                var small = new Texture2D(tw, th, TextureFormat.RGB24, false);
                for (int r = 0; r < cars.Count; r++)
                {
                    var pos = site.pose.position;
                    pos.y = Ground(pos) + 0.5f;
                    var car = gf.QaSwapCar(cars[r].Id, new Pose(pos, site.pose.rotation));
                    cam.LookBack = false;
                    for (int c = 0; c < columns.Length; c++)
                    {
                        string view = columns[c];
                        if (view == "chase_assault" || view == "close_assault")
                        {
                            if (gf.PlayerForm != null && gf.PlayerForm.State == VehicleTransformation.Form.Normal) combat.Toggle = true;
                        }
                        var mode = view.StartsWith("close") ? ChaseCamera.Mode.CloseChase : view == "bonnet" ? ChaseCamera.Mode.Bonnet : ChaseCamera.Mode.Chase;
                        for (int guard = 0; cam.CurrentMode != mode && guard < 4; guard++) cam.Cycle();
                        cam.LookBack = view == "look_back";
                        yield return new WaitForSeconds(view.EndsWith("assault") ? 1.4f : 0.6f);
                        int sf = 0, of = 0;
                        string firstStatic = "", firstOwn = "";
                        for (int f = 0; f < 20; f++)
                        {
                            yield return new WaitForEndOfFrame();
                            var p = camera.transform.position;
                            // within 0.2 m of the own car's colliders; inside (0.05 m of) a static collider. T5: the bonnet view sits over the
                            // visible body, inside the convex hull by design, so there "own" means less than 0.1 m over the body's render mesh
                            bool isOwn = false, isStatic = false;
                            int n;
                            if (view == "bonnet" && HoodOverBody(car, p, out float gap))
                            {
                                if (gap < 0.1f) { isOwn = true; if (firstOwn.Length == 0) firstOwn = $"body mesh {gap:0.00} m under the eye"; }
                            }
                            else
                            {
                                n = Physics.OverlapSphereNonAlloc(p, 0.2f, buf, ~0, QueryTriggerInteraction.Ignore);
                                for (int k = 0; k < n; k++)
                                    if (buf[k].attachedRigidbody == car.Body) { isOwn = true; if (firstOwn.Length == 0) firstOwn = buf[k].name; }
                            }
                            if (f == 10 && view == "bonnet") hoodEyes.AppendLine($"{site.name},{cars[r].Id},{cam.HoodEye.y:0.000},{(HoodOverBody(car, p, out float g10) ? g10.ToString("0.000") : "no body mesh")}");
                            n = Physics.OverlapSphereNonAlloc(p, 0.05f, buf, ~0, QueryTriggerInteraction.Ignore);
                            for (int k = 0; k < n; k++)
                                if (buf[k].attachedRigidbody == null) { isStatic = true; if (firstStatic.Length == 0) firstStatic = buf[k].name; }
                            if (isStatic) sf++;
                            if (isOwn) of++;
                            if (f == 10)
                            {
                                var tex = ScreenCapture.CaptureScreenshotAsTexture();
                                var rt = RenderTexture.GetTemporary(tw, th, 0);
                                Graphics.Blit(tex, rt);
                                var prev = RenderTexture.active;
                                RenderTexture.active = rt;
                                small.ReadPixels(new Rect(0, 0, tw, th), 0, 0);
                                small.Apply();
                                RenderTexture.active = prev;
                                RenderTexture.ReleaseTemporary(rt);
                                Destroy(tex);
                                sheet.SetPixels(c * tw, (cars.Count - 1 - r) * th, tw, th, small.GetPixels());
                                shots++;
                            }
                        }
                        staticFrames += sf; ownFrames += of;
                        if (sf > 0 || of > 0) violations.AppendLine($"{site.name},{cars[r].Id},{view},{sf},{of},{firstStatic},{firstOwn}");
                    }
                }
                sheet.Apply();
                File.WriteAllBytes(Path.Combine(dir, $"camera_tour_{site.name}.png"), sheet.EncodeToPNG());
                Destroy(sheet); Destroy(small);
            }
            gf.combatTrigger = null;
            File.WriteAllText(Path.Combine(dir, "camera_tour_violations.csv"), violations.ToString());
            File.WriteAllText(Path.Combine(dir, "camera_tour_hood_eyes.csv"), hoodEyes.ToString());
            File.WriteAllText(Path.Combine(dir, "camera_tour_layout.txt"), "rows (top to bottom): " + string.Join(", ", cars.ConvertAll(c => c.Id)) + "\ncolumns (left to right): " + string.Join(", ", columns) + "\n");
            Say($"camera tour: {shots} shots of {cars.Count} cars x {columns.Length} views x {sites.Count} sites");
            Check("camera tour: never inside a static collider", staticFrames == 0, $"{staticFrames} frames (20 per view)");
            Check("camera tour: never within 0.2 m of the own car (bonnet: never under 0.1 m over its visible body)", ownFrames == 0, $"{ownFrames} frames (20 per view)");
        }

        /// <summary>T5: how far <paramref name="eye"/> is over the car's visible body straight under it, m. False without a readable body mesh there.</summary>
        static bool HoodOverBody(VehicleController car, Vector3 eye, out float gap)
        {
            var t = car.transform;
            Vector3 local = t.InverseTransformPoint(eye);
            gap = 0f;
            if (!ChaseCamera.BodyTopAt(t, new Vector2(local.x, local.z), local.y + 3f, out float top)) return false;
            gap = local.y - top;
            return true;
        }

        // ------------------------------------------------------------------ C1: the free-roam car picker
        /// <summary>
        /// C1 (<c>-veyraCarPickerTest</c>): the garage's car picker lists every drivable catalog car with a real model and no box car
        /// ("All cars unlocked", on by default); a screenshot of it; then three cars the save does not own, spread over the list, are
        /// picked and driven out of the garage, 30 s each on the autopilot, with no error, exception or assert logged meanwhile.
        /// </summary>
        IEnumerator CarPicker()
        {
            var save = gf.Save;
            if (save.Cars.Count > 1 && save.Owned(save.CurrentCar) != null) save.CurrentCar = save.Cars[1].CarId;   // not the first-owned fallback, so the remembered career car is really checked
            string career0 = FreeRoamCars.CareerCar(save);
            var cars = FreeRoamCars.Picker(gf.Database.Cars, save);
            var ids = new List<string>();
            foreach (var c in cars) ids.Add(c.Id);
            int drivable = 0, boxCars = 0;
            foreach (var c in gf.Database.Cars)
            {
                if (FreeRoamCars.Drivable(c)) drivable++;
                else if (c != null && c.Model == null) boxCars++;
            }
            Say($"car picker: {cars.Count} cars (All cars unlocked {(save.Settings.AllCarsUnlocked ? "on" : "off")}, {save.Cars.Count} owned): {string.Join(", ", ids)}");
            Check("car picker: every drivable modelled car, no box car", save.Settings.AllCarsUnlocked && cars.Count == drivable && cars.TrueForAll(FreeRoamCars.Drivable),
                  $"{cars.Count} listed of {drivable} drivable; {boxCars} box cars left out");
            gf.QaOpenCarPicker();
            yield return new WaitForSecondsRealtime(2f);   // the garage, its display car and the menu settle
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, "car_picker.png"));
            yield return new WaitForSecondsRealtime(0.5f);
            var unowned = cars.FindAll(c => save.Owned(c.Id) == null);
            var picks = new List<CarEntry>();
            foreach (int i in new[] { 0, unowned.Count / 2, unowned.Count - 1 })
                if (i >= 0 && i < unowned.Count && !picks.Contains(unowned[i])) picks.Add(unowned[i]);
            Check("car picker: three cars the save does not own", picks.Count == 3, $"{picks.Count} of {unowned.Count} unowned");
            foreach (var car in picks)
            {
                int errors = 0;
                string first = null;
                void Count(string message, string stack, LogType type)
                {
                    if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
                    errors++;
                    if (first == null) first = message;
                }
                Application.logMessageReceived += Count;
                gf.QaPickAndDrive(car.Id);
                if (gf.PlayerHealth != null) gf.PlayerHealth.Restore(1e6f);   // as Run does for the first car: a knock in traffic must not wreck it
                yield return null;
                yield return null;
                var start = gf.PlayerCar != null ? gf.PlayerCar.transform.position : Vector3.zero;
                Vector3 last = start;
                float t0 = Time.realtimeSinceStartup, distance = 0f;
                bool shot = false;
                while (Time.realtimeSinceStartup - t0 < 30f)
                {
                    var p = gf.PlayerCar;
                    if (p != null)
                    {
                        var pos = p.transform.position;
                        distance += Vector3.Distance(pos, last);
                        last = pos;
                    }
                    if (!shot && Time.realtimeSinceStartup - t0 > 15f)
                    {
                        shot = true;
                        ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"drive_{car.Id}.png"));
                    }
                    yield return null;
                }
                Application.logMessageReceived -= Count;
                string driving = gf.PlayerCarId;
                Say($"car picker: {car.Id} ({car.Name}) drove {distance:0} m in 30 s on the autopilot, {errors} errors{(first != null ? $" (first: {first})" : "")}");
                Check($"car picker: the player drives {car.Id}", driving == car.Id && save.CurrentCar == car.Id, $"driving {driving}, current car {save.CurrentCar}");
                Check($"car picker: {car.Id} drove", distance > 50f, $"{distance:0} m in 30 s");
                Check($"car picker: {car.Id} without errors", errors == 0, errors == 0 ? "no error, exception or assert" : $"{errors}, first: {first}");
                if (car == picks[picks.Count - 1]) continue;   // the last car drives on into the race check
                gf.QaOpenCarPicker();   // back to the picker for the next car
                yield return new WaitForSecondsRealtime(1f);
            }
            Check("car picker: the career car is remembered", save.CareerCar == career0 && FreeRoamCars.CareerCar(save) == career0,
                  $"career car {FreeRoamCars.CareerCar(save)}, remembered {save.CareerCar}, expected {career0}");

            // the career is unchanged: a race starts in the career car, and free roam comes back in the picked car where the race car stood
            string picked = save.CurrentCar;
            var races = Career.QuickRaces();
            var route = races.Count > 0 ? WorldData.Route(races[0].RouteId) : null;
            if (route == null) { Check("car picker: a race in the career car", false, "no quick race with a route"); yield break; }
            yield return CellStreamer.WaitUntilReady(route.Path.PositionAt(0f), 700f);
            gf.StartRace(races[0], null, null);
            CellStreamer.Focus(null);
            yield return new WaitForSecondsRealtime(3f);   // the grid and the countdown
            string raceCar = gf.PlayerCarId;
            var racePos = gf.PlayerCar != null ? gf.PlayerCar.transform.position : Vector3.zero;
            Check("car picker: the race uses the career car", raceCar == career0 && save.CurrentCar == picked, $"{races[0].RouteId}: race car {raceCar}, career car {career0}; current car {save.CurrentCar}");
            gf.QaEndRace();   // Retire to free roam
            yield return null;
            yield return new WaitForFixedUpdate();
            var after = gf.PlayerCar != null ? gf.PlayerCar.transform.position : Vector3.zero;
            float moved = new Vector2(after.x - racePos.x, after.z - racePos.z).magnitude;
            Check("car picker: free roam again in the picked car, where the race car stood", gf.PlayerCarId == picked && moved < 1f && Mathf.Abs(after.y - racePos.y) < 1f,
                  $"driving {gf.PlayerCarId}, {moved:0.00} m along and {after.y - racePos.y:+0.00;-0.00} m up from the race car");
        }
    }
}
