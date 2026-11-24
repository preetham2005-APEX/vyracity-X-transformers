using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using VeyraCity.Assists;
using VeyraCity.Core;
using VeyraCity.Gameplay;
using VeyraCity.VehiclePhysics;

namespace VeyraCity.Tests
{
    /// <summary>P0 vehicle event log: an airborne episode and a teleport are counted per vehicle, a quiet run logs nothing, and the spin an impulse gives is I⁻¹(r × J).</summary>
    public class VehicleEventLogTests
    {
        const string KiteDef = "Assets/_Veyra/Data/Vehicles/Kite_Stock_RWD.asset";
        const string CasualPreset = "Assets/_Veyra/Data/Assists/Casual.asset";
        const string Asphalt = "Assets/_Veyra/Data/Surfaces/dry_asphalt.asset";

        [SetUp] public void On() { VehicleEventLog.Reset(); VehicleEventLog.Enabled = true; }
        [TearDown] public void Off() { VehicleEventLog.Enabled = false; VehicleEventLog.Reset(); }

        static VehicleTestHarness Make()
        {
            var def = AssetDatabase.LoadAssetAtPath<VehicleDefinition>(KiteDef);
            var preset = AssetDatabase.LoadAssetAtPath<AssistPreset>(CasualPreset);
            var surface = AssetDatabase.LoadAssetAtPath<SurfaceDefinition>(Asphalt);
            if (def == null || preset == null || surface == null) Assert.Ignore("vehicle data assets missing");
            var h = VehicleTestHarness.Create(def, preset, surface, 100f, AssetDatabase.LoadAssetAtPath<HandlingFeel>("Assets/_Veyra/Data/Vehicles/HandlingFeel_Arcade.asset"));
            h.Settle();
            return h;
        }

        [Test]
        public void ALaunchedCar_LogsItsAirborneEpisodes_AndTheTeleport()
        {
            using var h = Make();
            var v = h.Vehicle;
            VehicleEventLog.Reset();
            v.ResetTo(new Vector3(0f, 3f, 0f), Quaternion.identity);
            v.Body.linearVelocity = new Vector3(0f, 6f, 10f);   // rising at 6 m/s, all four wheels off the ground
            h.Script.Policy = null;
            h.Script.Intent = default;
            h.Step(h.StepsFor(4f));
            Assert.AreEqual(1, VehicleEventLog.Count("teleport", v.name), "ResetTo is logged once, with its caller");
            // the landing at -9.6 m/s rebounds into a second, small episode (a P2 finding), so count at least one and require every start to end
            int starts = VehicleEventLog.Count("airborne_start", v.name);
            Assert.GreaterOrEqual(starts, 1, "rising 6 m/s for over 0.15 s is airborne");
            Assert.AreEqual(starts, VehicleEventLog.Count("airborne_end", v.name), "and each episode ends when the wheels are back");
        }

        [Test]
        public void ACarOnTheGround_LogsNoAirborneEvent()
        {
            using var h = Make();
            VehicleEventLog.Reset();
            h.Step(h.StepsFor(2f));
            Assert.AreEqual(0, VehicleEventLog.Count("airborne_start"));
        }

        [Test]
        public void SpinChange_IsTheInverseInertiaOfRCrossJ()
        {
            var go = new GameObject("rb");
            try
            {
                var rb = go.AddComponent<Rigidbody>();
                rb.mass = 1000f;
                rb.centerOfMass = Vector3.zero;
                rb.inertiaTensor = new Vector3(1000f, 2000f, 3000f);
                rb.inertiaTensorRotation = Quaternion.identity;
                // r = +X, J = +Z 100 N·s: r × J = -Y 100, so the spin is -0.05 rad/s about Y (I_y = 2000)
                var dw = VehicleEventLog.SpinChange(rb, new Vector3(1f, 0f, 0f), new Vector3(0f, 0f, 100f));
                Assert.AreEqual(-0.05f, dw.y, 1e-5f);
                Assert.AreEqual(0f, dw.x, 1e-5f);
                Assert.AreEqual(0f, dw.z, 1e-5f);
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
