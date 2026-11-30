using NUnit.Framework;
using UnityEngine;
using VeyraCity.AI;
using VeyraCity.Core;

namespace VeyraCity.Tests
{
    /// <summary>
    /// P5: a dynamic traffic or parked car stands on its wheels (not on its belly 0.22 m lower), grips sideways, rolls when pushed and
    /// stops with the brake: the rolling support that replaces the infinite-mass kinematic body for the cars near a driven car.
    /// </summary>
    public class RollingBodyTests
    {
        SimulationMode saved;
        GameObject ground, car;
        Rigidbody rb;
        RollingBody rolling;

        [SetUp]
        public void SetUp()
        {
            saved = Physics.simulationMode;
            Physics.simulationMode = SimulationMode.Script;
            ground = new GameObject("RollingTestGround");
            var box = ground.AddComponent<BoxCollider>();
            box.size = new Vector3(2000f, 1f, 2000f);
            ground.transform.position = new Vector3(0f, -0.5f, 0f);
            car = new GameObject("RollingTestCar");
            car.layer = VeyraLayers.Vehicle;
            var body = car.AddComponent<BoxCollider>();
            body.size = new Vector3(1.8f, 1.4f, 4.4f);
            body.center = new Vector3(0f, 0.9f, 0f);   // bottom 0.2 m above the model's ground, like the imported cars
            rb = car.AddComponent<Rigidbody>();
            rb.mass = 1350f;
            rolling = car.AddComponent<RollingBody>();
            Physics.SyncTransforms();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(car);
            Object.DestroyImmediate(ground);
            Physics.simulationMode = saved;
        }

        void Run(float seconds)
        {
            const float dt = 0.01f;
            for (int i = 0; i < Mathf.RoundToInt(seconds / dt); i++) { rolling.Step(dt); Physics.Simulate(dt); }
        }

        [Test]
        public void ACarStandsOnItsWheels_NotOnItsBelly()
        {
            Run(3f);
            Debug.Log($"[P5] standing: origin height {car.transform.position.y:0.000} m, wheels down {rolling.Grounded}, speed {rb.linearVelocity.magnitude:0.000} m/s");
            Assert.AreEqual(4, rolling.Grounded);
            Assert.AreEqual(0f, car.transform.position.y, 0.03f, "the origin (the model's ground) stays at the road: the body collider is not lowered onto it");
            Assert.Less(rb.linearVelocity.magnitude, 0.05f, "and it stands still");
        }

        [Test]
        public void ASidewaysShove_IsGrippedAndTheCarDoesNotRoll()
        {
            Run(1f);
            rb.linearVelocity = car.transform.right * 5f;
            Run(2f);
            Debug.Log($"[P5] sideways shove: speed after 2 s {rb.linearVelocity.magnitude:0.00} m/s, up.y {car.transform.up.y:0.000}");
            Assert.Less(rb.linearVelocity.magnitude, 0.3f, "the tyres grip: a car does not slide sideways for ever");
            Assert.Greater(car.transform.up.y, 0.95f, "and it is not tipped over by the grip");
        }

        [Test]
        public void ARollingCar_CoastsWithoutTheBrake_AndStopsWithIt()
        {
            Run(1f);
            rb.linearVelocity = car.transform.forward * 6f;
            Run(3f);
            float coast = rb.linearVelocity.magnitude;
            rolling.Brake = 1f;
            Run(2f);
            float braked = rb.linearVelocity.magnitude;
            Debug.Log($"[P5] rolling: 6 m/s -> {coast:0.00} m/s after 3 s with no brake, {braked:0.00} m/s 2 s after the parking brake");
            Assert.Greater(coast, 4f, "it rolls on its wheels (a body on its belly would stop in about 1 s)");
            Assert.Less(braked, 0.1f, "the brake holds it");
        }

        /// <summary>Tilts the ground to <paramref name="grade"/> (rising toward +Z) and stands the car on it, turned by <paramref name="yaw"/> degrees before the tilt.</summary>
        void OnSlope(float grade, float yaw)
        {
            var tilt = Quaternion.Euler(-Mathf.Atan(grade) * Mathf.Rad2Deg, 0f, 0f);
            ground.transform.rotation = tilt;
            car.transform.SetPositionAndRotation(Vector3.zero, tilt * Quaternion.Euler(0f, yaw, 0f));
            Physics.SyncTransforms();
        }

        [TestCase(0.10f, 0f)]    // the steepest collector grade (CO max 10 %), nose uphill
        [TestCase(0.15f, 0f)]    // the MT / GR maximum
        [TestCase(0.10f, 90f)]   // side-on to a 10 % slope: the tyres' sideways grip holds it
        public void AParkedCar_OnASlope_HoldsStillForAMinute(float grade, float yaw)
        {
            OnSlope(grade, yaw);
            rolling.Brake = 1f;
            Run(2f);   // settles on its springs
            Vector3 start = car.transform.position;
            Run(60f);
            float drift = Vector3.Distance(car.transform.position, start);
            Debug.Log($"[P5] parked on {grade * 100f:0} % (yaw {yaw:0}): drift {drift * 100f:0.00} cm in 60 s, speed {rb.linearVelocity.magnitude:0.0000} m/s");
            Assert.Less(drift, 0.01f, "the parking brake and the sideways grip hold it where it stopped: no creep downhill");
        }

        [Test]
        public void AnUnbrakedCar_OnA10PercentGrade_RollsDownhill()
        {
            OnSlope(0.10f, 0f);
            rolling.Brake = 0f;
            Run(2f);
            float z0 = car.transform.position.z;
            Run(3f);
            float rolled = z0 - car.transform.position.z;
            Debug.Log($"[P5] unbraked on 10 %: rolled {rolled:0.00} m downhill in 3 s");
            Assert.Greater(rolled, 1f, "with no brake only rolling resistance holds it: it rolls back down");
        }

        [Test]
        public void SteeredFrontWheels_TurnTheCarAlongItsArc()
        {
            // the traffic lane servo steers the front wheels: a dynamic car must turn on its tyres (yaw rate v tan(delta) / wheelbase),
            // not stay on a straight line (four straight gripping wheels did, and every dynamic car ran wide off its junction curve)
            Run(1f);
            rb.linearVelocity = car.transform.forward * 7f;
            rolling.Steer = 0.2f;   // about 11 degrees to the right
            Vector3 f0 = car.transform.forward;
            Run(2f);
            float turned = Vector3.SignedAngle(f0, car.transform.forward, Vector3.up) * Mathf.Deg2Rad;
            float expected = 7f * Mathf.Tan(0.2f) / rolling.Wheelbase * 2f;
            // the rear axle does not steer, so on its tyres it moves straight along the car (the centre does not: on an arc it has the
            // car's body slip angle, about 0.1 rad here)
            Vector3 rearAxle = car.transform.TransformPoint(new Vector3(0f, 0f, -0.5f * rolling.Wheelbase));
            float slip = Mathf.Abs(Vector3.Dot(rb.GetPointVelocity(rearAxle), car.transform.right));
            Debug.Log($"[P5] steered 0.2 rad at 7 m/s for 2 s: turned {turned:0.00} rad (arc {expected:0.00}), rear-axle sideways slip {slip:0.00} m/s, speed {rb.linearVelocity.magnitude:0.00} m/s");
            Assert.Greater(turned, 0.6f * expected, "it turns right along its arc");
            Assert.Less(turned, 1.3f * expected, "and no faster than the arc");
            Assert.Less(slip, 0.3f, "on its tyres: the rear axle does not slide sideways");
        }

        /// <summary>
        /// T4 (BUG-193): a traffic car promoted to a dynamic body keeps its lane speed along the ground, so its springs take no hit. A
        /// follower pitched 8 % off the surface handed the body a vertical speed that sank it well past the street-life test's 5 cm.
        /// </summary>
        [Test]
        public void APromotedCar_SettlesWithoutSinkingIntoItsSprings()
        {
            float Lowest(Vector3 v)
            {
                car.transform.SetPositionAndRotation(new Vector3(0f, 0.02f, 0f), Quaternion.identity);   // the follower's 2 cm lift
                rb.position = car.transform.position; rb.rotation = Quaternion.identity;
                rb.linearVelocity = v; rb.angularVelocity = Vector3.zero;
                Physics.SyncTransforms();
                float low = 1f;
                for (int i = 0; i < 150; i++) { rolling.Step(0.01f); Physics.Simulate(0.01f); low = Mathf.Min(low, car.transform.position.y); }
                return low;
            }
            var pitched = new Vector3(0f, -0.08f, 1f).normalized;
            float raw = 0.02f - Lowest(pitched * 15f), along = 0.02f - Lowest(TrafficCar.PromotionVelocity(pitched, 15f, Vector3.up));
            Debug.Log($"[T4] promotion at 15 m/s, follower pitched 8 %: drop {raw:0.000} m with its own velocity, {along:0.000} m along the ground");
            Assert.Greater(raw, 0.05f, "the follower's pitched velocity drives the body into its springs (the bug)");
            Assert.Less(along, 0.05f, "along the ground it settles within the street-life test's 5 cm");
        }
    }
}
