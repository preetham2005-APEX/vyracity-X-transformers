using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using VeyraCity.Assists;
using VeyraCity.Core;
using VeyraCity.Gameplay;
using VeyraCity.VehiclePhysics;

namespace VeyraCity.Tests
{
    /// <summary>P1: the Vehicle and Debris layers exist, the world mask leaves them out, and a wheel over another car's bumper stays on the road.</summary>
    public class VeyraLayersTests
    {
        const string KiteDef = "Assets/_Veyra/Data/Vehicles/Kite_Stock_RWD.asset";
        const string CasualPreset = "Assets/_Veyra/Data/Assists/Casual.asset";
        const string Asphalt = "Assets/_Veyra/Data/Surfaces/dry_asphalt.asset";

        [Test]
        public void TheLayerNames_AreDeclaredInTheTagManager()
        {
            Assert.AreEqual(VeyraLayers.VehicleName, LayerMask.LayerToName(VeyraLayers.Vehicle));
            Assert.AreEqual(VeyraLayers.DebrisName, LayerMask.LayerToName(VeyraLayers.Debris));
            Assert.AreEqual(VeyraLayers.Vehicle, LayerMask.NameToLayer(VeyraLayers.VehicleName));
            Assert.AreNotEqual(CarReflectionProbe.CarLayer, VeyraLayers.Vehicle, "the render layer for the probe is not the collision layer");
        }

        [Test]
        public void TheWorldMask_SeesTheRoadButNotCarsDebrisWaterOrUi()
        {
            int m = VeyraLayers.WorldMask;
            Assert.AreNotEqual(0, m & 1, "Default (roads, terrain, buildings)");
            foreach (int l in new[] { VeyraLayers.Vehicle, VeyraLayers.Debris, 1, 2, 4, 5 })
                Assert.AreEqual(0, m & (1 << l), $"layer {l} ({LayerMask.LayerToName(l)}) is not ground");
        }

        [Test]
        public void ANewController_UsesTheWorldMask_UntilOneIsSet()
        {
            var go = new GameObject("vc", typeof(Rigidbody));
            try
            {
                var vc = go.AddComponent<VehicleController>();
                Assert.AreEqual(VeyraLayers.WorldMask, vc.WheelMask.value);
                vc.WheelMask = 1 << 3;
                Assert.AreEqual(1 << 3, vc.WheelMask.value);
            }
            finally { Object.DestroyImmediate(go); }
        }

        static float FrontLeftContactHeightOverABumper(int bumperLayer)
        {
            var def = AssetDatabase.LoadAssetAtPath<VehicleDefinition>(KiteDef);
            var preset = AssetDatabase.LoadAssetAtPath<AssistPreset>(CasualPreset);
            var surface = AssetDatabase.LoadAssetAtPath<SurfaceDefinition>(Asphalt);
            if (def == null || preset == null || surface == null) Assert.Ignore("vehicle data assets missing");
            using var h = VehicleTestHarness.Create(def, preset, surface, 100f, AssetDatabase.LoadAssetAtPath<HandlingFeel>("Assets/_Veyra/Data/Vehicles/HandlingFeel_Arcade.asset"));
            h.Settle();
            var v = h.Vehicle;
            var wheel = v.GetWheel(VehicleController.FL).ContactPoint;
            // a 12 cm high "bumper" standing on the road under the front-left wheel, below the car body (its box bottom is 0.20 m up)
            var bumper = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                bumper.transform.position = new Vector3(wheel.x, 0.06f, wheel.z);
                bumper.transform.localScale = new Vector3(0.7f, 0.12f, 1.1f);
                bumper.layer = bumperLayer;
                Physics.SyncTransforms();
                h.Step(h.StepsFor(1f));
                return v.GetWheel(VehicleController.FL).ContactPoint.y;
            }
            finally { Object.DestroyImmediate(bumper); }
        }

        [Test]
        public void AWheelOverACarBumper_KeepsItsContactOnTheRoad()
        {
            float onVehicle = FrontLeftContactHeightOverABumper(VeyraLayers.Vehicle);
            float onDefault = FrontLeftContactHeightOverABumper(0);
            Debug.Log($"[P1] front-left wheel contact height over a 12 cm bumper: Vehicle layer {onVehicle:0.000} m, Default layer {onDefault:0.000} m");
            Assert.Less(onVehicle, 0.02f, "a collider on the Vehicle layer is not ground");
            Assert.Greater(onDefault, 0.10f, "control: the same bumper on Default is ground (the test can fail)");
        }
    }
}
