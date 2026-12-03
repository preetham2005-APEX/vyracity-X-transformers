using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using VeyraCity.AI;
using VeyraCity.Assists;
using VeyraCity.Core;
using VeyraCity.Nitro;
using VeyraCity.Racing;
using VeyraCity.UI;
using VeyraCity.VehiclePhysics;
using VeyraCity.World;

namespace VeyraCity.Gameplay
{
    /// <summary>
    /// T6 (AI3, BUG-181): the free-roam hostile encounter. Started from the pause menu ("Fight hostiles") or by the arena test, it sends
    /// waves of hostile catalog cars (models only, never the S6 box cars) that hunt and shoot the player: each is spawned on a road out of
    /// view at least 120 m away through GameFlow's own <c>SpawnCar</c> path, with <see cref="VehicleTransformation"/>,
    /// <see cref="VehicleCombatSystem"/> (its only target is the player: no traffic, no people), <see cref="VehicleHealth"/> and a
    /// <see cref="CombatAIDriver"/>, in dark or red paint with real headlights. Waves grow in count (2 to 4) and skill. Far hostiles are
    /// taken away and sent in again nearer; flipped or stuck ones are placed back on the road; wrecks are cleared. Kills pay cash and XP
    /// through the save (kills and deaths counted there too). The player's auto-aim gets the hostile list; the HUD shows a bar over each
    /// hostile, an arrow at the screen edge for one out of view, and a wave and kill counter. A race, the garage or the menu ends it.
    /// </summary>
    public sealed class CombatEncounterDirector : MonoBehaviour
    {
        /// <summary>One hostile and its parts.</summary>
        public sealed class Hostile
        {
            public VehicleController Car;
            public VehicleHealth Health;
            public VehicleCombatSystem Combat;
            public VehicleTransformation Form;
            public CombatAIDriver Ai;
            public float FarFor, DeadFor, BadFor, UnderFire, RestHeight = -1f, MaxRise;
            public int HitsTaken;
            public bool Down, WasPassing, HardCrash;   // HardCrash: the arena counted its crash over HardCrashDv
        }

        GameFlow gf;
        TrafficSystem traffic;   // T6 follow-up (BUG-257): its cars are what a hostile yields to at a junction
        CombatEncounterProfile profile;
        CombatFormProfile weapon;
        readonly List<Hostile> hostiles = new List<Hostile>();
        readonly List<VehicleController> cars = new List<VehicleController>();      // live hostiles: the player's extra auto-aim targets
        readonly List<VehicleController> playerOnly = new List<VehicleController>(1);   // each hostile's only target
        readonly List<CarEntry> pool = new List<CarEntry>();
        VehicleHealth hookedHealth;
        int toSpawn, spawned, fixedCount;
        float spawnTimer, breakTimer = -1f, fixedSkill = -1f;

        public bool Active { get; private set; }
        public int Wave { get; private set; }
        public int Kills { get; private set; }
        public int Deaths { get; private set; }
        public IReadOnlyList<Hostile> Hostiles => hostiles;
        public CombatEncounterProfile Profile => profile;

        /// <summary>Called once by GameFlow: reads <c>-veyraCombatArenaTest seconds dir</c>; true when the arena test runs (GameFlow then drives the
        /// player on the autopilot with a scripted trigger).</summary>
        public bool Install(GameFlow flow, string[] args)
        {
            gf = flow;
            profile = gf.Database != null && gf.Database.CombatEncounter != null ? gf.Database.CombatEncounter : CombatEncounterProfile.Defaults;
            int nodes = RoadGraph.NodeCount;   // builds the road graph now, during loading, instead of a ~0.4 s hitch at the first hostile's route
            Debug.Log($"[Encounter] road graph ready: {nodes} junction nodes");
            for (int i = 0; i + 2 < args.Length; i++)
                if (args[i] == "-veyraCombatArenaTest" && float.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out var s))
                {
                    StartCoroutine(Arena(Mathf.Clamp(s, 10f, 900f), System.IO.Path.GetFullPath(args[i + 2])));
                    return true;
                }
            return false;
        }

        public void Toggle() { if (Active) End(); else Begin(); }

        /// <summary>Starts the waves; <paramref name="count"/> and <paramref name="skill"/> fix every wave's size and skill (the arena test).</summary>
        public void Begin(int count = 0, float skill = -1f)
        {
            if (Active || gf == null || gf.PlayerCar == null || gf.Current != GameFlow.State.FreeRoam) return;
            Active = true;
            traffic = gf.GetComponentInChildren<TrafficSystem>();
            fixedCount = count;
            fixedSkill = skill;
            Wave = 0;
            Kills = Deaths = 0;
            pool.Clear();
            foreach (var c in gf.Database.Cars) if (c.Model != null && c.Definition != null) pool.Add(c);   // S6: never the box cars
            if (weapon == null && gf.Database.CombatForm != null)
            {
                weapon = Instantiate(gf.Database.CombatForm);
                weapon.name = "CombatForm_Hostile";
                weapon.AutoAimConeDeg = profile.WeaponConeDeg;
                weapon.ShotsPerSecond = profile.WeaponShotsPerSecond;
                weapon.ScorchMarks = profile.WeaponScorchMarks;
            }
            var hud = gf.Hud;
            if (hud != null)
            {
                hud.HostileCount = () => cars.Count;
                hud.HostileAt = HostileForHud;
                hud.ShowToast("HOSTILES INBOUND", UIKit.Bad, 2.5f);
            }
            NextWave();
            Debug.Log($"[Encounter] started: {(count > 0 ? $"{count} hostiles a wave" : "waves")} - CombatEncounter v{profile.TuningVersion}, driver hold {profile.Driver.HoldGapLow:0}-{profile.Driver.HoldGapHigh:0} m");
        }

        public void End()
        {
            if (!Active) return;
            Active = false;
            for (int i = hostiles.Count - 1; i >= 0; i--) Despawn(hostiles[i]);
            hostiles.Clear();
            cars.Clear();
            toSpawn = 0;
            if (gf.PlayerCombat != null) gf.PlayerCombat.ExtraTargets = null;
            var hud = gf.Hud;
            if (hud != null) { hud.HostileCount = null; hud.HostileAt = null; hud.SetEncounter(false, 0, 0, 0); }
            Hook(null);
            if (gf.Save != null) SaveSystem.Save(gf.Save);
            Debug.Log($"[Encounter] ended at wave {Wave}: {Kills} kills, {Deaths} deaths");
        }

        void NextWave()
        {
            Wave++;
            toSpawn = fixedCount > 0 ? fixedCount : profile.CountFor(Wave);
            spawnTimer = 0f;
            breakTimer = -1f;
            if (gf.Hud != null && Wave > 1) gf.Hud.ShowToast($"WAVE {Wave}", UIKit.Bad, 2f);
        }

        (Vector3 point, float health01) HostileForHud(int i)
        {
            var car = cars[i];
            var h = car != null ? car.GetComponent<VehicleHealth>() : null;
            return car == null ? (Vector3.zero, 0f) : (car.transform.position + car.transform.up * 2.1f, h != null ? h.Health01 : 1f);
        }

        void OnDestroy()
        {
            if (Active) End();
            if (weapon != null) Destroy(weapon);
        }

        void Update()
        {
            if (!Active) return;
            if (gf.Current != GameFlow.State.FreeRoam || gf.PlayerCar == null) { End(); return; }   // a race, the garage or the menu
            float dt = Time.deltaTime;
            var player = gf.PlayerCar;
            if (playerOnly.Count == 0 || playerOnly[0] != player) { playerOnly.Clear(); playerOnly.Add(player); }
            if (gf.PlayerCombat != null && !ReferenceEquals(gf.PlayerCombat.ExtraTargets, cars)) gf.PlayerCombat.ExtraTargets = cars;
            if (gf.PlayerHealth != hookedHealth) Hook(gf.PlayerHealth);
            bool playerAlive = hookedHealth == null || hookedHealth.Condition != VehicleHealth.State.Destroyed;

            if (toSpawn > 0 && dt > 0f)
            {
                spawnTimer -= dt;
                if (spawnTimer <= 0f)
                {
                    spawnTimer = profile.SpawnInterval;   // one car a time: a spawn costs a frame
                    if (TrySpawn(player)) toSpawn--;
                }
            }
            cars.Clear();
            for (int i = hostiles.Count - 1; i >= 0; i--)
            {
                var h = hostiles[i];
                if (h.Car == null) { if (traffic != null) traffic.YieldTo.RemoveAll(c => c == null); hostiles.RemoveAt(i); continue; }   // destroyed from outside
                if (h.Down)   // a wreck neither aims nor fires (OnHostileDestroyed) and goes after WreckClearSeconds
                {
                    h.DeadFor += dt;
                    if (h.DeadFor > profile.WreckClearSeconds) { Despawn(h); hostiles.RemoveAt(i); }
                    continue;
                }
                h.Ai.Target = playerAlive ? player : null;
                float d = Vector3.Distance(h.Car.transform.position, player.transform.position);
                h.FarFor = d > profile.DespawnDistance ? h.FarFor + dt : 0f;
                if (h.FarFor > profile.DespawnAfter) { Despawn(h); hostiles.RemoveAt(i); toSpawn++; continue; }   // sent in again nearer
                bool bad = h.Car.transform.up.y < 0.3f || h.Ai.StuckSeconds > profile.ReplaceAfter;
                h.BadFor = bad ? h.BadFor + dt : 0f;
                if (h.BadFor > (h.Car.transform.up.y < 0.3f ? 2f : 0.5f)) Replace(h);
                if (h.Car != null) cars.Add(h.Car);   // T6 follow-up: after Replace, so the HUD never reads a despawned car
            }
            if (toSpawn == 0 && cars.Count == 0)   // T6 follow-up: the wave is cleared at its last kill, not when that wreck is cleared
            {
                if (breakTimer < 0f)
                {
                    breakTimer = profile.WaveBreakSeconds;
                    if (Wave > 0) Reward(profile.CashPerWave * Wave, profile.XpPerWave * Wave, $"WAVE {Wave} CLEARED");
                }
                breakTimer -= dt;
                if (breakTimer <= 0f) NextWave();
            }
            if (gf.Hud != null) gf.Hud.SetEncounter(true, Wave, Kills, cars.Count + toSpawn);
        }

        void Hook(VehicleHealth h)
        {
            if (hookedHealth != null) hookedHealth.Changed -= OnPlayerHealth;
            hookedHealth = h;
            if (h != null) h.Changed += OnPlayerHealth;
        }

        void OnPlayerHealth(VehicleHealth h, VehicleHealth.State s)
        {
            if (s != VehicleHealth.State.Destroyed) return;
            Deaths++;
            if (gf.Save != null) gf.Save.HostileDeaths++;
        }

        void Reward(int cash, int xp, string what)
        {
            var save = gf.Save;
            if (save == null) return;
            save.Cash += cash;
            save.Xp += xp;
            gf.UpdateWallet();
            if (gf.Hud != null) gf.Hud.ShowToast($"{what}  +{cash}", UIKit.Good, 2f);
        }

        void OnHostileDestroyed(Hostile h)
        {
            if (h.Down) return;
            h.Down = true;
            h.Ai.Target = null;   // T6 follow-up: a wreck neither aims nor fires (VehicleHealth stops only its driving)
            if (h.Combat != null) h.Combat.WeaponsFree = false;
            Kills++;
            if (gf.Save != null) gf.Save.HostileKills++;
            Reward(profile.CashPerKill * Mathf.Max(1, Wave), profile.XpPerKill * Mathf.Max(1, Wave), "HOSTILE DESTROYED");
            killLog.Add($"{h.UnderFire:0.0} s / {h.HitsTaken} hits");
            Debug.Log($"[Encounter] {h.Car.name} destroyed after {h.UnderFire:0.0} s under the player's fire, {h.HitsTaken} hits taken (skill {h.Ai.Skill:0.00})");
        }

        /// <summary>A road point out of view, at least 120 m (SpawnMin..SpawnMax) from the player and SpawnSpacing from other hostiles; the car
        /// faces along the road toward the player, in the first lane.</summary>
        bool TrySpawn(VehicleController player)
        {
            if (pool.Count == 0) return false;
            Vector3 focus = player.transform.position;
            var cam = Camera.main;
            for (int attempt = 0; attempt < 10; attempt++)
            {
                float ang = UnityEngine.Random.value * Mathf.PI * 2f, r = UnityEngine.Random.Range(profile.SpawnMin, profile.SpawnMax);
                Vector3 probe = focus + new Vector3(Mathf.Cos(ang) * r, 0f, Mathf.Sin(ang) * r);
                if (!WorldData.NearestRoad(probe, 50f, out var hit)) continue;
                var road = hit.RoadPath;
                string cls = road.Data.cls;
                if (cls == "MW" || cls == "EX" || cls == "RW" || cls == "GR") continue;   // no motorways, runways or tracks
                if (road.StructureAt(hit.Segment) != StructureKind.None || Mathf.Abs(hit.Point.y - focus.y) > 40f) continue;
                if (Vector3.Distance(hit.Point, focus) < Mathf.Max(120f, profile.SpawnMin * 0.85f)) continue;
                if (cam != null)
                {
                    var vp = cam.WorldToViewportPoint(hit.Point);
                    if (vp.z > 0f && vp.x > -0.1f && vp.x < 1.1f && vp.y > -0.1f && vp.y < 1.1f) continue;   // never pops in on screen
                }
                // iteration 3: never on top of a traffic or parked car (one spawn met a car and took a 34 m/s depenetration)
                if (Physics.CheckSphere(hit.Point + Vector3.up, SpawnClearance, 1 << VeyraLayers.Vehicle, QueryTriggerInteraction.Ignore)) continue;
                bool crowded = false;
                foreach (var o in hostiles)
                    if (o.Car != null && (o.Car.transform.position - hit.Point).sqrMagnitude < profile.SpawnSpacing * profile.SpawnSpacing) { crowded = true; break; }
                if (crowded) continue;
                Vector3 tan = hit.Tangent;
                tan.y = 0f;
                if (tan.sqrMagnitude < 1e-4f) continue;
                tan.Normalize();
                if (Vector3.Dot(tan, focus - hit.Point) < 0f) tan = -tan;
                Vector3 ground = hit.Point + new Vector3(tan.z, 0f, -tan.x) * road.LaneOffset(0);
                Spawn(player, ground, Quaternion.LookRotation(tan, Vector3.up));
                return true;
            }
            return false;
        }

        void Spawn(VehicleController player, Vector3 ground, Quaternion rot)
        {
            var db = gf.Database;
            var entry = pool[UnityEngine.Random.Range(0, pool.Count)];
            Color paint = profile.Paints != null && profile.Paints.Length > 0 ? profile.Paints[spawned % profile.Paints.Length] : Color.black;
            var car = gf.SpawnCar(entry, entry.Definition, paint, new Pose(ground + Vector3.up * 0.5f, rot), true);
            VehiclePlacement.Place(car, ground, rot);
            car.name = $"Hostile_{++spawned}_{entry.Id}";
            if (car.TryGetComponent<CarLampFX>(out var lamps)) lamps.AddRealLights();   // real headlights: they read at night
            var drv = car.gameObject.AddComponent<VehicleDriver>();
            var ai = car.gameObject.AddComponent<CombatAIDriver>();
            var nit = car.gameObject.AddComponent<NitroSystem>();
            nit.PassiveRegen = 4f;   // enough for catch-up and pass runs
            nit.Tuning = db.Nitro;
            float skill = fixedSkill >= 0f ? fixedSkill : profile.SkillFor(Wave);
            ai.Init(car, player, skill, profile.Driver, nit);
            ai.Traffic = traffic != null ? traffic.Cars : null;   // T6 follow-up (BUG-257): it slows for a car crossing its path
            if (traffic != null) traffic.YieldTo.Add(car);   // BUG-258: traffic yields to a hostile like the player, its wreck too until it is cleared
            drv.Bind(car, ai, db.AIPreset);
            nit.Bind(car, drv, null);
            nit.ResetState(60f);
            car.gameObject.AddComponent<VehicleAudio>().Bind(car, nit, false);
            car.gameObject.AddComponent<VehicleFX>().Bind(car, nit, false);
            var form = car.gameObject.AddComponent<VehicleTransformation>();
            form.Bind(car, weapon);
            var combat = car.gameObject.AddComponent<VehicleCombatSystem>();
            combat.Bind(car, form, ai, weapon, null, playerOnly, null);   // only the player: never traffic, never people
            combat.Fx.AiOwned = true;   // T6 follow-up: never the city's wreck-effect pool; its shots and servos are 3D sounds
            combat.AimErrorDeg = ai.AimErrorDeg;
            combat.SessionTag = car.name;
            combat.RequireClearShot = true;
            var health = car.gameObject.AddComponent<VehicleHealth>();
            health.Bind(db.Durability, VehicleHealth.Kind.Car, drv);   // after nitro's controls filter
            var h = new Hostile { Car = car, Health = health, Combat = combat, Form = form, Ai = ai };
            ai.Health01 = () => health.Health01;
            ai.Energy01 = () => combat.Energy01;
            ai.Armed = () => form.IsAssault;
            health.Changed += (vh, s) => { if (s == VehicleHealth.State.Destroyed) OnHostileDestroyed(h); };
            hostiles.Add(h);
            if (VehicleEventLog.Enabled) VehicleEventLog.Event("hostile", car.name, ground, $"spawned {Vector3.Distance(ground, player.transform.position):0} m from the player, skill {skill:0.00}");
        }

        /// <summary>A flipped or stuck hostile goes back onto the nearest lane, only while the player cannot see it (no teleport in view).</summary>
        void Replace(Hostile h)
        {
            var cam = Camera.main;
            if (cam != null)
            {
                Vector3 p = h.Car.transform.position;
                var vp = cam.WorldToViewportPoint(p);
                if (vp.z > 0f && vp.z < 150f && vp.x > -0.05f && vp.x < 1.05f && vp.y > -0.05f && vp.y < 1.05f) return;   // in view: wait
            }
            if (!VehiclePlacement.TryNearestLane(h.Car, h.Car.transform.position, 60f, out var ground, out var rot, out _, out _)) { h.BadFor = 0f; Despawn(h); hostiles.Remove(h); toSpawn++; return; }
            if (Physics.CheckSphere(ground + Vector3.up, SpawnClearance, (1 << VeyraLayers.Vehicle), QueryTriggerInteraction.Ignore)
                && !OnlySelf(h.Car, ground)) return;   // a car is on that spot: try again next frame
            h.BadFor = 0f;
            VehiclePlacement.Place(h.Car, ground, rot);
            h.Ai.ResetAfterPlacement();
            if (VehicleEventLog.Enabled) VehicleEventLog.Event("hostile", h.Car.name, ground, "placed back on the road (flipped or stuck)");
        }

        /// <summary>T6: no other vehicle within this distance of a spawn or a placement, m.</summary>
        const float SpawnClearance = 9f;
        static readonly Collider[] near = new Collider[16];

        /// <summary>True when the only vehicle colliders near <paramref name="at"/> are <paramref name="car"/>'s own.</summary>
        static bool OnlySelf(VehicleController car, Vector3 at)
        {
            int n = Physics.OverlapSphereNonAlloc(at + Vector3.up, SpawnClearance, near, 1 << VeyraLayers.Vehicle, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) if (near[i].attachedRigidbody != car.Body) return false;
            return true;
        }

        void Despawn(Hostile h)
        {
            if (traffic != null && h.Car != null) traffic.YieldTo.Remove(h.Car);   // BUG-258: every way a hostile leaves comes through here
            if (h.Car != null) Destroy(h.Car.gameObject);
            h.Car = null;
        }

        // ------------------------------------------------------------------ AI4: the arena test

        /// <summary>
        /// T6 (AI4) QA (<c>-veyraCombatArenaTest seconds dir</c>): the player on the autopilot with a scripted trigger (fires while the auto-aim
        /// holds a hostile inside its cone) against <see cref="CombatEncounterProfile.ArenaHostiles"/> hostiles at a fixed skill. Logs every 5 s
        /// and a summary: hits given and taken, accuracy, deaths and respawns, time to destroy each hostile, the player's survival time under one
        /// hostile's fire, shots fired without a line of sight, the highest body rise, AI stuck time and frame times; screenshots of the HUD.
        /// </summary>
        IEnumerator Arena(float seconds, string dir)
        {
            System.IO.Directory.CreateDirectory(dir);
            // T6 follow-up: the free-roam autopilot drives the Ring at race pace (126-172 km/h in the merged arena, W1's lighter traffic), past
            // the hostiles' top speed, so there was no fight; a player who fights drives at city speed
            const float PlayerCap = 22f, HardCrashDv = 8f;
            while (gf.PlayerCar == null || gf.PlayerCombat == null || gf.Current != GameFlow.State.FreeRoam || gf.combatTrigger == null) yield return null;
            var sl = gf.Database != null ? gf.Database.StreetLife : null;
            traffic = gf.GetComponentInChildren<TrafficSystem>();
            if (sl != null && traffic != null)
            {
                traffic.Density = sl.CombatTestTrafficDensity;
                var pc = gf.GetComponentInChildren<ParkedCars>();
                if (pc != null) pc.SetLevel(sl.CombatTestParkedOccupancy, sl.CombatTestParkedMax);
                Debug.Log($"[Arena] street life: traffic density {sl.CombatTestTrafficDensity:0.00}, parked occupancy {sl.CombatTestParkedOccupancy:0.00} - StreetLifeProfile v{sl.TuningVersion}");
            }
            yield return new WaitForSecondsRealtime(8f);
            var trigger = gf.combatTrigger;
            trigger.Toggle = true;
            yield return new WaitForSecondsRealtime(1.2f);
            var durability = gf.Database.Durability != null ? gf.Database.Durability : VehicleDurabilityProfile.Defaults;
            FrameCost.Reset();
            Begin(profile.ArenaHostiles, profile.ArenaSkill);
            Debug.Log($"[Arena] {profile.ArenaHostiles} hostiles at skill {profile.ArenaSkill:0.00} for {seconds:0} s; weapon damage to the player {durability.PlayerWeaponHitDamage}, " +
                      $"to hostiles {durability.CarWeaponHitDamage} (VehicleDurability v{durability.TuningVersion}); hostile cone {profile.WeaponConeDeg} deg, {profile.WeaponShotsPerSecond}/s; " +
                      $"the player's autopilot held to {PlayerCap * 3.6f:0} km/h; C3: it aims with the lock key (the nearest hostile, any direction)");
            int shotsAtHostiles = 0, hitsOnHostiles = 0, hostileShots = 0, hitsTaken = 0, noSightShots = 0, respawns = 0, snaps = 0, skip = 0, hitches = 0;
            float damageTaken = 0f, hostileFireSeconds = 0f, hostileShotSeconds = 0f, maxStuck = 0f, maxRise = 0f, playerRise = 0f, playerRest = -1f;
            var frames = new List<float>(16384);
            VehicleCombatSystem hookedCombat = null;
            VehicleHealth hookedPlayer = null;
            var hookedHostiles = new HashSet<VehicleCombatSystem>();
            bool wasDown = false;
            var stateSeconds = new float[4];
            int passRuns = 0, hardCrashes = 0;
            float worstCrash = 0f, crossingSeconds = 0f, relockIn = 0f;
            int shotsAhead = 0, shotsBeside = 0, shotsBehind = 0;   // C3: the player's shots at hostiles by turret bearing
            VehicleDriver hookedDriver = null;
            VehicleDriver.ControlsFilter cap = (ref VehicleControls c, in DriverIntent intent, float step) =>
            {
                var car = gf.PlayerCar;
                if (car == null) return;
                float over = car.State.Speed - PlayerCap;
                if (over > -2f) { c.Throttle = Mathf.Min(c.Throttle, Mathf.Clamp01(-over * 0.15f)); c.ExtraThrust = 0f; }
                if (over > 0f) c.Brake = Mathf.Max(c.Brake, Mathf.Clamp01(over * 0.2f));
            };
            Action<VehicleCombatSystem> onPlayerFired = c =>
            {
                if (!IsHostile(c.Target)) return;
                shotsAtHostiles++;
                float yaw = Mathf.Abs(c.TurretYaw);
                if (yaw >= 135f) shotsBehind++; else if (yaw >= 45f) shotsBeside++; else shotsAhead++;
            };
            Action<LaserImpact> onPlayerImpact = hit => { var h = Find(hit.Body); if (h != null) { hitsOnHostiles++; h.HitsTaken++; } };
            Action<VehicleHealth, float, Vector3> onPlayerDamaged = (vh, amount, at) => damageTaken += amount;
            Action<VehicleCombatSystem> onHostileFired = c =>
            {
                hostileShots++;
                var player = gf.PlayerCar;
                if (player == null) return;
                Vector3 from = c.Fx.LastLaunch, to = player.Body.worldCenterOfMass;
                if (!Clear(from, to, c.GetComponent<Rigidbody>(), player.Body)) noSightShots++;
            };
            Action<LaserImpact> onHostileImpact = hit => { if (gf.PlayerCar != null && hit.Body == gf.PlayerCar.Body) hitsTaken++; };
            void Snap(string label) { ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(dir, $"{snaps++:00}_{label}.png")); skip = 2; }
            float t0 = Time.realtimeSinceStartup, nextLog = 5f, nextSnap = 15f;
            bool killSnap = false, hitSnap = false, offSnap = false;
            while (Time.realtimeSinceStartup - t0 < seconds)
            {
                float t = Time.realtimeSinceStartup - t0, dt = Time.deltaTime;
                var pc = gf.PlayerCombat;
                if (pc != hookedCombat)
                {
                    if (hookedCombat != null) { hookedCombat.Fired -= onPlayerFired; hookedCombat.Impact -= onPlayerImpact; }
                    hookedCombat = pc;
                    if (pc != null) { pc.Fired += onPlayerFired; pc.Impact += onPlayerImpact; }
                }
                if (gf.PlayerHealth != hookedPlayer)
                {
                    if (hookedPlayer != null) hookedPlayer.Damaged -= onPlayerDamaged;
                    hookedPlayer = gf.PlayerHealth;
                    if (hookedPlayer != null) hookedPlayer.Damaged += onPlayerDamaged;
                }
                if (gf.PlayerDriver != hookedDriver)   // a new driver with every player car (respawns)
                {
                    if (hookedDriver != null) hookedDriver.PostProcess -= cap;
                    hookedDriver = gf.PlayerDriver;
                    if (hookedDriver != null) hookedDriver.PostProcess += cap;
                }
                foreach (var h in hostiles)
                    if (h.Combat != null && hookedHostiles.Add(h.Combat)) { h.Combat.Fired += onHostileFired; h.Combat.Impact += onHostileImpact; }
                // C3: the scripted player aims with the lock key, which takes the nearest hostile in any direction (the turret goes all the way
                // round); a lock on a traffic car (no hostile in sight) is released and taken again
                if (pc != null)
                {
                    relockIn -= dt;
                    if (relockIn <= 0f && !IsHostile(pc.LockedTarget)) { relockIn = 0.5f; trigger.LockNearest = true; }
                }
                // the scripted trigger: fire while the auto-aim holds a hostile inside its cone
                bool locked = pc != null && IsHostile(pc.Target) && pc.TryGetLock(out _, out bool inCone) && inCone;
                trigger.Fire = locked;
                var target = locked ? Find(pc.Target) : null;
                if (target != null && pc.TriggerHeld) target.UnderFire += dt;
                bool down = hookedPlayer != null && hookedPlayer.Condition == VehicleHealth.State.Destroyed;
                if (wasDown && !down) respawns++;
                wasDown = down;
                foreach (var h in hostiles)
                {
                    if (h.Car == null) continue;
                    if (h.Health != null)
                    {
                        if (!h.HardCrash && h.Health.MaxCrashDv > HardCrashDv) { h.HardCrash = true; hardCrashes++; }
                        worstCrash = Mathf.Max(worstCrash, h.Health.MaxCrashDv);
                    }
                    if (h.Down) continue;
                    stateSeconds[(int)h.Ai.State] += dt;
                    if (h.Ai.YieldingToCrossing) crossingSeconds += dt;
                    if (h.Ai.Passing && !h.WasPassing) passRuns++;
                    h.WasPassing = h.Ai.Passing;
                    if (h.Ai.Firing) hostileFireSeconds += dt;
                    if (h.Ai.HasShot) hostileShotSeconds += dt;
                    maxStuck = Mathf.Max(maxStuck, h.Ai.MaxStuckSeconds);
                    float rise = Rise(h.Car, ref h.RestHeight);
                    h.MaxRise = Mathf.Max(h.MaxRise, rise);
                    maxRise = Mathf.Max(maxRise, rise);
                }
                if (gf.PlayerCar != null && !down) playerRise = Mathf.Max(playerRise, Rise(gf.PlayerCar, ref playerRest));
                if (skip > 0) skip--;
                else
                {
                    float ms = Time.unscaledDeltaTime * 1000f;
                    frames.Add(ms);
                    if (ms > 50f && hitches++ < 12) Debug.Log($"[Arena] hitch {ms:0} ms at t={t:0.0} s, hostiles {cars.Count}, to spawn {toSpawn}");
                }
                if (!killSnap && Kills > 0) { killSnap = true; Snap("kill"); }
                else if (!hitSnap && hitsTaken > 0) { hitSnap = true; Snap("hit_taken"); }
                else if (!offSnap && OffScreenHostile()) { offSnap = true; Snap("offscreen_hostile"); }
                else if (t >= nextSnap) { nextSnap += 25f; Snap("fight"); }
                if (t >= nextLog)
                {
                    nextLog += 5f;
                    var p = gf.PlayerCar;
                    Debug.Log($"[Arena] t={t:0} s at {(p != null ? p.transform.position.ToString("F0") : "-")}, {(p != null ? p.State.SpeedKmh : 0f):0} km/h, " +
                              $"health {(hookedPlayer != null ? hookedPlayer.Health : 0f):0} | wave {Wave}, hostiles {cars.Count} ({States()}), kills {Kills}, deaths {Deaths} | " +
                              $"shots at hostiles {shotsAtHostiles}, hits {hitsOnHostiles}; hostile shots {hostileShots}, hits on the player {hitsTaken}, without sight {noSightShots}");
                }
                yield return null;
            }
            trigger.Fire = false;
            if (hookedDriver != null) hookedDriver.PostProcess -= cap;
            frames.Sort();
            float sum = 0f;
            foreach (var f in frames) sum += f;
            string ft = frames.Count == 0 ? "none" : $"avg {sum / frames.Count:0.0} ms, p99 {frames[Mathf.Min(frames.Count - 1, (int)(frames.Count * 0.99f))]:0.0} ms, max {frames[frames.Count - 1]:0.0} ms over {frames.Count} frames";
            float weaponDamage = hitsTaken * durability.PlayerWeaponHitDamage;   // the weapon's share (damageTaken includes crashes)
            // focused fire = the time a hostile had the player in its cone with a clear line (bursts and the cell's recharge pauses alike)
            float perHostileSecond = hostileShotSeconds > 0f ? weaponDamage / hostileShotSeconds : 0f;
            float survive = perHostileSecond > 0f ? durability.CarHealth / perHostileSecond : 0f;
            Debug.Log($"[Arena] summary: {seconds:0} s, {Kills} hostiles destroyed (times under fire: {KillTimes()}), player deaths {Deaths}, respawns {respawns} | " +
                      $"player: {shotsAtHostiles} shots at hostiles, {hitsOnHostiles} hits, accuracy {(shotsAtHostiles > 0 ? 100f * hitsOnHostiles / shotsAtHostiles : 0f):0} % | " +
                      $"hostiles: {hostileShots} shots, {hitsTaken} hits on the player ({(hostileShots > 0 ? 100f * hitsTaken / hostileShots : 0f):0} %), {noSightShots} without a line of sight; " +
                      $"{weaponDamage:0} weapon damage over {hostileShotSeconds:0.0} s of a hostile with a clear shot ({hostileFireSeconds:0.0} s trigger held) = the player survives {survive:0.0} s of one hostile's focused fire " +
                      $"(all damage taken {damageTaken:0}, crashes included) | " +
                      $"max body rise: hostiles {maxRise:0.00} m, player {playerRise:0.00} m | max AI stuck {maxStuck:0.0} s | hostiles with a crash over {HardCrashDv:0} m/s: {hardCrashes} (worst {worstCrash:0.0} m/s) | frames: {ft} | {snaps} screenshots in {dir}");
            Debug.Log("[Arena] " + FrameCost.Report());
            Debug.Log($"[Arena] passes {passRuns}, hostile states over time: {stateSeconds[0]:0} s approach, {stateSeconds[1]:0} s engage, {stateSeconds[2]:0} s evade, {stateSeconds[3]:0} s recover; " +
                      $"{crossingSeconds:0.0} s held back for crossing traffic; the player's shots at hostiles by turret bearing: {shotsAhead} ahead, {shotsBeside} beside, {shotsBehind} behind");
            End();
            yield return new WaitForSecondsRealtime(1f);
            Application.Quit();
        }

        string KillTimes()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var line in killLog) sb.Append(sb.Length > 0 ? ", " : "").Append(line);
            return sb.Length > 0 ? sb.ToString() : "none";
        }

        readonly List<string> killLog = new List<string>();

        string States()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var h in hostiles)
            {
                if (h.Car == null) continue;
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(h.Down ? "down" : h.Ai.State.ToString().ToLowerInvariant()).Append(h.Ai.Firing ? "*" : "");
            }
            return sb.ToString();
        }

        bool IsHostile(Rigidbody rb) => Find(rb) != null;

        Hostile Find(Rigidbody rb)
        {
            if (rb == null) return null;
            foreach (var h in hostiles) if (h.Car != null && h.Car.Body == rb) return h;
            return null;
        }

        bool OffScreenHostile()
        {
            var cam = Camera.main;
            if (cam == null) return false;
            foreach (var c in cars)
            {
                var vp = cam.WorldToViewportPoint(c.transform.position);
                if (vp.z < 0f || vp.x < 0f || vp.x > 1f) return Vector3.Distance(c.transform.position, cam.transform.position) < 90f;
            }
            return false;
        }

        static readonly RaycastHit[] sight = new RaycastHit[8];

        /// <summary>A clear line from <paramref name="from"/> to <paramref name="to"/>: the first thing hit (past the shooter's own body) is the target.</summary>
        static bool Clear(Vector3 from, Vector3 to, Rigidbody shooter, Rigidbody target)
        {
            Vector3 d = to - from;
            float len = d.magnitude;
            if (len < 1e-3f) return true;
            int n = Physics.RaycastNonAlloc(from, d / len, sight, len + 1f, VeyraCity.Core.VeyraLayers.CombatMask, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            Rigidbody first = null;
            for (int i = 0; i < n; i++)
            {
                var rb = sight[i].collider.attachedRigidbody;
                if (rb != null && rb == shooter) continue;
                if (sight[i].distance < best) { best = sight[i].distance; first = rb; }
            }
            return first == target;
        }

        /// <summary>How far the car's centre of mass is above its resting height over the ground under it, m (the first grounded sample is the rest).</summary>
        static float Rise(VehicleController car, ref float rest)
        {
            Vector3 com = car.Body.worldCenterOfMass;
            float ground = WorldData.GroundHeight(com, com.y - 1f);
            float above = com.y - ground;
            if (rest < 0f) { if (car.State.GroundedWheels == 4) rest = above; return 0f; }
            return Mathf.Max(0f, above - rest);
        }
    }
}
