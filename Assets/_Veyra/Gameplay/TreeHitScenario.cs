using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using VeyraCity.AI;
using VeyraCity.Core;
using VeyraCity.VehiclePhysics;
using VeyraCity.World;
using VeyraCity.World.Streaming;

namespace VeyraCity.Gameplay
{
    /// <summary>
    /// W2 QA drive (the user: "if you hit trees you stop"): <c>-veyraTreeHitTest [N]</c> drives the player car at 60 km/h into N real
    /// trees of the city (default 8: street trees, park broadleaves, forest pines, a palm, in several districts), each from a flat,
    /// clear 15 m approach (the car is set to 60 km/h at its start). Per hit: the trunk collider that stopped it (a W2 <c>Trunks_*</c> capsule), the speed 2 s later, how far
    /// the car got (never past the trunk), body rise, pitch and roll (no launch, no climbing), the crash damage, and a screenshot.
    /// Writes <c>tree_hits.csv</c> and <c>tree_hits.txt</c> to <c>-veyraQaDir</c>; exits 0 when every hit passes, 1 otherwise
    /// (2 = could not run). Installed by <see cref="QaScenarios.Install"/>.
    /// </summary>
    public sealed class TreeHitScenario : MonoBehaviour
    {
        const float Kmh = 60f, Approach = 15f, MaxRise = 0.3f, MaxTilt = 15f, StopSpeed = 2f;
        GameFlow gf;
        string dir;
        int wanted;
        readonly StringBuilder summary = new StringBuilder();

        public static bool Install(GameFlow flow, string[] args)
        {
            int i = Array.IndexOf(args, "-veyraTreeHitTest");
            if (i < 0) return false;
            int n = i + 1 < args.Length && int.TryParse(args[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int k) ? Mathf.Clamp(k, 1, 40) : 8;
            int d = Array.IndexOf(args, "-veyraQaDir");
            var s = flow.gameObject.AddComponent<TreeHitScenario>();
            s.gf = flow;
            s.wanted = n;
            s.dir = d >= 0 && d + 1 < args.Length ? args[d + 1] : Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "Logs", "QA");
            s.StartCoroutine(s.Run());
            return true;
        }

        void Say(string line) { Debug.Log("[TreeHit] " + line); summary.AppendLine(line); }

        void Finish(int code)
        {
            Say($"done: exit {code}");
            try { File.WriteAllText(Path.Combine(dir, "tree_hits.txt"), summary.ToString()); } catch (Exception e) { Debug.LogWarning("[TreeHit] " + e.Message); }
            Application.Quit(code);
        }

        static float Ground(Vector3 p) => WorldData.GroundHeight(p + Vector3.up * 3f, p.y);

        struct Candidate { public Vector3 Pos; public string Kind; public float Scale; }

        /// <summary>Tree placements by kind, in a fixed pseudo-random order spread over the city.</summary>
        static List<Candidate> Candidates()
        {
            var ipr = InstancedPropRenderer.Instance;
            var all = new List<Candidate>();
            if (ipr == null) return all;
            foreach (var cell in ipr.Cells)
            {
                if (cell.Placements == null || cell.Prototype < 0 || cell.Prototype >= ipr.Prototypes.Length) continue;
                var proto = ipr.Prototypes[cell.Prototype];
                string n = proto.Name.ToLowerInvariant();
                string kind = proto.Name == InstancedPropRenderer.StreetTreePrototype ? "street" : n.Contains("pine") ? "pine" : n.Contains("palm") ? "palm"
                            : n.Contains("deciduous") ? "broadleaf" : null;
                if (kind == null || proto.IsLamp) continue;
                for (int i = 0; i < cell.Placements.Length; i += 7)   // a sample is plenty
                {
                    var q = cell.Placements[i];
                    all.Add(new Candidate { Pos = new Vector3(q.x, q.y, q.z), Kind = kind, Scale = cell.Scales != null && i < cell.Scales.Length ? cell.Scales[i] : 1f });
                }
            }
            uint H(Vector3 p) { unchecked { uint h = (uint)Mathf.RoundToInt(p.x * 10f) * 0x9E3779B1u ^ (uint)Mathf.RoundToInt(p.z * 10f) * 0x85EBCA77u; return h ^ (h >> 15); } }
            return all.OrderBy(c => H(c.Pos)).ToList();
        }

        /// <summary>The trunk capsule (a W2 PropColliders square object) at <paramref name="tree"/>, if it has streamed in.</summary>
        static Collider TrunkAt(Vector3 tree)
        {
            var hits = Physics.OverlapSphere(tree + Vector3.up * 1f, 0.15f, VeyraLayers.WorldMask, QueryTriggerInteraction.Ignore);
            foreach (var h in hits) if (h is CapsuleCollider && h.name.StartsWith("Trunks_")) return h;
            return null;
        }

        /// <summary>A flat approach from <see cref="Approach"/> m out with nothing but the trunk in the car's way. False if none of 8 headings works.</summary>
        static bool FindApproach(Vector3 tree, Collider trunk, out Vector3 start, out Vector3 dir, StringBuilder why)
        {
            start = dir = Vector3.zero;
            float baseY = Ground(tree);
            var buf = new RaycastHit[32];
            for (int a = 0; a < 8; a++)
            {
                var d = Quaternion.AngleAxis(a * 45f, Vector3.up) * Vector3.forward;
                var s = tree - d * Approach;
                s.y = Ground(s);
                if (Mathf.Abs(s.y - baseY) > 1.2f) { why?.Append($" {a * 45}:dh {s.y - baseY:0.0}"); continue; }
                bool flat = true;
                var side = new Vector3(d.z, 0f, -d.x) * 2f;   // across the path too: a cross slope rolls the car off the line (a forest slope tipped it 32 deg)
                for (float k = 0f; k <= Approach && flat; k += 5f)
                {
                    var p = tree - d * k;
                    float g = Ground(p);
                    if (k > 0f && Mathf.Abs(g - Mathf.Lerp(baseY, s.y, k / Approach)) > 0.4f) flat = false;
                    if (Mathf.Abs(Ground(p + side) - g) > 0.5f || Mathf.Abs(Ground(p - side) - g) > 0.5f) flat = false;
                }
                if (!flat) { why?.Append($" {a * 45}:bumpy"); continue; }
                // the car's box (1.9 x 1.2 m) swept from the start to the trunk: the first thing it meets must be the trunk
                int n = Physics.BoxCastNonAlloc(s + Vector3.up * 1.0f, new Vector3(1.0f, 0.5f, 0.3f), d, buf, Quaternion.LookRotation(d), Approach + 1f,
                                                VeyraLayers.WorldMask, QueryTriggerInteraction.Ignore);
                float first = float.MaxValue; Collider firstC = null;
                for (int i = 0; i < n; i++) if (buf[i].distance > 0f && buf[i].distance < first) { first = buf[i].distance; firstC = buf[i].collider; }
                if (firstC != trunk) { why?.Append($" {a * 45}:{(firstC != null ? firstC.name + " at " + first.ToString("0.0") + " m" : "nothing")}"); continue; }
                start = s; dir = d;
                return true;
            }
            return false;
        }

        IEnumerator Run()
        {
            Directory.CreateDirectory(dir);
            Application.runInBackground = true;
            VehicleEventLog.Enable();
            while (gf.Current == GameFlow.State.Boot) yield return null;
            gf.BeginAutomatedFreeRoam(12f);
            yield return null;
            yield return null;
            if (CellStreamer.Active) { float t0 = Time.realtimeSinceStartup; while (!CellStreamer.Settled && Time.realtimeSinceStartup - t0 < 90f) yield return null; }
            var car = gf.PlayerCar;
            if (car == null) { Say("ABORT: no player car"); Finish(2); yield break; }
            var traffic = gf.GetComponentInChildren<TrafficSystem>(true);
            if (traffic != null) traffic.Density = 0f;   // only the car and the trees
            var parked = gf.GetComponentInChildren<ParkedCars>(true);
            if (parked != null) parked.Active = false;
            var health = gf.PlayerHealth;

            bool contact = false; Collider hitWith = null;
            var driver = new ScriptedDriver { Vehicle = car };
            Vector3 aim = Vector3.zero;
            driver.Policy = veh =>
            {
                var intent = new DriverIntent();
                if (contact) { intent.Handbrake = 1f; return intent; }   // not the brake: held at a standstill it engages reverse
                intent.Throttle = Mathf.Clamp01((Kmh / 3.6f - veh.State.Speed) * 0.3f + 0.12f);
                Vector3 to = aim - veh.transform.position, fwd = veh.transform.forward; to.y = 0f; fwd.y = 0f;
                intent.Steer = Mathf.Clamp(Vector3.SignedAngle(fwd, to, Vector3.up) / 20f, -1f, 1f);
                return intent;
            };
            gf.PlayerDriver.Bind(car, driver, gf.Database.Casual);
            car.Collided += (veh, c) => { if (!contact && c.collider != null && c.collider.attachedRigidbody == null && c.collider.name.StartsWith("Trunks_")) { contact = true; hitWith = c.collider; } };

            var csv = new StringBuilder("kind,tree_x,tree_y,tree_z,scale,heading_deg,trunk,contact_kmh,speed_2s_mps,past_trunk_m,rise_m,pitch_deg,roll_deg,damage,result\n");
            var perKind = new Dictionary<string, int>();
            int quotaPerKind = Mathf.Max(1, Mathf.CeilToInt(wanted / 4f)), done = 0, failed = 0, tried = 0, noTrunk = 0, noApproach = 0;
            foreach (var cand in Candidates())
            {
                if (done >= wanted || tried > 400) break;
                if (perKind.TryGetValue(cand.Kind, out int have) && have >= quotaPerKind) continue;
                tried++;
                // park the car beside the candidate so its cells stream in, then look for a way in
                var park = cand.Pos + new Vector3(0f, 0f, -40f);
                park.y = Ground(park) + 0.45f;
                car.ResetTo(park, Quaternion.identity);
                yield return CellStreamer.WaitUntilReady(cand.Pos, 300f);
                Collider trunk = null;
                for (float w = 0f; w < 3f && trunk == null; w += Time.deltaTime)   // a cell's objects wake time-sliced after it loads
                {
                    yield return new WaitForFixedUpdate();
                    trunk = TrunkAt(cand.Pos);
                }
                if (trunk == null) { noTrunk++; Say($"{cand.Kind} tree at ({cand.Pos.x:0}, {cand.Pos.y:0}, {cand.Pos.z:0}): NO trunk collider"); continue; }
                var why = noApproach < 12 ? new StringBuilder() : null;   // the first rejections, heading by heading, for the log
                if (!FindApproach(cand.Pos, trunk, out var start, out var heading, why))
                {
                    noApproach++;
                    if (why != null) Say($"{cand.Kind} tree at ({cand.Pos.x:0}, {cand.Pos.y:0}, {cand.Pos.z:0}) base {Ground(cand.Pos):0.0}: no approach -{why}");
                    continue;
                }

                if (health != null) health.Restore(0f);   // full health, no shield: the hit must cost damage
                contact = false; hitWith = null; aim = cand.Pos;
                start.y += 0.45f;
                car.ResetTo(start, Quaternion.LookRotation(heading, Vector3.up));
                yield return new WaitForFixedUpdate();
                car.ForceForwardSpeed(Kmh / 3.6f);
                float h0 = health != null ? health.Health : 0f, contactSpeed = 0f, y0 = car.Body.position.y, t = 0f;
                while (!contact && t < 4f) { contactSpeed = car.Body.linearVelocity.magnitude; y0 = car.Body.position.y; t += Time.deltaTime; yield return null; }
                float rise = 0f, pitch = 0f, roll = 0f, past = float.NegativeInfinity;
                bool shot = false;
                for (float w = 0f; w < 2f; w += Time.deltaTime)
                {
                    rise = Mathf.Max(rise, car.Body.position.y - y0);
                    var e = car.transform.eulerAngles;
                    pitch = Mathf.Max(pitch, Mathf.Abs(Mathf.DeltaAngle(0f, e.x)));
                    roll = Mathf.Max(roll, Mathf.Abs(Mathf.DeltaAngle(0f, e.z)));
                    past = Mathf.Max(past, Vector3.Dot(car.Body.position - cand.Pos, heading));
                    if (!shot && contact && w > 0.3f) { shot = true; ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"tree_hit_{done:00}_{cand.Kind}.png")); }
                    yield return null;
                }
                float after = car.Body.linearVelocity.magnitude, damage = health != null ? h0 - health.Health : 0f;
                bool ok = contact && after < StopSpeed && past < 0f && rise < MaxRise && pitch < MaxTilt && roll < MaxTilt && (health == null || damage > 0f);
                if (!ok) failed++;
                perKind[cand.Kind] = (perKind.TryGetValue(cand.Kind, out int c0) ? c0 : 0) + 1;
                float yaw = Mathf.Atan2(heading.x, heading.z) * Mathf.Rad2Deg;
                csv.AppendLine(string.Join(",", cand.Kind, cand.Pos.x.ToString("0.0", CultureInfo.InvariantCulture), cand.Pos.y.ToString("0.0", CultureInfo.InvariantCulture),
                    cand.Pos.z.ToString("0.0", CultureInfo.InvariantCulture), cand.Scale.ToString("0.00", CultureInfo.InvariantCulture), yaw.ToString("0", CultureInfo.InvariantCulture),
                    hitWith != null ? hitWith.name : "none", (contactSpeed * 3.6f).ToString("0", CultureInfo.InvariantCulture), after.ToString("0.0", CultureInfo.InvariantCulture),
                    past.ToString("0.00", CultureInfo.InvariantCulture), rise.ToString("0.00", CultureInfo.InvariantCulture), pitch.ToString("0.0", CultureInfo.InvariantCulture),
                    roll.ToString("0.0", CultureInfo.InvariantCulture), damage.ToString("0.0", CultureInfo.InvariantCulture), ok ? "PASS" : "FAIL"));
                Say($"{cand.Kind} tree at ({cand.Pos.x:0}, {cand.Pos.y:0}, {cand.Pos.z:0}) from {yaw:0} deg: contact {(contact ? hitWith.name : "none")} at {contactSpeed * 3.6f:0} km/h, "
                    + $"{after:0.0} m/s 2 s later, car centre {past:0.0} m from the trunk along the run, rise {rise:0.00} m, pitch {pitch:0.0}, roll {roll:0.0}, damage {damage:0.0} -> {(ok ? "PASS" : "FAIL")}");
                done++;
            }
            if (health != null) health.Restore(1e6f);
            try { File.WriteAllText(Path.Combine(dir, "tree_hits.csv"), csv.ToString()); } catch (Exception e) { Debug.LogWarning("[TreeHit] " + e.Message); }
            Say($"summary: {done} trees hit ({string.Join(", ", perKind.Select(kv => $"{kv.Key} {kv.Value}"))}), {failed} failed; candidates tried {tried} "
                + $"(no trunk collider {noTrunk}, no clear flat approach {noApproach})");
            Finish(done == 0 ? 2 : failed > 0 || noTrunk > 0 ? 1 : 0);
        }
    }
}
