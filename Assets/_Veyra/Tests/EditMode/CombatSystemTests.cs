using System;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools.Constraints;
using VeyraCity.Assists;
using VeyraCity.Core;
using VeyraCity.EditorTools;
using VeyraCity.Gameplay;
using VeyraCity.VehiclePhysics;
using VeyraCity.World;
using Is = UnityEngine.TestTools.Constraints.Is;   // Unity's Is extends NUnit's with AllocatingGCMemory
using Object = UnityEngine.Object;

namespace VeyraCity.Tests
{
    /// <summary>
    /// CB 2.3: the laser weapon (<see cref="VehicleCombatSystem"/>) on the stock Kite in the script-simulated harness,
    /// driven by a fake trigger: fire rate and the energy cell, aim angles, no shots outside the assault form, a shot
    /// pushes a loose body and scorches a wall, and sustained fire allocates nothing.
    /// </summary>
    public class CombatSystemTests
    {
        const string KiteDef = "Assets/_Veyra/Data/Vehicles/Kite_Stock_RWD.asset";
        const string CasualPreset = "Assets/_Veyra/Data/Assists/Casual.asset";
        const string Asphalt = "Assets/_Veyra/Data/Surfaces/dry_asphalt.asset";

        sealed class FakeTrigger : ICombatIntentSource
        {
            public bool Fire, Toggle;

            public CombatIntent ReadCombatIntent()
            {
                var i = new CombatIntent { ToggleTransform = Toggle, Fire = Fire };
                Toggle = false;
                return i;
            }
        }

        sealed class Rig : IDisposable
        {
            public readonly VehicleTestHarness H;
            public readonly CombatFormProfile Profile;
            public readonly VehicleTransformation Form;
            public readonly VehicleCombatSystem Combat;
            public readonly FakeTrigger Trigger = new FakeTrigger();

            public Rig()
            {
                var def = AssetDatabase.LoadAssetAtPath<VehicleDefinition>(KiteDef);
                var preset = AssetDatabase.LoadAssetAtPath<AssistPreset>(CasualPreset);
                var surface = AssetDatabase.LoadAssetAtPath<SurfaceDefinition>(Asphalt);
                if (def == null || preset == null || surface == null) Assert.Ignore("vehicle data assets missing");
                // the game activates the material library from its scene; the test scene has none
                var lib = AssetDatabase.LoadAssetAtPath<VeyraMaterialLibrary>(VeyraMaterialFactory.LibraryPath);
                Assert.IsNotNull(lib, VeyraMaterialFactory.LibraryPath + " is missing (Veyra/Materials/Build Material Library)");
                VeyraMaterialLibrary.Activate(lib, null);
                H = VehicleTestHarness.Create(def, preset, surface, 100f);
                H.Settle();
                Profile = ScriptableObject.CreateInstance<CombatFormProfile>();
                Form = H.Vehicle.gameObject.AddComponent<VehicleTransformation>();
                Form.ManualTick = true;
                Form.Bind(H.Vehicle, Profile);
                Combat = H.Vehicle.gameObject.AddComponent<VehicleCombatSystem>();
                Combat.ManualTick = true;
                Combat.Bind(H.Vehicle, Form, Trigger, Profile);
            }

            public void Run(float seconds)
            {
                int n = H.StepsFor(seconds);
                for (int i = 0; i < n; i++)
                {
                    Combat.Tick(H.Dt);
                    Form.Tick(H.Dt);
                    H.Step();
                }
            }

            public void Deploy()
            {
                Trigger.Toggle = true;
                Run(Profile.DeploySeconds + 0.2f);
                Assert.IsTrue(Form.IsAssault, "deployed");
            }

            public void Dispose()
            {
                if (Combat != null && Combat.Fx != null) Object.DestroyImmediate(Combat.Fx.gameObject);
                H.Dispose();
                Object.DestroyImmediate(Profile);
            }
        }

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
            using (var r = new Rig())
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
            using (var r = new Rig())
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
            using (var r = new Rig())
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
            using (var r = new Rig())
            {
                r.H.AddWall(new Vector3(0f, 2f, 20f), new Vector3(8f, 4f, 0.5f), 0f);
                r.Deploy();
                r.Trigger.Fire = true;
                r.Run(0.5f);   // warm-up: pools in use, the FrameCost slot registered
                var combat = r.Combat;
                int before = combat.ShotsFired;
                Assert.That(() => { for (int i = 0; i < 60; i++) combat.Tick(0.01f); }, Is.Not.AllocatingGCMemory());
                Assert.Greater(combat.ShotsFired, before + 3, "it kept firing while measured");
            }
        }
    }
}
