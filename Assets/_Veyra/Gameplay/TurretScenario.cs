using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using VeyraCity.AI;
using VeyraCity.Core;
using VeyraCity.Racing;
using VeyraCity.VehiclePhysics;
using VeyraCity.World;
using VeyraCity.World.Streaming;

namespace VeyraCity.Gameplay
{
    /// <summary>
    /// C3 QA (<c>-veyraTurretTest</c>): the 360 degree roof turret on the Falcon Airfield runway, with no traffic or parked cars.
    /// Standing: four target cars stand 25 m from the car at 0 / 90 / 180 / 270 degrees from its nose. For each, the aim turns to it
    /// (the scripted mouse), the trigger is held for 1.5 s, and a screenshot is taken mid-burst (<c>turret_000.png</c> ...). Checks: the
    /// turret reaches the bearing, the camera looks along the aim, that car takes hits and the others none, and no shot leaves while a
    /// barrel crosses the car's own body. Then the lock keys: the nearest target, and the next one clockwise.
    /// Driving: the car drives down the runway at 50 km/h past three more targets, the lock key taking the nearest one every 2.4 s while
    /// it fires in bursts, so it shoots ahead, beside and behind; captured frame by frame at 30 fps game time (<c>clip_f000.png</c> ...).
    /// Writes <c>turret_test.txt</c> to <c>-veyraQaDir</c>; exits 0 when every check passes, 1 otherwise (2 = could not run).
    /// Installed by <see cref="QaScenarios.Install"/>.
    /// </summary>
    public sealed class TurretScenario : MonoBehaviour
    {
        const float Distance = 25f, FireSeconds = 1.5f, ClipSeconds = 7f, ClipFps = 30f, DriveKmh = 50f, RelockSeconds = 2.4f;
        static readonly float[] Bearings = { 0f, 90f, 180f, 270f };
        GameFlow gf;
        string dir;
        ScriptedCombat trigger;
        int failed, exceptions;
        readonly StringBuilder summary = new StringBuilder();

        public static bool Install(GameFlow flow, string[] args)
        {
            if (Array.IndexOf(args, "-veyraTurretTest") < 0) return false;
            int d = Array.IndexOf(args, "-veyraQaDir");
            var s = flow.gameObject.AddComponent<TurretScenario>();
            s.gf = flow;
            s.trigger = flow.combatTrigger = new ScriptedCombat();   // the player's weapon reads this instead of the keyboard and mouse
            s.dir = d >= 0 && d + 1 < args.Length ? args[d + 1] : Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "Logs", "QA");
            s.StartCoroutine(s.Run());
            return true;
        }

        void Say(string line) { Debug.Log("[Turret] " + line); summary.AppendLine(line); }

        void Check(string name, bool ok, string detail)
        {
            if (!ok) failed++;
            Say($"CHECK {name}: {(ok ? "PASS" : "FAIL")} ({detail})");
        }

        void Finish(int code)
        {
            Time.captureDeltaTime = 0f;
            Say($"done: {failed} failed checks, {exceptions} exceptions, exit {code}");
            try { File.WriteAllText(Path.Combine(dir, "turret_test.txt"), summary.ToString()); } catch (Exception e) { Debug.LogWarning("[Turret] " + e.Message); }
            Application.Quit(code);
        }

        static float Heading(Vector3 v) => Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;
        static float Ground(Vector3 p) => WorldData.GroundHeight(p + Vector3.up * 3f, p.y);

        /// <summary>A catalog car standing side-on at <paramref name="at"/> (a broad target), kinematic so the shots do not push it about.</summary>
        VehicleController Target(string id, Vector3 at, Vector3 facing)
        {
            at.y = Ground(at);
            var t = gf.QaSpawnCar(id, new Pose(at + Vector3.up * 0.5f, Quaternion.LookRotation(facing)));
            if (t == null) return null;
            VehiclePlacement.Place(t, at, Quaternion.LookRotation(facing));
            t.Body.isKinematic = true;
            return t;
        }

        IEnumerator Run()
        {
            Directory.CreateDirectory(dir);
            Application.runInBackground = true;
            Application.logMessageReceived += (m, st, type) => { if (type == LogType.Exception) exceptions++; };
            while (gf.Current == GameFlow.State.Boot) yield return null;
            gf.BeginAutomatedFreeRoam(12f);
            yield return null;
            yield return null;
            if (CellStreamer.Active) { float t0 = Time.realtimeSinceStartup; while (!CellStreamer.Settled && Time.realtimeSinceStartup - t0 < 90f) yield return null; }
            var car = gf.PlayerCar;
            var combat = gf.PlayerCombat;
            if (car == null || combat == null || !QaScenarios.FindPad(out var pad, out var along, out _, out _)) { Say("ABORT: no player car, no weapon or no runway"); Finish(2); yield break; }
            var traffic = gf.GetComponentInChildren<TrafficSystem>(true);
            if (traffic != null) traffic.Density = 0f;
            var parked = gf.GetComponentInChildren<ParkedCars>(true);
            if (parked != null) parked.Active = false;
            var cam = FindAnyObjectByType<ChaseCamera>();
            Vector3 start = pad - along * 110f;
            start.y = Ground(start);
            VehiclePlacement.Place(car, start, Quaternion.LookRotation(along));
            if (cam != null) cam.Cut();
            yield return CellStreamer.WaitUntilReady(pad, 300f);
            if (gf.PlayerHealth != null) gf.PlayerHealth.Restore(1e6f);
            Say($"start: runway at ({start.x:0}, {start.y:0}, {start.z:0}) facing {Heading(along):0} deg, quality {QualitySettings.names[QualitySettings.GetQualityLevel()]}, " +
                $"turret yaw limit {combat.Profile.MaxYawDeg:0} deg, traverse {combat.Profile.SlewDegPerSec:0} deg/s");
            trigger.Toggle = true;
            float deploy = 0f;
            for (; deploy < 4f && !combat.Form.IsAssault; deploy += Time.deltaTime) yield return null;
            Check("assault form", combat.Form.IsAssault, $"after {deploy:0.0} s");
            yield return new WaitForSeconds(0.5f);

            var ids = new List<string>();
            foreach (var c in gf.Database.Cars) if (FreeRoamCars.Drivable(c) && c.Id != gf.PlayerCarId) ids.Add(c.Id);
            if (ids.Count == 0) { Say("ABORT: no target cars"); Finish(2); yield break; }
            var hitsOn = new Dictionary<Rigidbody, int>();
            Action<LaserImpact> count = hit => { if (hit.Body != null) { hitsOn.TryGetValue(hit.Body, out int n); hitsOn[hit.Body] = n + 1; } };
            combat.Impact += count;

            // ---- standing: 0 / 90 / 180 / 270 degrees
            float nose = Heading(car.transform.forward);
            var targets = new List<VehicleController>();
            foreach (float b in Bearings)
            {
                var toward = Quaternion.Euler(0f, nose + b, 0f) * Vector3.forward;
                var t = Target(ids[targets.Count % ids.Count], car.transform.position + toward * Distance, Vector3.Cross(Vector3.up, toward));
                if (t != null) targets.Add(t);
            }
            Check("targets", targets.Count == Bearings.Length, $"{targets.Count} placed {Distance:0} m out");
            combat.ExtraTargets = targets;
            yield return new WaitForSeconds(0.5f);
            for (int i = 0; i < targets.Count; i++)
            {
                var tgt = targets[i];
                trigger.AimDelta = new Vector2(Mathf.DeltaAngle(Heading(combat.AimDirection), nose + Bearings[i]), 0f);
                yield return new WaitForSeconds(1.1f);   // 180 degrees at 220 deg/s, and the camera after it
                float yawError = Mathf.Abs(Mathf.DeltaAngle(combat.TurretYaw, Bearings[i]));
                hitsOn.Clear();
                int shots = combat.ShotsFired, hullShots = 0;
                bool snapped = false;
                float camError = 180f;
                trigger.Fire = true;
                for (float f = 0f; f < FireSeconds; f += Time.deltaTime)
                {
                    int s = combat.ShotsFired;
                    yield return null;
                    if (combat.ShotsFired > s && !combat.HullClearNow) hullShots++;
                    if (!snapped && f > 1f)
                    {
                        snapped = true;
                        if (cam != null) camError = Vector3.Angle(Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up), combat.AimDirection);
                        ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"turret_{Bearings[i]:000}.png"));
                    }
                }
                trigger.Fire = false;
                yield return new WaitForSeconds(0.4f);   // the last bolts land
                shots = combat.ShotsFired - shots;
                int onTarget = hitsOn.TryGetValue(tgt.Body, out int h) ? h : 0, onOthers = 0, onSelf = hitsOn.TryGetValue(car.Body, out int hs) ? hs : 0;
                foreach (var t in targets) if (t != tgt && hitsOn.TryGetValue(t.Body, out int o)) onOthers += o;
                Check($"{Bearings[i]:0} deg", yawError < 5f && onTarget >= 6 && onOthers == 0 && onSelf == 0 && hullShots == 0 && camError < 25f,
                      $"turret yaw {combat.TurretYaw:0.0} (off by {yawError:0.0}), {shots} shots, {onTarget} hits on it, {onOthers} on the others, {onSelf} on itself, " +
                      $"{hullShots} through the hull, camera {camError:0} deg off the aim");
            }

            // ---- the lock keys: the nearest target, then the next one clockwise
            yield return new WaitForSeconds(VehicleCombatSystem.AimHoldSeconds + 0.5f);   // the aim back on the nose
            trigger.LockNearest = true;
            yield return new WaitForSeconds(1f);
            var first = combat.LockedTarget;
            Check("lock key", first != null && targets.Exists(t => t.Body == first) && combat.Target == first,
                  $"locked {(first != null ? first.name : "nothing")}, tracking {(combat.Target != null ? combat.Target.name : "nothing")}");
            trigger.CycleTarget = 1;
            yield return new WaitForSeconds(1.2f);
            var second = combat.LockedTarget;
            float turn = first != null && second != null ? Mathf.DeltaAngle(Heading(first.position - car.transform.position), Heading(second.position - car.transform.position)) : 0f;
            Check("next-target key", second != null && second != first && Mathf.Abs(turn - 90f) < 20f && combat.Target == second,
                  $"locked {(second != null ? second.name : "nothing")}, {turn:0} deg clockwise from the first, turret yaw {combat.TurretYaw:0}");
            trigger.LockNearest = true;   // release
            yield return null;
            Check("lock released", combat.LockedTarget == null, "the lock key again");
            foreach (var t in targets) if (t != null) Destroy(t.gameObject);
            targets.Clear();
            yield return new WaitForSeconds(VehicleCombatSystem.AimHoldSeconds + 0.5f);

            // ---- driving: past three targets, shooting ahead, beside and behind; a frame-by-frame clip
            var right = Vector3.Cross(Vector3.up, along);
            Vector3 from = car.transform.position;
            targets.Add(Target(ids[1 % ids.Count], from + along * 35f + right * 11f, along));
            targets.Add(Target(ids[2 % ids.Count], from + along * 65f - right * 11f, -along));
            targets.Add(Target(ids[3 % ids.Count], from + along * 95f + right * 12f, right));
            targets.RemoveAll(t => t == null);
            combat.ExtraTargets = targets;
            var driver = new ScriptedDriver { Vehicle = car };
            Vector3 goal = from + along * 600f;
            driver.Policy = veh =>
            {
                var intent = new DriverIntent { Throttle = Mathf.Clamp01((DriveKmh / 3.6f - veh.State.Speed) * 0.3f + 0.12f) };
                Vector3 to = goal - veh.transform.position, fwd = veh.transform.forward;
                to.y = 0f;
                fwd.y = 0f;
                intent.Steer = Mathf.Clamp(Vector3.SignedAngle(fwd, to, Vector3.up) / 20f, -1f, 1f);
                return intent;
            };
            gf.PlayerDriver.Bind(car, driver, gf.Database.Casual);
            yield return new WaitForSeconds(2f);   // up to speed
            hitsOn.Clear();
            int clipShots = combat.ShotsFired, frame = 0, sideFrames = 0, backFrames = 0;
            float relock = 0f;
            Time.captureDeltaTime = 1f / ClipFps;
            for (float t = 0f; t < ClipSeconds; t += Time.deltaTime)
            {
                relock -= Time.deltaTime;
                if (relock <= 0f)
                {
                    relock = RelockSeconds;
                    if (combat.LockedTarget != null) { trigger.LockNearest = true; yield return null; }   // release, then the nearest now
                    trigger.LockNearest = true;
                }
                trigger.Fire = Mathf.Repeat(t, 1.6f) < 1.1f;   // bursts, so the cell lasts
                float yaw = Mathf.Abs(combat.TurretYaw);
                if (combat.TriggerHeld && yaw > 60f && yaw < 120f) sideFrames++;
                if (combat.TriggerHeld && yaw >= 120f) backFrames++;
                ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"clip_f{frame++:000}.png"));
                yield return null;
            }
            Time.captureDeltaTime = 0f;
            trigger.Fire = false;
            yield return new WaitForSeconds(0.4f);
            int landed = 0;
            foreach (var t in targets) if (t != null && hitsOn.TryGetValue(t.Body, out int n)) landed += n;
            Check("driving and shooting", sideFrames > 10 && backFrames > 10 && landed > 0,
                  $"{frame} frames at {ClipFps:0} fps, firing sideways in {sideFrames} and backwards in {backFrames}, {combat.ShotsFired - clipShots} shots, {landed} hits on the targets, " +
                  $"{car.State.Speed * 3.6f:0} km/h at the end");
            combat.Impact -= count;
            foreach (var t in targets) if (t != null) Destroy(t.gameObject);
            Check("no exceptions", exceptions == 0, $"{exceptions}");
            Finish(failed > 0 ? 1 : 0);
        }
    }
}
