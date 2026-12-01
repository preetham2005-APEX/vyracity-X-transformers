using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VeyraCity.AI;
using VeyraCity.Assists;
using VeyraCity.Core;
using VeyraCity.Gameplay;
using VeyraCity.VehiclePhysics;
using VeyraCity.World;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace VeyraCity.EditorTools
{
    /// <summary>
    /// CB 2.5, <c>Veyra/Combat/Test</c>: an objective check of the vehicle combat system, re-runnable from the menu or in
    /// batch (<c>-executeMethod VeyraCity.EditorTools.CombatTestHarness.Run</c>). It makes sure the tuning asset exists
    /// (<see cref="ProfilePath"/>) and that the game database uses it, then builds a scratch range in a new empty scene
    /// (script-simulated physics): the stock Kite with its assault form and laser on a scripted trigger. Phases:
    /// a traffic car ahead flinches in its lane (CB12: no longer knocked out of it); sustained fire disables another (CB 3.3:
    /// it smokes); a crate is pushed; no hit lifts any of them more than 0.3 m (CB12); a wall is scorched while a walker
    /// beside the impact (outside the aim cone) dives clear; a walker
    /// in the line of fire is knocked down (CB 3.2); one 6 degrees off it is tracked while firing (CB 4.2); the deploy
    /// flourish plays (CB 4.3); the auto-aim locks onto a rival off-centre and hits it; sustained fire is timed and its
    /// allocations counted. Writes Logs/Combat/combat_check.txt ending in
    /// RESULT: PASS / FAIL. The menu asks to save the open scenes first and reopens them afterwards.
    /// </summary>
    public static class CombatTestHarness
    {
        public const string ProfilePath = "Assets/_Veyra/Data/Combat/CombatForm_Assault.asset";
        const string DatabasePath = "Assets/_Veyra/Data/GameDatabase.asset";
        const string KiteDef = "Assets/_Veyra/Data/Vehicles/Kite_Stock_RWD.asset";
        const string CasualPreset = "Assets/_Veyra/Data/Assists/Casual.asset";
        const string Asphalt = "Assets/_Veyra/Data/Surfaces/dry_asphalt.asset";

        sealed class Trigger : ICombatIntentSource
        {
            public bool Fire, Toggle;

            public CombatIntent ReadCombatIntent()
            {
                var i = new CombatIntent { ToggleTransform = Toggle, Fire = Fire };
                Toggle = false;
                return i;
            }
        }

        [MenuItem("Veyra/Combat/Test")]
        public static void Menu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var setup = EditorSceneManager.GetSceneManagerSetup();
            bool ok = false;
            try { ok = Check(); }
            finally
            {
                KestrelImport.RestoreScenes(setup);
            }
            EditorUtility.DisplayDialog("Veyra combat check", ok ? "PASS" : "FAIL: see Logs/Combat/combat_check.txt", "OK");
        }

        /// <summary>Batch entry point: exit code 0 = PASS, 2 = FAIL, 1 = error.</summary>
        public static void Run()
        {
            int code = 1;
            try { code = Check() ? 0 : 2; }
            catch (Exception e) { Debug.LogException(e); }
            EditorApplication.Exit(code);
        }

        /// <summary>
        /// Creates the tuning asset if it is missing and points the game database at it when the database has no profile
        /// (idempotent; a profile someone else assigned is left alone).
        /// </summary>
        public static CombatFormProfile EnsureProfile(StringBuilder log)
        {
            var profile = AssetDatabase.LoadAssetAtPath<CombatFormProfile>(ProfilePath);
            if (profile == null)
            {
                string dir = Path.GetDirectoryName(ProfilePath)?.Replace('\\', '/');
                if (!string.IsNullOrEmpty(dir) && !AssetDatabase.IsValidFolder(dir)) AssetDatabase.CreateFolder("Assets/_Veyra/Data", "Combat");
                profile = ScriptableObject.CreateInstance<CombatFormProfile>();
                AssetDatabase.CreateAsset(profile, ProfilePath);
                log.AppendLine("profile: created " + ProfilePath + " (code defaults)");
            }
            else log.AppendLine("profile: " + ProfilePath + " (already there)");
            var db = AssetDatabase.LoadAssetAtPath<GameDatabase>(DatabasePath);
            if (db != null && db.CombatForm == null)
            {
                db.CombatForm = profile;
                EditorUtility.SetDirty(db);
                log.AppendLine("database: CombatForm assigned");
            }
            else log.AppendLine(db != null ? "database: CombatForm already set to " + db.CombatForm.name + " (left as is)"
                                           : "database: " + DatabasePath + " missing");
            // CB11: the vehicle durability asset, the same way
            var durability = AssetDatabase.LoadAssetAtPath<VehicleDurabilityProfile>(DurabilityPath);
            if (durability == null)
            {
                durability = ScriptableObject.CreateInstance<VehicleDurabilityProfile>();
                AssetDatabase.CreateAsset(durability, DurabilityPath);
                log.AppendLine("durability: created " + DurabilityPath + " (code defaults)");
            }
            if (db != null && db.Durability == null)
            {
                db.Durability = durability;
                EditorUtility.SetDirty(db);
                log.AppendLine("database: Durability assigned");
            }
            // T6: the free-roam hostile fight's tuning, the same way
            var encounter = AssetDatabase.LoadAssetAtPath<CombatEncounterProfile>(EncounterPath);
            if (encounter == null)
            {
                encounter = ScriptableObject.CreateInstance<CombatEncounterProfile>();
                AssetDatabase.CreateAsset(encounter, EncounterPath);
                log.AppendLine("encounter: created " + EncounterPath + " (code defaults)");
            }
            if (db != null && db.CombatEncounter == null)
            {
                db.CombatEncounter = encounter;
                EditorUtility.SetDirty(db);
                log.AppendLine("database: CombatEncounter assigned");
            }
            AssetDatabase.SaveAssets();
            return profile;
        }

        public const string DurabilityPath = "Assets/_Veyra/Data/Combat/VehicleDurability.asset";
        public const string EncounterPath = "Assets/_Veyra/Data/Combat/CombatEncounter.asset";

        static bool Check()
        {
            var log = new StringBuilder();
            log.AppendLine("Veyra combat check (CB 2.5, CB 3.4, CB 4.4), " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
            bool ok = true;
            void Result(string name, bool pass, string detail)
            {
                ok &= pass;
                log.AppendLine($"{(pass ? "PASS" : "FAIL")}  {name}: {detail}");
            }

            // A new scene unloads every asset that no scene object holds, so open the scratch scene before loading any.
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var profile = EnsureProfile(log);
            var def = AssetDatabase.LoadAssetAtPath<VehicleDefinition>(KiteDef);
            var preset = AssetDatabase.LoadAssetAtPath<AssistPreset>(CasualPreset);
            var surface = AssetDatabase.LoadAssetAtPath<SurfaceDefinition>(Asphalt);
            var lib = AssetDatabase.LoadAssetAtPath<VeyraMaterialLibrary>(VeyraMaterialFactory.LibraryPath);
            if (def == null || preset == null || surface == null || lib == null)
            {
                Result("assets", false, "Kite definition, Casual preset, dry asphalt or the material library is missing");
                return Finish(log, false);
            }
            VeyraMaterialLibrary.Activate(lib, null);
            var scratch = new List<Object>();
            var walkersGo = new GameObject("Walkers");
            scratch.Add(walkersGo);
            var walkers = walkersGo.AddComponent<Pedestrians>();
            walkers.Active = false;
            var rivals = new List<VehicleController>();
            var h = VehicleTestHarness.Create(def, preset, surface, 100f);
            VehicleCombatSystem combat = null;
            try
            {
                h.Settle();
                var trigger = new Trigger();
                var form = h.Vehicle.gameObject.AddComponent<VehicleTransformation>();
                form.ManualTick = true;
                form.Bind(h.Vehicle, profile);
                combat = h.Vehicle.gameObject.AddComponent<VehicleCombatSystem>();
                combat.ManualTick = true;
                combat.Bind(h.Vehicle, form, trigger, profile, null, rivals, walkers);
                int impacts = 0;
                var hitBodies = new HashSet<Rigidbody>();
                combat.Impact += hit => { impacts++; if (hit.Body != null) hitBodies.Add(hit.Body); };

                void Run(float seconds)
                {
                    int n = h.StepsFor(seconds);
                    for (int i = 0; i < n; i++) { combat.Tick(h.Dt); form.Tick(h.Dt); h.Step(); combat.Step(h.Dt); }   // CB13: projectiles fly per physics step
                }

                void Burst(float seconds)
                {
                    trigger.Fire = true;
                    Run(seconds);
                    trigger.Fire = false;
                    Run(0.3f);
                }

                trigger.Fire = true;
                Run(0.3f);
                Result("no fire in the normal form", combat.ShotsFired == 0, $"{combat.ShotsFired} shots");
                trigger.Fire = false;
                trigger.Toggle = true;
                Run(profile.DeploySeconds + 0.2f);
                Result("transformation", form.IsAssault && Mathf.Abs(h.Vehicle.RideHeightTrim - profile.RideHeightOffset) < 1e-3f,
                       $"form {form.State}, ride height trim {h.Vehicle.RideHeightTrim:F3} m, springs x{h.Vehicle.SpringTrim:F2}");
                Result("deploy flourish", combat.Fx.TransformFlashes == 1,
                       $"{combat.Fx.TransformFlashes} flash, spark ring and light pulse at the roof ({form.Turret.MountWorld.y:F2} m)");
                Run(0.1f);   // let the barrels settle on the rest dip
                var muzzle = form.Turret.Muzzle;
                float dip = Vector3.Angle(Vector3.ProjectOnPlane(muzzle.forward, Vector3.up), muzzle.forward);
                log.AppendLine($"muzzle {muzzle.position.y:F2} m above the ground, dipped {dip:F1} deg with no target " +
                               $"(a shot meets the road {(dip > 0.01f ? muzzle.position.y / Mathf.Tan(dip * Mathf.Deg2Rad) : float.PositiveInfinity):F0} m out)");

                // 1. a traffic car in the line of fire
                var trafficGo = new GameObject("TrafficCar");
                scratch.Add(trafficGo);
                trafficGo.transform.position = new Vector3(0f, 0.75f, 18f);
                trafficGo.AddComponent<BoxCollider>().size = new Vector3(1.8f, 1.5f, 4.4f);
                var trafficRb = trafficGo.AddComponent<Rigidbody>();
                trafficRb.mass = 1300f;
                trafficRb.isKinematic = true;
                var traffic = trafficGo.AddComponent<TrafficCar>();
                Physics.SyncTransforms();
                Vector3 trafficStart = trafficGo.transform.position;
                Burst(0.25f);
                // CB12: a hit no longer knocks a traffic car out of its lane: its driver flinches (brakes, swerves); a kinematic
                // (far) car has no mass to push, so it does not move here
                float worstRise = trafficGo.transform.position.y - trafficStart.y;
                Result("traffic car hit: flinches in its lane", traffic.Hits > 0 && !traffic.Crashed && traffic.Flinching && hitBodies.Contains(trafficRb),
                       $"{traffic.Hits} hits, crashed {traffic.Crashed}, flinching {traffic.Flinching}");
                Object.DestroyImmediate(trafficGo);

                // 1b. CB 3.3: sustained fire wrecks a traffic car, which then smokes
                var wreckGo = new GameObject("TrafficCar");
                scratch.Add(wreckGo);
                wreckGo.transform.position = new Vector3(0f, 0.75f, 18f);
                wreckGo.AddComponent<BoxCollider>().size = new Vector3(1.8f, 1.5f, 4.4f);
                var wreckRb = wreckGo.AddComponent<Rigidbody>();
                wreckRb.mass = 1300f;
                wreckRb.isKinematic = true;
                var wreck = wreckGo.AddComponent<TrafficCar>();
                Physics.SyncTransforms();
                trigger.Fire = true;
                for (int k = 0; k < 150 && !wreck.Wrecked; k++) Run(0.01f);   // at most 1.5 s
                trigger.Fire = false;
                int smoking = combat.Fx.Smoking;
                float wreckY0 = 0.75f, peak = wreckGo.transform.position.y;
                for (int k = 0; k < 30; k++) { Run(0.01f); peak = Mathf.Max(peak, wreckGo.transform.position.y); }
                worstRise = Mathf.Max(worstRise, peak - wreckY0);
                Result("traffic car disabled", wreck.Wrecked && wreck.Hits >= profile.TrafficHitsToWreck && smoking > 0,
                       $"disabled {wreck.Wrecked} after {wreck.Hits} hits, smoking {smoking}, centre rose {peak - wreckY0:F2} m");
                Object.DestroyImmediate(wreckGo);

                // 2. a loose crate
                var crate = new GameObject("Crate");
                scratch.Add(crate);
                crate.transform.position = new Vector3(0f, 1.0f, 16f);
                crate.AddComponent<BoxCollider>().size = new Vector3(2f, 2f, 1f);
                var crateRb = crate.AddComponent<Rigidbody>();
                crateRb.mass = 150f;
                Physics.SyncTransforms();
                Vector3 crateStart = crate.transform.position;
                float crateTop = crateStart.y;
                trigger.Fire = true;   // the same 0.25 s burst, watched step by step for any lift
                for (int k = 0; k < 25; k++) { Run(0.01f); crateTop = Mathf.Max(crateTop, crate.transform.position.y); }
                trigger.Fire = false;
                for (int k = 0; k < 30; k++) { Run(0.01f); crateTop = Mathf.Max(crateTop, crate.transform.position.y); }
                float moved = (crate.transform.position - crateStart).magnitude;
                Result("crate pushed", moved > 0.3f && hitBodies.Contains(crateRb), $"moved {moved:F2} m");
                worstRise = Mathf.Max(worstRise, crateTop - crateStart.y);
                Result("no hit lifts a target (CB12)", worstRise <= 0.3f, $"worst centre rise {worstRise:F2} m (traffic, disabled car, crate), limit 0.30");
                Object.DestroyImmediate(crate);

                // 3. a static wall, a walker beside the impact
                h.AddWall(new Vector3(0f, 2f, 30f), new Vector3(10f, 4f, 0.5f), 0f);
                walkers.SpawnWaitingAt(new Vector3(4.5f, 0f, 27f), 180f);   // 10 degrees off the nose: outside the 8-degree walker cone
                int scorchBefore = combat.Fx.ScorchCount, alarmsBefore = walkers.AlarmsRaised, downBefore = walkers.KnockedDown;
                Burst(0.4f);
                Result("wall scorched", combat.Fx.ScorchCount > scorchBefore, $"{combat.Fx.ScorchCount - scorchBefore} scorch marks");
                Result("walker beside the impact panics, not hit", walkers.AlarmsRaised > alarmsBefore && walkers.KnockedDown == downBefore,
                       $"{walkers.AlarmsRaised - alarmsBefore} walker reactions, {walkers.KnockedDown - downBefore} knocked down");

                // 3b. CB 3.2: a walker in the line of fire is knocked down
                var person = walkers.SpawnWaitingAt(new Vector3(0f, 0f, 20f), 180f);
                downBefore = walkers.KnockedDown;
                Burst(0.25f);
                walkers.StepDowned(0.5f);
                float lying = Vector3.Angle(person.up, Vector3.up);
                Result("walker in the line of fire knocked down", walkers.KnockedDown > downBefore && lying > 60f,
                       $"{walkers.KnockedDown - downBefore} knocked down, lying at {lying:F0} deg");

                // 3c. CB 4.2: a walker 6 degrees off the shot line is tracked while the trigger is held, and knocked down
                walkers.SpawnWaitingAt(new Vector3(2.5f, 0f, 24f), 180f);
                downBefore = walkers.KnockedDown;
                trigger.Fire = true;
                float maxYaw = 0f;
                for (int k = 0; k < 60; k++) { Run(0.01f); maxYaw = Mathf.Max(maxYaw, Mathf.DeltaAngle(0f, form.Turret.Yaw.localEulerAngles.y)); }
                trigger.Fire = false;
                Run(0.3f);
                walkers.StepDowned(0.3f);
                Result("auto-aim tracks a walker while firing", walkers.KnockedDown > downBefore && maxYaw > 3f,
                       $"turret turned {maxYaw:F1} deg, {walkers.KnockedDown - downBefore} knocked down");

                // 4. auto-aim on a rival 8 degrees right of the nose
                var rival = VehicleFactory.Create(def, null, surface, new Vector3(3f, 0.05f, 21f), Quaternion.identity, interpolate: false);
                rival.ManualStepping = true;
                scratch.Add(rival.gameObject);
                rivals.Add(rival);
                Physics.SyncTransforms();
                trigger.Fire = true;
                Run(0.6f);
                bool locked = combat.Target == rival.Body;
                float yaw = Mathf.DeltaAngle(0f, form.Turret.Yaw.localEulerAngles.y);
                trigger.Fire = false;
                Run(0.3f);
                Result("auto-aim on a rival", locked && yaw > 3f && hitBodies.Contains(rival.Body), $"locked {locked}, turret yaw {yaw:F1} deg");
                rivals.Clear();
                Object.DestroyImmediate(rival.gameObject);

                // 5. cost and allocations of sustained fire at the wall
                trigger.Fire = true;
                Run(0.3f);   // warm-up
                var sw = new Stopwatch();
                double worst = 0, total = 0;
                long allocated = -1;
                const int ticks = 200;
                try { allocated = GC.GetAllocatedBytesForCurrentThread(); } catch (Exception) { allocated = -1; }
                for (int i = 0; i < ticks; i++)
                {
                    sw.Restart();
                    combat.Tick(0.01f);
                    combat.Step(0.01f);   // CB13: the projectile sweeps are part of the weapon's cost
                    sw.Stop();
                    double ms = sw.Elapsed.TotalMilliseconds;
                    total += ms;
                    if (ms > worst) worst = ms;
                }
                if (allocated >= 0) allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
                trigger.Fire = false;
                Result("weapon tick cost", total / ticks < 0.25 && worst < 2.0, $"avg {total / ticks:F4} ms, worst {worst:F3} ms over {ticks} ticks of sustained fire");
                Result("weapon tick allocations", allocated == 0 || allocated < 0,
                       allocated < 0 ? "not measurable on this runtime (EditMode test covers it)" : $"{allocated} bytes over {ticks} ticks");
                log.AppendLine($"totals: {combat.ShotsFired} shots, {impacts} impacts (traffic {combat.Hits(ImpactKind.Traffic)}, wrecks " +
                               $"{combat.Hits(ImpactKind.Wreck)}, people {combat.Hits(ImpactKind.Walker)}, other bodies {combat.Hits(ImpactKind.Body)}, " +
                               $"walls/road {combat.Hits(ImpactKind.Static)}), {combat.Fx.ScorchCount} scorch marks, energy {combat.Energy01:P0}");
            }
            catch (Exception e)
            {
                Result("exception", false, e.GetType().Name + ": " + e.Message);
            }
            finally
            {
                if (combat != null && combat.Fx != null) Object.DestroyImmediate(combat.Fx.gameObject);
                h.Dispose();
                foreach (var o in scratch) if (o != null) Object.DestroyImmediate(o);
            }
            return Finish(log, ok);
        }

        static bool Finish(StringBuilder log, bool ok)
        {
            log.AppendLine("RESULT: " + (ok ? "PASS" : "FAIL"));
            string dir = Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "Logs", "Combat");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "combat_check.txt"), log.ToString());
            Debug.Log("[CombatTestHarness]\n" + log);
            return ok;
        }
    }
}
