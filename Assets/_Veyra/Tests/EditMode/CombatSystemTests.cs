using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools.Constraints;
using VeyraCity.Gameplay;
using Is = UnityEngine.TestTools.Constraints.Is;   // Unity's Is extends NUnit's with AllocatingGCMemory
using Object = UnityEngine.Object;

namespace VeyraCity.Tests
{
    /// <summary>
    /// CB 2.3: the laser weapon (<see cref="VehicleCombatSystem"/>) on the stock Kite in the script-simulated harness,
    /// driven by a fake trigger: fire rate and the energy cell, aim angles, no shots outside the assault form, a shot
    /// pushes a loose body and scorches a wall, and sustained fire allocates nothing. CB 4.3: deploying plays the flourish
    /// once at the roof.
    /// </summary>
    public class CombatSystemTests
    {
        [Test]
        public void WeaponState_FiresAtTheRate_RunsDry_ThenRecharges()
        {
            var p = ScriptableObject.CreateInstance<CombatFormProfile>();
            var w = CombatMath.WeaponState.Full(p);
            const float dt = 0.01f;
            int shots = 0;
            for (int i = 0; i < 200; i++) { w.Tick(dt, p); if (w.TryFire(p)) shots++; }   // trigger held 2 s
            Assert.AreEqual(p.ShotsPerSecond * 2f, shots, 1.01f, "fire rate");
            for (int i = 0; i < 150; i++) { w.Tick(dt, p); if (w.TryFire(p)) shots++; }   // held 1.5 s more
            Assert.AreEqual(Mathf.FloorToInt(p.EnergyMax / p.EnergyPerShot), shots, "a full cell is worth this many shots, no recharge while firing");
            Assert.Less(w.Energy, p.EnergyPerShot, "dry");
            float dry = w.Energy;
            while (w.SinceShot + dt < p.RegenDelaySeconds) w.Tick(dt, p);   // trigger released: the pause after the last shot
            Assert.AreEqual(dry, w.Energy, 1e-5f, "no recharge during the pause");
            for (int i = 0; i < Mathf.RoundToInt(1f / dt); i++) w.Tick(dt, p);
            Assert.AreEqual(dry + p.EnergyRegenPerSecond, w.Energy, 0.5f, "then one second recharges this much");
            Object.DestroyImmediate(p);
        }

        [Test]
        public void AimAngles_PointAtTheTarget_InTheVehicleFrame()
        {
            var a = CombatMath.AimAngles(Quaternion.identity, Vector3.zero, new Vector3(0f, 0f, 10f));
            Assert.AreEqual(0f, a.x, 1e-4f);
            Assert.AreEqual(0f, a.y, 1e-4f);
            a = CombatMath.AimAngles(Quaternion.identity, Vector3.zero, new Vector3(10f, 0f, 10f));
            Assert.AreEqual(45f, a.x, 1e-3f, "to the right = positive yaw");
            a = CombatMath.AimAngles(Quaternion.identity, Vector3.zero, new Vector3(0f, 10f, 10f));
            Assert.AreEqual(-45f, a.y, 1e-3f, "above = negative pitch (Unity's sense)");
            a = CombatMath.AimAngles(Quaternion.Euler(0f, 90f, 0f), Vector3.zero, new Vector3(10f, 0f, 0f));
            Assert.AreEqual(0f, a.x, 1e-3f, "straight ahead of a car facing +X");
        }

        [Test]
        public void Weapon_FiresOnlyInTheAssaultForm()
        {
            using (var r = new CombatTestRig())
            {
                r.Trigger.Fire = true;
                r.Run(0.5f);
                Assert.AreEqual(0, r.Combat.ShotsFired, "no shots in the normal form");
                r.Deploy();
                r.Run(0.5f);
                Assert.Greater(r.Combat.ShotsFired, 2, "the assault form fires");
                Assert.Less(r.Combat.Energy01, 1f, "shots cost energy");
            }
        }

        [Test]
        public void Shot_PushesALooseBody()
        {
            using (var r = new CombatTestRig())
            {
                var box = new GameObject("Target");
                box.transform.position = new Vector3(0f, 1.5f, 15f);
                box.AddComponent<BoxCollider>().size = new Vector3(2f, 3f, 1f);
                var rb = box.AddComponent<Rigidbody>();
                rb.mass = 200f;
                Physics.SyncTransforms();
                int impacts = 0;
                r.Combat.Impact += _ => impacts++;
                r.Deploy();
                r.Trigger.Fire = true;
                r.Run(0.4f);
                r.Trigger.Fire = false;
                r.Run(0.3f);
                Assert.Greater(impacts, 0, "shots landed");
                Assert.Greater(rb.linearVelocity.z, 0.5f, "the body is pushed away from the car");
                Object.DestroyImmediate(box);
            }
        }

        [Test]
        public void Shot_OnAWall_LeavesAScorchMark()
        {
            using (var r = new CombatTestRig())
            {
                r.H.AddWall(new Vector3(0f, 2f, 20f), new Vector3(8f, 4f, 0.5f), 0f);
                r.Deploy();
                r.Trigger.Fire = true;
                r.Run(0.3f);
                r.Trigger.Fire = false;
                r.Run(0.2f);
                Assert.Greater(r.Combat.Fx.ScorchCount, 0, "a scorch mark on static geometry");
                Assert.Greater(r.Combat.Fx.ImpactCount, 0, "an impact flash");
            }
        }

        [Test]
        public void SustainedFire_AllocatesNothing()
        {
            using (var r = new CombatTestRig())
            {
                r.H.AddWall(new Vector3(0f, 2f, 20f), new Vector3(8f, 4f, 0.5f), 0f);
                r.Deploy();
                r.Trigger.Fire = true;
                r.Run(0.5f);   // warm-up: pools in use, the FrameCost slot registered
                var combat = r.Combat;
                var cam = new Vector3(2f, 3f, -7f);
                combat.Fx.Present(cam, Quaternion.identity);   // CB17: its FrameCost slot too
                int before = combat.ShotsFired;
                // CB13: and the projectile sweeps; CB16: the turret's recoil and heat; CB17: the tracers laid out for the camera
                Assert.That(() => { for (int i = 0; i < 60; i++) { combat.Tick(0.01f); combat.Step(0.01f); combat.Fx.Present(cam, Quaternion.identity); } },
                            Is.Not.AllocatingGCMemory());
                Assert.Greater(combat.ShotsFired, before + 3, "it kept firing while measured");
            }
        }

        [Test]
        public void EveryCombatParticle_DrawsASoftTexture_NotASquare()
        {
            CombatTestRig.ActivateLibrary();
            var profile = ScriptableObject.CreateInstance<CombatFormProfile>();
            var fx = CombatFxPool.Create(profile, null);
            try
            {
                var renderers = fx.GetComponentsInChildren<ParticleSystemRenderer>(true);
                Assert.GreaterOrEqual(renderers.Length, 3, "glow, sparks and smoke");
                foreach (var r in renderers)
                {
                    Assert.IsNotNull(r.sharedMaterial, r.name + " has a material");
                    Assert.IsNotNull(r.sharedMaterial.GetTexture("_BaseMap"), r.name + ": without a texture URP draws the particle as a square");
                }
            }
            finally
            {
                Object.DestroyImmediate(fx.gameObject);
                Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void MuzzleLight_SitsAheadOfTheBarrel_OffOurOwnCar()
        {
            CombatTestRig.ActivateLibrary();
            var profile = ScriptableObject.CreateInstance<CombatFormProfile>();
            var fx = CombatFxPool.Create(profile, null);
            try
            {
                fx.Muzzle(new Vector3(0f, 1.45f, 1f), Vector3.forward);
                var light = fx.GetComponentInChildren<Light>(true);
                Assert.IsTrue(light.enabled, "the flash is on");
                Assert.GreaterOrEqual(light.transform.position.z - 1f, 1.2f, "well ahead of the muzzle, not over the roof (CB 5.3)");
                Assert.LessOrEqual(light.range, 4f, "short range");
            }
            finally
            {
                Object.DestroyImmediate(fx.gameObject);
                Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void Deploying_PlaysTheFlourishOnce_AtTheRoof()
        {
            using (var r = new CombatTestRig())
            {
                r.Deploy();
                Assert.AreEqual(1, r.Combat.Fx.TransformFlashes, "a flash, a spark ring and a light pulse when the turret deploys");
                Vector3 mount = r.Combat.Form.Turret.MountWorld;
                Assert.Greater(mount.y, 1f, "on the roof");
                r.Trigger.Toggle = true;
                r.Run(r.Combat.Profile.RetractSeconds + 0.2f);
                Assert.AreEqual(1, r.Combat.Fx.TransformFlashes, "stowing only plays the servo");
            }
        }

        [Test]
        public void Turret_SeatsOnTheRoof_LeaningWithTheBody()
        {
            // CB15: the body rolls in a corner; the turret leans with it instead of floating off one side of the roof
            using (var r = new CombatTestRig())
            {
                new GameObject("Body_LOD0").transform.SetParent(r.H.Vehicle.transform, false);
                var lean = r.H.Vehicle.gameObject.AddComponent<VehicleBodyLean>();
                lean.Bind(r.H.Vehicle);
                r.Deploy();
                r.H.Script.Policy = v => new VeyraCity.VehiclePhysics.DriverIntent { Throttle = 0.6f, Steer = 0.7f };
                r.Run(2.5f);   // a steady turn
                lean.Tick(0.5f);
                var turret = r.Form.Turret;
                turret.Pose(1f);
                float leanDeg = Quaternion.Angle(Quaternion.identity, lean.Lean);
                Debug.Log($"[CB15] body lean {leanDeg:0.00} deg, turret off it by {Quaternion.Angle(turret.transform.localRotation, lean.Lean):0.000} deg");
                Assert.Greater(leanDeg, 0.5f, "the body leans in the turn");
                Assert.Less(Quaternion.Angle(turret.transform.localRotation, lean.Lean), 0.01f, "the turret leans with it");
            }
        }

        [Test]
        public void Shot_FlashRecoilAndProjectile_SameFrameFromTheSameBarrel()
        {
            // CB16: one frame (1/60 s) at a time until a shot leaves: on that frame its barrel flashes, recoils and launches it
            Assert.That(CombatFxPool.MuzzleFlashSize, Is.InRange(0.8f, 1.0f), "a flash of about a metre");
            Assert.GreaterOrEqual(CombatFxPool.MuzzleFlashSeconds, 3f / 60f, "visible for at least 3 frames at 60 fps");
            using (var r = new CombatTestRig())
            {
                r.Deploy();
                r.Run(0.2f);
                var combat = r.Combat;
                var turret = combat.Form.Turret;
                int shots = combat.ShotsFired, flashes = combat.Fx.MuzzleFlashes;
                r.Trigger.Fire = true;
                for (int k = 0; k < 30 && combat.ShotsFired == shots; k++) combat.Tick(1f / 60f);
                Assert.AreEqual(shots + 1, combat.ShotsFired, "one shot");
                int b = combat.LastBarrel;
                Vector3 flash = combat.Fx.LastMuzzle;   // the head has kicked up a little since the shot left: compare in centimetres
                Assert.AreEqual(flashes + 1, combat.Fx.MuzzleFlashes, "the flash on the shot's frame");
                Assert.Less(Vector3.Distance(flash, turret.MuzzlePoint(b)), 0.05f, "at that barrel's tip");
                Assert.Greater(Vector3.Distance(flash, turret.MuzzlePoint(1 - b)), 0.15f, "not the other barrel's");
                Assert.Less(Vector3.Distance(combat.Fx.LastLaunch, flash), 1e-4f, "the projectile leaves where the flash is");
                Assert.IsTrue(combat.Fx.TracerShape(0, out _, out _, out _, out _, out var head) && Vector3.Distance(head, flash) < 1e-4f,
                              "and is drawn there on the same frame");
                Assert.Greater(turret.RecoilNow(b), 0.03f, "that barrel already recoils on the shot's frame");
                Assert.AreEqual(0f, turret.RecoilNow(1 - b), 1e-5f, "the other barrel does not");
            }
        }

        [Test]
        public void Barrel_RecoilsBackAndHome_HeatsAndGlows_ThenCools()
        {
            // CB16: 6-8 cm back in about 0.03 s, home in about 0.09 s; sustained fire heats the barrel until it glows; it cools
            Assert.That(CombatTurretRig.RecoilOffset(CombatTurretRig.RecoilBackSeconds), Is.InRange(0.06f, 0.08f), "peak recoil");
            Assert.AreEqual(0f, CombatTurretRig.RecoilOffset(CombatTurretRig.RecoilBackSeconds + CombatTurretRig.RecoilReturnSeconds), 1e-5f, "home");
            CombatTestRig.ActivateLibrary();
            var car = new GameObject("Car");
            try
            {
                var turret = CombatTurretRig.Build(car.transform, new Vector3(0f, 1.4f, 0f), 1.2f, 0.3f, -60f);
                turret.Pose(1f);
                Vector3 rest = turret.Barrel(0).localPosition;
                turret.Kick(0);
                turret.Animate(CombatTurretRig.RecoilBackSeconds);
                float back = (rest.z - turret.Barrel(0).localPosition.z) * 1.2f;   // the rig is scaled 1.2: back in metres
                Assert.That(back, Is.InRange(0.06f, 0.08f), "barrel 0 slid back");
                Assert.AreEqual(rest.z, turret.Barrel(1).localPosition.z, 1e-5f, "barrel 1 stayed");
                turret.Animate(CombatTurretRig.RecoilReturnSeconds);
                Assert.AreEqual(rest.z, turret.Barrel(0).localPosition.z, 1e-5f, "and came home");
                for (int i = 0; i < 12; i++) { turret.Kick(0); turret.Animate(0.25f); }   // a barrel fires every 0.25 s at 8 shots/s
                Assert.Greater(turret.Heat(0), 0.5f, "a full cell of fire heats it");
                Assert.IsTrue(turret.Glowing(0), "and it glows");
                for (int i = 0; i < 60; i++) turret.Animate(0.1f);
                Assert.AreEqual(0f, turret.Heat(0), 1e-5f, "it cools");
                Assert.IsFalse(turret.Glowing(0), "and stops glowing");
            }
            finally { Object.DestroyImmediate(car); }
        }

        [Test]
        public void Tracer_FacesTheCamera_TrailsBehind_NeverThin()
        {
            // CB17: the ribbon runs along the flight with its face to the camera, trails speed x TrailSeconds once clear of the
            // barrel (shorter before), is at least TracerWidth wide and widens with distance (>= ~4 px at 1600x900)
            CombatTestRig.ActivateLibrary();
            var profile = ScriptableObject.CreateInstance<CombatFormProfile>();
            var fx = CombatFxPool.Create(profile, null);
            try
            {
                var v = new Vector3(0f, 0f, profile.BoltSpeed);
                fx.Launch(new Vector3(0f, 1.5f, 0f), v, new LaserImpact());
                fx.Present(new Vector3(0f, 2.4f, -7f), Quaternion.identity);   // T5: our own chase view, the bolt still at the barrel
                Assert.IsTrue(fx.TracerShape(0, out _, out float atBarrel, out _, out _, out _));
                Assert.Less(atBarrel, profile.TracerWidth * 0.5f, "T5: a fresh bolt is narrow at the barrel (no second flash over the turret)");
                for (int i = 0; i < 5; i++) fx.Step(0.01f, null);   // 11 m out
                var cam = new Vector3(4f, 3f, -6f);
                fx.Present(cam, Quaternion.identity);
                Assert.IsTrue(fx.TracerShape(0, out float len, out float width, out var face, out var along, out var head));
                Assert.AreEqual(profile.BoltSpeed * 0.05f, len, 0.01f, "just out of the barrel: as long as it has flown");
                Assert.GreaterOrEqual(width, profile.TracerWidth);
                Assert.Greater(Vector3.Dot(along, Vector3.forward), 0.999f, "along the flight");
                Assert.Greater(Vector3.Dot(face, Vector3.ProjectOnPlane(cam - head, along).normalized), 0.999f, "turned about it to face the camera");
                for (int i = 0; i < 20; i++) fx.Step(0.01f, null);   // 55 m out
                fx.Present(new Vector3(0f, 1.5f, 211f), Quaternion.identity);   // seen end-on from 156 m ahead
                Assert.IsTrue(fx.TracerShape(0, out len, out width, out _, out _, out _));
                Assert.AreEqual(profile.BoltSpeed * profile.TrailSeconds, len, 0.01f, "the full trail");
                Assert.GreaterOrEqual(width, 156f * 0.008f - 0.01f, "wider far away, so it never drops under a few pixels");
            }
            finally
            {
                Object.DestroyImmediate(fx.gameObject);
                Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void Impacts_ByWhatWasHit_DestructionThrowsDebrisAndBurns()
        {
            // CB17: metal sparks + clang on vehicles, sparks + dust on the world; a destruction adds a fireball, a dust ring,
            // pooled debris on the Debris layer (back in the pool after its time) and flames for a while
            CombatTestRig.ActivateLibrary();
            var profile = ScriptableObject.CreateInstance<CombatFormProfile>();
            var fx = CombatFxPool.Create(profile, null);
            var car = new GameObject("Wreck");
            try
            {
                fx.Impact(new Vector3(0f, 1f, 5f), Vector3.back, ImpactKind.Traffic);
                fx.Impact(new Vector3(0f, 0f, 9f), Vector3.up, ImpactKind.Static);
                fx.Impact(new Vector3(0f, 1f, 7f), Vector3.back, ImpactKind.Walker);
                Assert.AreEqual(1, fx.MetalImpacts, "vehicle");
                Assert.AreEqual(1, fx.WorldImpacts, "world");
                Assert.AreEqual(3, fx.ImpactCount);
                var paint = new Color(0.8f, 0.1f, 0.1f, 1f);
                fx.Wreck(car.transform, new Vector3(0f, 0.8f, 0f), paint);
                Assert.AreEqual(1, fx.Destructions);
                Assert.AreEqual(8, fx.DebrisActive, "debris thrown");
                int panels = 0, parts = 0, painted = 0;
                var block = new MaterialPropertyBlock();
                foreach (var rb in fx.GetComponentsInChildren<Rigidbody>())
                {
                    Assert.AreEqual(VeyraCity.Core.VeyraLayers.Debris, rb.gameObject.layer, "debris is on the Debris layer: wheels never stand on it");
                    var mr = rb.GetComponent<MeshRenderer>();
                    Assert.IsNotNull(mr.sharedMaterial, rb.name + ": a library material (no pink)");
                    Assert.AreNotEqual("WreckDebris", rb.GetComponent<MeshFilter>().sharedMesh.name, "T5: no plain boxes");
                    if (!rb.gameObject.activeSelf) continue;
                    if (rb.name == "DebrisPanel")
                    {
                        panels++;
                        mr.GetPropertyBlock(block);
                        Color c = block.GetColor("_BaseColor");
                        if (c.r > c.g * 3f && c.r > 0.5f) painted++;
                    }
                    else parts++;
                }
                Assert.AreEqual(5, panels, "T5: body panels");
                Assert.AreEqual(3, parts, "and dark mechanical bits");
                Assert.AreEqual(panels, painted, "the panels wear the wreck's own paint (scuffed darker)");
                Assert.AreEqual(1, fx.Burning, "the wreck burns");
                Assert.AreEqual(1, fx.Smoking, "and smokes");
                for (int i = 0; i < 60; i++) fx.Tick(0.1f);
                Assert.AreEqual(0, fx.DebrisActive, "debris back in the pool after its time");
                for (int i = 0; i < 60; i++) fx.Tick(0.1f);
                Assert.AreEqual(0, fx.Burning, "the fire burns out");
                Assert.AreEqual(1, fx.Smoking, "the smoke stays while the wreck is there");
            }
            finally
            {
                Object.DestroyImmediate(car);
                Object.DestroyImmediate(fx.gameObject);
                Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void ActivePool_SkipsDestroyedAndHostilePools_AndARestoredCarStopsSmoking()
        {
            // T6 follow-up: an edit-mode pool never gets OnDestroy (it stayed Active and every later wreck played nothing), a hostile's pool
            // made before the player's after a car swap must not take the city's wreck effects, and a restored car must not keep burning
            CombatTestRig.ActivateLibrary();
            var profile = ScriptableObject.CreateInstance<CombatFormProfile>();
            var dead = CombatFxPool.Create(profile, null);
            var hostile = CombatFxPool.Create(profile, null);
            var player = CombatFxPool.Create(profile, null);
            var car = new GameObject("Wreck");
            try
            {
                hostile.AiOwned = true;
                Object.DestroyImmediate(dead.gameObject);
                var active = CombatFxPool.Active;   // an older live pool from another test may come first; never the destroyed or the hostile one
                Assert.IsTrue(active != null, "a live pool, never the destroyed one");
                Assert.IsFalse(active.AiOwned, "never a hostile's while another pool lives");
                Assert.AreEqual(1f, hostile.transform.Find("ShotAudio").GetComponent<AudioSource>().spatialBlend, 1e-4f, "a hostile's shots are fully 3D");
                Assert.AreEqual(0.35f, player.transform.Find("ShotAudio").GetComponent<AudioSource>().spatialBlend, 1e-4f, "the player's stay mostly 2D");
                player.Wreck(car.transform, new Vector3(0f, 0.8f, 0f), Color.red);
                Assert.AreEqual(1, player.Smoking);
                Assert.AreEqual(1, player.Burning);
                CombatFxPool.ReleaseEverywhere(car.transform);
                Assert.AreEqual(0, player.Smoking, "a restored car stops smoking");
                Assert.AreEqual(0, player.Burning, "and burning");
            }
            finally
            {
                Object.DestroyImmediate(car);
                if (hostile != null) Object.DestroyImmediate(hostile.gameObject);
                if (player != null) Object.DestroyImmediate(player.gameObject);
                Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void MuzzleFlash_IsDirectional_AndCappedOnScreen()
        {
            // T5: the chase view of our own shot (camera behind and above the turret) sees a small dim flash; a car firing at us is bright
            Vector3 muzzle = new Vector3(0f, 1.8f, 0f), fwd = Vector3.forward;
            Vector3 chase = new Vector3(0f, 2.4f, -7f);
            CombatFxPool.FlashLook(muzzle, fwd, chase, (muzzle + fwd * 10f - chase).normalized, 70f, out float behindK, out float behindSize);
            CombatFxPool.FlashLook(muzzle, fwd, new Vector3(8f, 1.6f, 0f), Vector3.left, 70f, out float sideK, out _);
            CombatFxPool.FlashLook(muzzle, fwd, new Vector3(0f, 1.6f, 40f), Vector3.back, 70f, out float frontK, out float frontSize);
            Debug.Log($"[T5] muzzle flash: from behind {behindK:0.00} x {behindSize:0.00} m, side {sideK:0.00}, front {frontK:0.00} x {frontSize:0.00} m");
            Assert.LessOrEqual(behindK, 0.3f, "dim seen from behind the barrel");
            float screenAt7 = 2f * Vector3.Distance(chase, muzzle) * Mathf.Tan(35f * Mathf.Deg2Rad);
            Assert.LessOrEqual(behindSize / screenAt7, CombatFxPool.FlashMaxScreen + 1e-4f, "never more than its share of the screen height");
            Assert.Less(behindSize, CombatFxPool.MuzzleFlashSize, "smaller than the full flash in the chase view");
            Assert.Greater(sideK, 0.95f, "full strength from the side");
            Assert.Greater(frontK, 0.95f, "and from the front (an enemy's shot reads)");
            Assert.AreEqual(CombatFxPool.MuzzleFlashSize, frontSize, 1e-4f, "far away the cap does not bite");
        }

        [Test]
        public void WeaponsLive_OnlyInFreeRoamOrInARaceThatAllowsThem()
        {
            // CB14: races, the menus, the garage, the results and pause disarm the weapon
            var plain = new VeyraCity.Racing.RaceDefinition();
            var armed = new VeyraCity.Racing.RaceDefinition { WeaponsAllowed = true };
            Assert.IsFalse(plain.WeaponsAllowed, "a race has no weapons unless it says so");
            Assert.IsTrue(GameFlow.WeaponsLive(GameFlow.State.FreeRoam, false, null), "free roam");
            Assert.IsFalse(GameFlow.WeaponsLive(GameFlow.State.FreeRoam, true, null), "paused (pause menu, map)");
            Assert.IsFalse(GameFlow.WeaponsLive(GameFlow.State.Race, false, plain), "a plain race");
            Assert.IsTrue(GameFlow.WeaponsLive(GameFlow.State.Race, false, armed), "a race that allows weapons");
            Assert.IsFalse(GameFlow.WeaponsLive(GameFlow.State.Race, true, armed), "paused in that race");
            foreach (var s in new[] { GameFlow.State.Boot, GameFlow.State.MainMenu, GameFlow.State.Garage, GameFlow.State.Results })
                Assert.IsFalse(GameFlow.WeaponsLive(s, false, armed), s.ToString());
        }

        [Test]
        public void LeadShots_HitACarCrossingAt60mps_40mOut()
        {
            // CB13: shots are projectiles now; aimed at the intercept point they meet a car crossing the line of fire at 60 m/s, 40 m out
            CombatTestRig.ActivateLibrary();
            var profile = ScriptableObject.CreateInstance<CombatFormProfile>();
            var car = new GameObject("Crossing");
            var col = car.AddComponent<BoxCollider>();
            col.size = new Vector3(1.8f, 1.4f, 4.4f);
            var rb = car.AddComponent<Rigidbody>();
            rb.useGravity = false;
            rb.mass = 1500f;
            int hits = 0;
            var fx = CombatFxPool.Create(profile, h => { if (h.Body == rb) hits++; });
            var mode = Physics.simulationMode;
            Physics.simulationMode = SimulationMode.Script;
            try
            {
                var muzzle = new Vector3(800f, 1.5f, 0f);
                for (int shot = 0; shot < 20; shot++)
                {
                    var start = new Vector3(770f + shot * 0.37f, 1.5f, 40f);   // nose along +x: driving across, 40 m ahead
                    rb.position = start; car.transform.position = start;
                    rb.rotation = car.transform.rotation = Quaternion.LookRotation(Vector3.right);
                    rb.linearVelocity = Vector3.right * 60f;
                    rb.angularVelocity = Vector3.zero;
                    Physics.SyncTransforms();
                    Vector3 aim = CombatMath.Intercept(muzzle, Vector3.zero, rb.worldCenterOfMass, rb.linearVelocity, profile.BoltSpeed);
                    Vector3 dir = (aim - muzzle).normalized;
                    fx.Launch(muzzle, dir * profile.BoltSpeed, new LaserImpact { Direction = dir });
                    for (int k = 0; k < 100 && fx.ActiveBolts > 0; k++) { Physics.Simulate(0.01f); fx.Step(0.01f, null); }
                }
                Debug.Log($"[CB13] car crossing at 60 m/s, 40 m out: {hits}/20 led shots hit");
                Assert.GreaterOrEqual(hits, 18, "at least 90 % of the led shots hit");
            }
            finally
            {
                Physics.simulationMode = mode;
                Object.DestroyImmediate(car);
                Object.DestroyImmediate(fx.gameObject);
                Object.DestroyImmediate(profile);
            }
        }

        [TestCase(0.01f)]
        [TestCase(0.02f)]
        public void Projectile_DoesNotTunnelThroughAThinWall(float dt)
        {
            // CB13: at 280 m/s a shot moves 2.8-5.6 m per physics step; the swept sphere still meets a 0.2 m wall, never the crate behind it
            CombatTestRig.ActivateLibrary();
            var profile = ScriptableObject.CreateInstance<CombatFormProfile>();
            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.transform.position = new Vector3(900f, 1.5f, 30f);
            wall.transform.localScale = new Vector3(6f, 3f, 0.2f);
            var crate = GameObject.CreatePrimitive(PrimitiveType.Cube);
            crate.transform.position = new Vector3(900f, 1.5f, 34f);
            crate.transform.localScale = Vector3.one * 2f;
            var wallCol = wall.GetComponent<Collider>();
            var crateCol = crate.GetComponent<Collider>();
            int onWall = 0, onCrate = 0;
            var fx = CombatFxPool.Create(profile, h => { if (h.Collider == wallCol) onWall++; else if (h.Collider == crateCol) onCrate++; });
            try
            {
                Physics.SyncTransforms();
                for (int shot = 0; shot < 10; shot++)
                {
                    fx.Launch(new Vector3(898.5f + shot * 0.3f, 1.5f, 0f), Vector3.forward * 280f, new LaserImpact { Direction = Vector3.forward });
                    for (int k = 0; k < 100 && fx.ActiveBolts > 0; k++) fx.Step(dt, null);
                }
                Assert.AreEqual(10, onWall, "every shot stopped at the wall");
                Assert.AreEqual(0, onCrate, "none went through it");
            }
            finally
            {
                Object.DestroyImmediate(wall);
                Object.DestroyImmediate(crate);
                Object.DestroyImmediate(fx.gameObject);
                Object.DestroyImmediate(profile);
            }
        }
    }
}
