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
            int raceStarts = 0;
            bool shunt = false, tour = false, strict = false;
            string dir = null;
            for (int i = 0; i < args.Length; i++)
            {
                string next = i + 1 < args.Length ? args[i + 1] : null;
                switch (args[i])
                {
                    case "-veyraRaceStartTest": raceStarts = int.TryParse(next, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? Mathf.Clamp(n, 1, 500) : 5; break;
                    case "-veyraShuntTest": shunt = true; break;
                    case "-veyraCameraTour": tour = true; break;
                    case "-veyraQaStrict": strict = true; break;
                    case "-veyraQaDir": if (next != null) dir = next; break;
                }
            }
            if (raceStarts == 0 && !shunt && !tour) return;
            var q = flow.gameObject.AddComponent<QaScenarios>();
            q.gf = flow;
            q.strict = strict;
            q.dir = dir ?? Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "Logs", "QA");
            q.StartCoroutine(q.Run(raceStarts, shunt, tour));
        }

        // ------------------------------------------------------------------ plumbing
        IEnumerator Run(int raceStarts, bool shunt, bool tour)
        {
            Directory.CreateDirectory(dir);
            VehicleEventLog.Enable();
            Application.runInBackground = true;
            Application.logMessageReceived += OnLog;
            StartCoroutine(Watchdog());
            while (gf.Current == GameFlow.State.Boot) yield return null;
            Say($"start: raceStarts={raceStarts} shunt={shunt} cameraTour={tour} dir={dir}");
            gf.BeginAutomatedFreeRoam(12f);
            yield return null;
            yield return null;
            if (CellStreamer.Active)
            {
                float s0 = Time.realtimeSinceStartup;
                while (!CellStreamer.Settled && Time.realtimeSinceStartup - s0 < 90f) yield return null;
            }
            if (gf.PlayerCar == null) { Finish(2, "no player car after entering free roam"); yield break; }
            if (raceStarts > 0) yield return RaceStarts(raceStarts);
            if (shunt) yield return Shunt();
            if (tour) yield return CameraTour();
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
        static bool FindPad(out Vector3 centre, out Vector3 along, out RoadPath road, out float sCentre)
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
            var driver = new ScriptedDriver { Vehicle = car };
            driver.Policy = veh =>
            {
                var intent = new DriverIntent();
                // hold the test speed until the first contact, then coast: the shunt is the contact, not a throttle input
                if (!run.Contact) intent.Throttle = Mathf.Clamp01((wantKmh / 3.6f - veh.State.Speed) * 0.3f + 0.12f);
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
                        run.Contact = false; run.ContactY = 0f; run.MaxVy = run.Rise = run.Lifted = run.MaxContactDv = run.MaxStepDvy = run.TargetMaxVy = run.TargetRise = 0f;
                        wantKmh = kmh;
                        float v = kmh / 3.6f;
                        // the player starts D metres from the impact point I, heading b = the target's heading turned by `angle`
                        Vector3 b = Quaternion.AngleAxis(angle, Vector3.up) * along;
                        float d = Mathf.Max(10f, v * 0.9f + 4f);
                        if (angle > 1f) d = Mathf.Min(d, 16f / Mathf.Sin(angle * Mathf.Deg2Rad));
                        float tContact = d / v;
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
                        yield return new WaitForFixedUpdate();
                        int wheels0 = VehicleEventLog.Count("wheel_on_body", car.name), air0 = VehicleEventLog.Count("airborne_start", car.name);
                        float tStart = Time.time, tContactSeen = -1f;
                        Vector3 prevV = car.Body.linearVelocity;
                        while (Time.time - tStart < 8f && (tContactSeen < 0f || Time.time - tContactSeen < 3f))
                        {
                            yield return new WaitForFixedUpdate();
                            var rb = car.Body;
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
                        int wheels = VehicleEventLog.Count("wheel_on_body", car.name) - wheels0, air = VehicleEventLog.Count("airborne_start", car.name) - air0;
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
            File.WriteAllText(Path.Combine(dir, "shunt.csv"), csv.ToString());
            Check("shunt: every run made contact", noContact == 0, $"{noContact}/{runs} runs missed the target");
            Check("shunt: player vertical speed", worstVy <= ShuntMaxVy, $"worst {F(worstVy)} m/s, limit {ShuntMaxVy}");
            Check("shunt: player body rise", worstRise <= ShuntMaxRise, $"worst {F(worstRise)} m, limit {ShuntMaxRise}");
            Check("shunt: no wheel on another body", wheelContacts == 0, $"{wheelContacts} wheel contacts on bodies");
            Check("shunt: no ejection by depenetration", worstEject <= ShuntMaxEjection, $"worst single-step vertical dv {F(worstEject)} m/s, limit {ShuntMaxEjection}");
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
                            // within 0.2 m of the own car's colliders; inside (0.05 m of) a static collider
                            bool isOwn = false, isStatic = false;
                            int n = Physics.OverlapSphereNonAlloc(p, 0.2f, buf, ~0, QueryTriggerInteraction.Ignore);
                            for (int k = 0; k < n; k++)
                                if (buf[k].attachedRigidbody == car.Body) { isOwn = true; if (firstOwn.Length == 0) firstOwn = buf[k].name; }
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
            File.WriteAllText(Path.Combine(dir, "camera_tour_layout.txt"), "rows (top to bottom): " + string.Join(", ", cars.ConvertAll(c => c.Id)) + "\ncolumns (left to right): " + string.Join(", ", columns) + "\n");
            Say($"camera tour: {shots} shots of {cars.Count} cars x {columns.Length} views x {sites.Count} sites");
            Check("camera tour: never inside a static collider", staticFrames == 0, $"{staticFrames} frames (20 per view)");
            Check("camera tour: never within 0.2 m of the own car", ownFrames == 0, $"{ownFrames} frames (20 per view)");
        }
    }
}
