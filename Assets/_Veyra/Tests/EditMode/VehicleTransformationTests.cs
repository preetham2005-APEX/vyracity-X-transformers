using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools.Constraints;
using VeyraCity.Assists;
using VeyraCity.Gameplay;
using VeyraCity.VehiclePhysics;
using Form = VeyraCity.Gameplay.VehicleTransformation.Form;
using Is = UnityEngine.TestTools.Constraints.Is;   // Unity's Is extends NUnit's with AllocatingGCMemory

namespace VeyraCity.Tests
{
    /// <summary>
    /// CB 2.2: the stance trim in the physics (<see cref="VehicleController.SetSuspensionTrim"/>) and the
    /// normal ⇄ assault transformation (<see cref="VehicleTransformation"/>) on the stock Kite in the script-simulated
    /// harness: the body moves gradually and comes back, stiffer springs compress less, the state machine runs with its
    /// events and reverses half-way, the turret only shows while deployed, and a tick allocates nothing.
    /// </summary>
    public class VehicleTransformationTests
    {
        const string KiteDef = "Assets/_Veyra/Data/Vehicles/Kite_Stock_RWD.asset";
        const string CasualPreset = "Assets/_Veyra/Data/Assists/Casual.asset";
        const string Asphalt = "Assets/_Veyra/Data/Surfaces/dry_asphalt.asset";

        static VehicleTestHarness Make()
        {
            var def = AssetDatabase.LoadAssetAtPath<VehicleDefinition>(KiteDef);
            var preset = AssetDatabase.LoadAssetAtPath<AssistPreset>(CasualPreset);
            var surface = AssetDatabase.LoadAssetAtPath<SurfaceDefinition>(Asphalt);
            if (def == null || preset == null || surface == null) Assert.Ignore("vehicle data assets missing");
            var h = VehicleTestHarness.Create(def, preset, surface, 100f);
            h.Settle();
            return h;
        }

        static float MeanCompression(VehicleController v)
        {
            float s = 0f;
            for (int i = 0; i < VehicleController.WheelCount; i++) s += v.GetWheel(i).Compression;
            return s / VehicleController.WheelCount;
        }

        static (VehicleTransformation tf, CombatFormProfile profile) AddTransformation(VehicleTestHarness h)
        {
            var profile = ScriptableObject.CreateInstance<CombatFormProfile>();
            var tf = h.Vehicle.gameObject.AddComponent<VehicleTransformation>();
            tf.ManualTick = true;
            tf.Bind(h.Vehicle, profile);
            return (tf, profile);
        }

        static void Run(VehicleTestHarness h, VehicleTransformation tf, float seconds)
        {
            int n = h.StepsFor(seconds);
            for (int i = 0; i < n; i++)
            {
                tf.Tick(h.Dt);
                h.Step();
            }
        }

        [Test]
        public void SuspensionTrim_RaisesTheBodyGradually_AndReturns()
        {
            using (var h = Make())
            {
                float y0 = h.Vehicle.Body.position.y;
                h.Vehicle.SetSuspensionTrim(0.08f, 1f, 1f, 0.5f);
                h.Step();
                Assert.Less(Mathf.Abs(h.Vehicle.Body.position.y - y0), 0.01f, "one step moves the body less than 1 cm");
                h.Step(h.StepsFor(2f));
                Assert.AreEqual(0.08f, h.Vehicle.RideHeightTrim, 1e-4f);
                Assert.AreEqual(y0 + 0.08f, h.Vehicle.Body.position.y, 0.02f, "the body settles 8 cm higher");
                h.Vehicle.SetSuspensionTrim(0f, 1f, 1f, 0.5f);
                h.Step(h.StepsFor(2f));
                Assert.AreEqual(y0, h.Vehicle.Body.position.y, 0.01f, "and comes back down");
            }
        }

        [Test]
        public void SuspensionTrim_StifferSprings_CompressLess()
        {
            using (var h = Make())
            {
                float c0 = MeanCompression(h.Vehicle);
                h.Vehicle.SetSuspensionTrim(0f, 1.5f, 1f, 0.2f);
                h.Step(h.StepsFor(2f));
                float c1 = MeanCompression(h.Vehicle);
                Assert.Less(c1, c0 * 0.8f, $"static compression {c0:F4} m -> {c1:F4} m with 1.5x springs");
            }
        }

        [Test]
        public void Transformation_DeploysAndRetracts_WithEvents()
        {
            using (var h = Make())
            {
                var (tf, profile) = AddTransformation(h);
                var seen = new List<Form>();
                tf.FormChanged += (_, f) => seen.Add(f);
                Assert.IsFalse(tf.Turret.gameObject.activeSelf, "the turret is hidden in the normal form");

                tf.Toggle();
                Assert.AreEqual(Form.Deploying, tf.State);
                Run(h, tf, profile.DeploySeconds * 0.5f);
                Assert.IsTrue(tf.Turret.gameObject.activeSelf, "the turret shows while it deploys");
                Assert.That(tf.Deploy01, Is.InRange(0.3f, 0.7f));
                Run(h, tf, profile.DeploySeconds);
                Assert.AreEqual(Form.Assault, tf.State);
                Assert.AreEqual(1f, tf.Deploy01);
                Assert.AreEqual(profile.RideHeightOffset, h.Vehicle.RideHeightTrim, 1e-3f, "assault stance: lower");
                Assert.AreEqual(profile.SpringScale, h.Vehicle.SpringTrim, 1e-3f, "assault stance: stiffer");

                tf.Toggle();
                Run(h, tf, profile.RetractSeconds + 0.1f);
                Assert.AreEqual(Form.Normal, tf.State);
                Assert.IsFalse(tf.Turret.gameObject.activeSelf, "the turret is stowed again");
                Assert.AreEqual(0f, h.Vehicle.RideHeightTrim, 1e-3f, "normal stance back");
                Assert.AreEqual(1f, h.Vehicle.SpringTrim, 1e-3f);
                CollectionAssert.AreEqual(new[] { Form.Deploying, Form.Assault, Form.Retracting, Form.Normal }, seen);
                Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void Transformation_ToggledHalfWay_ReversesFromWhereItIs()
        {
            using (var h = Make())
            {
                var (tf, profile) = AddTransformation(h);
                tf.Toggle();
                Run(h, tf, profile.DeploySeconds * 0.4f);
                float mid = tf.Deploy01;
                tf.Toggle();
                Assert.AreEqual(Form.Retracting, tf.State, "a toggle while deploying retracts");
                tf.Tick(0.05f);
                Assert.Less(tf.Deploy01, mid, "from where it was, not from the end");
                Run(h, tf, profile.RetractSeconds);
                Assert.AreEqual(Form.Normal, tf.State);
                Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void Transformation_TickAllocatesNothing()
        {
            using (var h = Make())
            {
                var (tf, profile) = AddTransformation(h);
                tf.Toggle();
                for (int i = 0; i < 5; i++) tf.Tick(0.01f);   // warm-up (first activation of the turret)
                Assert.That(() => { for (int i = 0; i < 50; i++) tf.Tick(0.01f); }, Is.Not.AllocatingGCMemory());
                Object.DestroyImmediate(profile);
            }
        }
    }
}
