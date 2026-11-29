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
                int before = combat.ShotsFired;
                Assert.That(() => { for (int i = 0; i < 60; i++) { combat.Tick(0.01f); combat.Step(0.01f); } }, Is.Not.AllocatingGCMemory());   // CB13: and the projectile sweeps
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
