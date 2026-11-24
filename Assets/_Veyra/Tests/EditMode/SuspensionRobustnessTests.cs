using System.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using VeyraCity.Assists;
using VeyraCity.Core;
using VeyraCity.Gameplay;
using VeyraCity.VehiclePhysics;

namespace VeyraCity.Tests
{
    /// <summary>
    /// P2 suspension robustness on the stock Kite in the script-simulated harness: a landing from 0.5 m must not rebound into the
    /// air, and a 15 cm kerb edge or a 3 cm seam at 30 / 60 / 100 km/h must not launch the car or spike a wheel's load. Each test
    /// prints its numbers (<c>[P2]</c>) so the bounds are visible next to the measurements.
    /// </summary>
    public class SuspensionRobustnessTests
    {
        const string KiteDef = "Assets/_Veyra/Data/Vehicles/Kite_Stock_RWD.asset";
        const string CasualPreset = "Assets/_Veyra/Data/Assists/Casual.asset";
        const string Asphalt = "Assets/_Veyra/Data/Surfaces/dry_asphalt.asset";

        static VehicleTestHarness Make(float hz = 100f)
        {
            var def = AssetDatabase.LoadAssetAtPath<VehicleDefinition>(KiteDef);
            var preset = AssetDatabase.LoadAssetAtPath<AssistPreset>(CasualPreset);
            var surface = AssetDatabase.LoadAssetAtPath<SurfaceDefinition>(Asphalt);
            if (def == null || preset == null || surface == null) Assert.Ignore("vehicle data assets missing");
            var h = VehicleTestHarness.Create(def, preset, surface, hz, AssetDatabase.LoadAssetAtPath<HandlingFeel>("Assets/_Veyra/Data/Vehicles/HandlingFeel_Arcade.asset"));
            h.Settle();
            return h;
        }

        /// <summary>Tracks the brief's airborne rule (>= 2 wheels off for 0.15 s with the body rising faster than 1.5 m/s) and the per-wheel load.</summary>
        sealed class Probe
        {
            public float LiftTime, MaxUpVy, MaxLoadOverWeight, MaxAbsVy, LiftMaxVy = float.MinValue;
            public bool Airborne;
            readonly float weight;
            public Probe(VehicleController v) { weight = v.Body.mass * Physics.gravity.magnitude; }
            public void Sample(VehicleController v, float dt)
            {
                float vy = v.Body.linearVelocity.y;
                MaxUpVy = Mathf.Max(MaxUpVy, vy);
                MaxAbsVy = Mathf.Max(MaxAbsVy, Mathf.Abs(vy));
                for (int i = 0; i < VehicleController.WheelCount; i++) MaxLoadOverWeight = Mathf.Max(MaxLoadOverWeight, v.GetWheel(i).Load / weight);
                if (v.State.GroundedWheels <= 2)
                {
                    LiftTime += dt; LiftMaxVy = Mathf.Max(LiftMaxVy, vy);
                    if (LiftTime >= VehicleEventLog.AirborneSeconds && LiftMaxVy > VehicleEventLog.AirborneRiseSpeed) Airborne = true;
                }
                else { LiftTime = 0f; LiftMaxVy = float.MinValue; }
            }
        }

        [Test]
        public void ALandingFrom50cm_DoesNotReboundIntoTheAir() => LandingFrom(0.5f);

        static void LandingFrom(float drop)
        {
            using var h = Make();
            var v = h.Vehicle;
            float rest = v.transform.position.y;
            v.ResetTo(new Vector3(0f, rest + drop, 0f), Quaternion.identity);
            h.Script.Policy = null; h.Script.Intent = default;
            var probe = new Probe(v);
            float landingVy = 0f, reboundVy = 0f;
            bool touched = false;
            for (int i = 0; i < h.StepsFor(3f); i++)
            {
                float before = v.Body.linearVelocity.y;
                h.Step();
                if (!touched && v.State.GroundedWheels > 0) { touched = true; landingVy = before; }
                if (touched) { reboundVy = Mathf.Max(reboundVy, v.Body.linearVelocity.y); probe.Sample(v, h.Dt); }
            }
            Debug.Log($"[P2] landing from {drop:0.00} m: touch-down vy {landingVy:0.00} m/s, best upward vy after touch-down {reboundVy:0.00} m/s, airborne {probe.Airborne}, max wheel load {probe.MaxLoadOverWeight:0.00} x car weight");
            Assert.IsTrue(touched);
            Assert.IsFalse(probe.Airborne, "no rebound launch after a 0.5 m landing");
            Assert.Less(reboundVy, VehicleEventLog.AirborneRiseSpeed, "the hop after the landing stays below the speed that counts as a launch (before P2: 1.28 m/s)");
        }

        static (Probe probe, string line) DriveOverStep(float kmh, float heightM, float hz = 100f)
        {
            using var h = Make(hz);
            var v = h.Vehicle;
            VehicleEventLog.Reset(); VehicleEventLog.Enabled = true;
            float stepZ = 40f;
            var step = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                step.transform.position = new Vector3(0f, heightM * 0.5f, stepZ + 10f);
                step.transform.localScale = new Vector3(20f, heightM, 20f);
                step.AddComponent<VehicleSurface>().Surface = AssetDatabase.LoadAssetAtPath<SurfaceDefinition>(Asphalt);
                Physics.SyncTransforms();
                v.ResetTo(new Vector3(0f, v.transform.position.y, 0f), Quaternion.identity);
                v.ForceForwardSpeed(kmh / 3.6f);
                h.Script.Policy = veh => new DriverIntent { Throttle = Mathf.Clamp01((kmh / 3.6f - veh.State.Speed) * 0.3f + 0.1f) };
                var probe = new Probe(v);
                for (int i = 0; i < h.StepsFor(6f) && v.transform.position.z < stepZ + 25f; i++)
                {
                    h.Step();
                    if (v.transform.position.z > stepZ - 6f) probe.Sample(v, h.Dt);   // from 6 m before the edge
                }
                return (probe, $"{heightM * 100f:0} cm step at {kmh:0} km/h ({hz:0} Hz): airborne {probe.Airborne}, max upward vy {probe.MaxUpVy:0.00} m/s, max |vy| {probe.MaxAbsVy:0.00} m/s, max wheel load {probe.MaxLoadOverWeight:0.00} x car weight, bump-stop hits {VehicleEventLog.Count("bump_stop")}, load clamps {VehicleEventLog.Count("load_clamp")}");
            }
            finally { Object.DestroyImmediate(step); VehicleEventLog.Enabled = false; }
        }

        [TestCase(30f)]
        [TestCase(60f)]
        [TestCase(100f)]
        public void A15cmKerbEdge_DoesNotLaunchTheCar(float kmh)
        {
            var (probe, line) = DriveOverStep(kmh, 0.15f);
            Debug.Log("[P2] " + line);
            Assert.IsFalse(probe.Airborne, "no airborne event over a 15 cm kerb edge");
            Assert.Less(probe.MaxUpVy, 2.5f, "the body is not thrown up by the kerb edge");
            Assert.Less(probe.MaxLoadOverWeight, 2.5f, "a kerb edge no longer drives a wheel into the 3 m g clamp (before P2: 3.00 at 60 and 100 km/h)");
        }

        [TestCase(30f)]
        [TestCase(60f)]
        [TestCase(100f)]
        public void A3cmSeam_IsDrivenOverQuietly(float kmh)
        {
            var (probe, line) = DriveOverStep(kmh, 0.03f);
            Debug.Log("[P2] " + line);
            Assert.IsFalse(probe.Airborne, "no airborne event across a 3 cm seam");
            Assert.Less(probe.MaxUpVy, 0.6f, "a 3 cm seam is not felt as a launch");
            Assert.Less(probe.MaxLoadOverWeight, 0.6f, "no wheel-load spike across a 3 cm seam, x car weight (before P2: 0.84 at 100 km/h)");
        }

        /// <summary>A speed hump: a ramp up over 1.5 m and back down over 1.5 m, <paramref name="heightM"/> high.</summary>
        static (Probe probe, string line) DriveOverHump(float kmh, float heightM)
        {
            using var h = Make();
            var v = h.Vehicle;
            VehicleEventLog.Reset(); VehicleEventLog.Enabled = true;
            float z0 = 40f, half = 1.5f;
            float alpha = Mathf.Atan2(heightM, half) * Mathf.Rad2Deg;
            var parts = new GameObject[2];
            try
            {
                for (int k = 0; k < 2; k++)
                {
                    float sign = k == 0 ? 1f : -1f;                                    // up-ramp, then down-ramp
                    var dir = new Vector3(0f, sign * Mathf.Sin(alpha * Mathf.Deg2Rad), Mathf.Cos(alpha * Mathf.Deg2Rad));
                    var normal = new Vector3(0f, Mathf.Cos(alpha * Mathf.Deg2Rad), -sign * Mathf.Sin(alpha * Mathf.Deg2Rad));
                    var mid = new Vector3(0f, heightM * 0.5f, z0 + half * 0.5f + (k == 0 ? 0f : half));
                    var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    cube.transform.SetPositionAndRotation(mid - normal * 0.05f, Quaternion.LookRotation(dir, normal));
                    cube.transform.localScale = new Vector3(20f, 0.1f, half / Mathf.Cos(alpha * Mathf.Deg2Rad));
                    cube.AddComponent<VehicleSurface>().Surface = AssetDatabase.LoadAssetAtPath<SurfaceDefinition>(Asphalt);
                    parts[k] = cube;
                }
                Physics.SyncTransforms();
                v.ResetTo(new Vector3(0f, v.transform.position.y, 0f), Quaternion.identity);
                v.ForceForwardSpeed(kmh / 3.6f);
                h.Script.Policy = veh => new DriverIntent { Throttle = Mathf.Clamp01((kmh / 3.6f - veh.State.Speed) * 0.3f + 0.1f) };
                var probe = new Probe(v);
                for (int i = 0; i < h.StepsFor(6f) && v.transform.position.z < z0 + 25f; i++)
                {
                    h.Step();
                    if (v.transform.position.z > z0 - 6f) probe.Sample(v, h.Dt);
                }
                return (probe, $"{heightM * 100f:0} cm hump at {kmh:0} km/h: airborne {probe.Airborne}, max upward vy {probe.MaxUpVy:0.00} m/s, max wheel load {probe.MaxLoadOverWeight:0.00} x weight, bump-stop hits {VehicleEventLog.Count("bump_stop")}, load clamps {VehicleEventLog.Count("load_clamp")}");
            }
            finally { foreach (var c in parts) if (c != null) Object.DestroyImmediate(c); VehicleEventLog.Enabled = false; }
        }

        [TestCase(40f, 0.08f)]
        [TestCase(60f, 0.08f)]
        [TestCase(100f, 0.08f)]
        [TestCase(40f, 0.15f)]
        [TestCase(60f, 0.15f)]
        [TestCase(100f, 0.15f)]
        public void ASpeedHump_DoesNotLaunchTheCar(float kmh, float heightM)
        {
            var (probe, line) = DriveOverHump(kmh, heightM);
            Debug.Log("[P2] " + line);
            Assert.IsFalse(probe.Airborne, "no airborne event over a speed hump (the pre-P2 damper launched a 15 cm hump at 100 km/h)");
            Assert.Less(probe.MaxUpVy, 1.5f, "the body is not thrown up by the hump");
            Assert.Less(probe.MaxLoadOverWeight, 2.0f, "no wheel is driven into the clamp by the hump");
        }

        [TestCase(50f)]
        [TestCase(120f)]
        public void TheLandingAndKerbBounds_HoldAtOtherPhysicsRates(float hz)
        {
            var (probe, line) = DriveOverStep(60f, 0.15f, hz);
            Debug.Log("[P2] " + line);
            Assert.IsFalse(probe.Airborne, $"no airborne event over a 15 cm kerb at {hz:0} Hz");
        }
    }
}
