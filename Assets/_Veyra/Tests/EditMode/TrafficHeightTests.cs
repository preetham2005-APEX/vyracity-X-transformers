using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using VeyraCity.AI;
using VeyraCity.Core;
using VeyraCity.VehiclePhysics;
using VeyraCity.World;
using Object = UnityEngine.Object;

namespace VeyraCity.Tests
{
    /// <summary>
    /// T1 (BUG-191): a kinematic traffic car stands on the drive surface under its lane at every distance (it used to climb into the air
    /// where the surface sits above the road polyline and sink where it sits below), on junction curves too, and hands a car that
    /// already stands on the road to physics when it is promoted. Synthetic roads 20 km east of the city, so no real road is near.
    /// </summary>
    public class TrafficHeightTests
    {
        const float X0 = 20000f, Dt = 0.01f, Lane = 1.7f, Cruise = 15f;
        SimulationMode saved;
        readonly List<GameObject> made = new List<GameObject>();

        [SetUp] public void SetUp() { saved = Physics.simulationMode; Physics.simulationMode = SimulationMode.Script; }

        [TearDown]
        public void TearDown()
        {
            foreach (var g in made) if (g != null) Object.DestroyImmediate(g);
            made.Clear();
            Physics.simulationMode = saved;
        }

        /// <summary>A straight road along +Z at x = <paramref name="x"/>: polyline height = <paramref name="grade"/> * s.</summary>
        static RoadPath Road(string id, Vector3 start, Vector3 dir, float length, float grade, Func<float, float> extra = null)
        {
            var pts = new List<Vector3>();
            for (float s = 0f; s <= length + 0.01f; s += 10f) pts.Add(start + dir * s + Vector3.up * (grade * s + (extra != null ? extra(s) : 0f)));
            return new RoadPath { Data = new RoadJson { id = id, cls = "CO", width = 11f, lanes = 1 }, Path = new PolylinePath(pts.ToArray(), false), DesignWidth = 11f };
        }

        /// <summary>A drive-surface ribbon "DS_&lt;id&gt;_000" over the road: polyline + <paramref name="offset"/>(s), 12 m wide.</summary>
        GameObject Surface(RoadPath road, Func<float, float> offset, string name = null)
        {
            var v = new List<Vector3>(); var t = new List<int>();
            var path = road.Path;
            for (float s = 0f; s <= path.Length + 0.01f; s += 1f)
            {
                var c = path.PositionAt(s); var tan = path.TangentAt(s); var right = new Vector3(tan.z, 0f, -tan.x).normalized;
                c.y += offset(s);
                v.Add(c - right * 6f); v.Add(c + right * 6f);
            }
            for (int i = 0; i + 3 < v.Count; i += 2) { t.Add(i); t.Add(i + 2); t.Add(i + 1); t.Add(i + 1); t.Add(i + 2); t.Add(i + 3); }
            var mesh = new Mesh { name = "test_ds" };
            mesh.SetVertices(v); mesh.SetTriangles(t, 0); mesh.RecalculateNormals(); mesh.RecalculateBounds();
            var go = new GameObject(name ?? $"DS_{road.Data.id}_000");
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
            made.Add(go);
            return go;
        }

        TrafficCar Car(RoadPath road, float startS, out Rigidbody rb, out RollingBody rolling)
        {
            var go = new GameObject("TrafficHeightTestCar") { layer = VeyraLayers.Vehicle };
            var box = go.AddComponent<BoxCollider>();
            box.size = new Vector3(1.8f, 1.4f, 4.4f);
            box.center = new Vector3(0f, 0.9f, 0f);
            rb = go.AddComponent<Rigidbody>();
            rb.mass = 1350f;
            rolling = go.AddComponent<RollingBody>();
            var car = go.AddComponent<TrafficCar>();
            made.Add(go);
            Physics.SyncTransforms();
            car.Begin(road, startS, 1, Lane, Cruise, Color.white);
            return car;
        }

        /// <summary>
        /// Drives a kinematic car for <paramref name="seconds"/>; returns the worst |gap - 2 cm|, the gap being from its origin (its wheels'
        /// ground) to the surface under it (a ray against everything but vehicles; the hit nearest the car).
        /// </summary>
        static float Drive(TrafficCar car, RoadPath road, Func<float, float> offset, float seconds)
        {
            var all = new List<TrafficCar> { car };
            float worst = 0f;
            int hint = 0;
            string where = "";
            for (int i = 0; i < Mathf.RoundToInt(seconds / Dt); i++)
            {
                car.Step(Dt, all, null);
                Physics.Simulate(Dt);   // a kinematic MovePosition moves the transform only when physics steps
                float s = road.Path.Project(car.Pos, ref hint, 0);
                float surface = Under(car.Pos, road.Path.PositionAt(s).y + offset(s));
                float e = Mathf.Abs(car.Pos.y - (surface + GroundFollower.Lift));
                if (e > worst) { worst = e; where = $"s {s:0.00}, car y {car.Pos.y:0.000}, surface {surface:0.000}"; }
            }
            Debug.Log($"[T1] worst at {where}");
            return worst;
        }

        static readonly RaycastHit[] under = new RaycastHit[8];

        /// <summary>The surface under p (vehicles ignored) nearest p's height; <paramref name="fallback"/> when there is none.</summary>
        static float Under(Vector3 p, float fallback)
        {
            int n = Physics.RaycastNonAlloc(p + Vector3.up * 2f, Vector3.down, under, 6f, VeyraLayers.WorldMask, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue, y = fallback;
            for (int i = 0; i < n; i++) if (Mathf.Abs(under[i].point.y - p.y) < best) { best = Mathf.Abs(under[i].point.y - p.y); y = under[i].point.y; }
            return y;
        }

        void Check(Func<float, float> offset, string what, bool deckAbove = false, Func<float, float> polylineStep = null)
        {
            var road = Road("T1TEST", new Vector3(X0, 0f, 0f), Vector3.forward, 1200f, 0.02f, polylineStep);
            Surface(road, offset);
            if (deckAbove) Surface(Road("T1DECK", new Vector3(X0 - 30f, 6f, 400f), Vector3.right, 60f, 0f), _ => 0f);   // an overpass 6 m up
            Physics.SyncTransforms();
            var car = Car(road, 10f, out _, out _);
            float worst = Drive(car, road, offset, 60f);
            Debug.Log($"[T1] {what}: worst gap error {worst:0.000} m over 60 s ({car.Pos.z:0} m driven)");
            Assert.Less(worst, 0.03f, what);
            Assert.IsFalse(car.Expired);
        }

        [Test] public void Kinematic_OnASurface5cmAboveItsPolyline_StaysOnIt() => Check(_ => 0.05f, "surface +0.05 m", deckAbove: true);
        [Test] public void Kinematic_OnASurface5cmBelowItsPolyline_StaysOnIt() => Check(_ => -0.05f, "surface -0.05 m");

        [Test]
        public void Kinematic_AcrossA1mJunctionBlend_StaysOnIt() =>
            Check(s => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(300f, 330f, s)) - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(600f, 630f, s)), "1 m junction blend");

        [Test]
        public void Kinematic_AcrossA3mEasedAbutmentRamp_StaysOnIt() =>
            Check(s => 3f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(250f, 330f, s)), "3 m eased abutment ramp (3.75 % over the polyline)");

        /// <summary>A1 s 1634 (Crown Bridge): the road data's polyline jumps 2.4 m within 10 m while the drive surface stays smooth.</summary>
        [Test]
        public void Kinematic_WherePolylineStepsButSurfaceIsSmooth_StaysOnTheSurface()
        {
            Func<float, float> step = s => 2.4f * Mathf.Clamp01((s - 400f) / 10f);
            Check(s => -step(s), "polyline +2.4 m step over a smooth surface", polylineStep: step);
        }

        [Test]
        public void JunctionTurn_HasNoHeightJump()
        {
            // road A north to its end at z 400 on a surface 0.4 m above its polyline; road B east from x0+8, z 406, 0.3 m below its own
            var a = Road("T1A", new Vector3(X0, 0f, 0f), Vector3.forward, 400f, 0.01f);
            var b = Road("T1B", new Vector3(X0 + 8f, 3.6f, 406f), Vector3.right, 300f, 0f);
            Surface(a, _ => 0.4f);
            Surface(b, _ => -0.3f);
            Physics.SyncTransforms();
            var car = Car(a, 340f, out _, out _);
            car.QaPlanTurn(b, 40f, 1);
            var all = new List<TrafficCar> { car };
            float prevY = car.Pos.y, worst = 0f;
            bool turned = false;
            for (int i = 0; i < 1500 && !car.Expired; i++)
            {
                car.Step(Dt, all, null);
                Physics.Simulate(Dt);
                worst = Mathf.Max(worst, Mathf.Abs(car.Pos.y - prevY));
                prevY = car.Pos.y;
                turned |= car.Turning;
            }
            Debug.Log($"[T1] junction turn: largest height change per 0.01 s step {worst:0.000} m, turned {turned}, ended at {car.Pos}");
            Assert.IsTrue(turned, "the car took the junction curve");
            Assert.Greater(car.Pos.x, X0 + 30f, "and drove on along road B");
            Assert.LessOrEqual(worst, 0.03f);
        }

        [Test]
        public void Promotion_HandsOverACarStandingOnTheRoad()
        {
            var road = Road("T1TEST", new Vector3(X0, 0f, 0f), Vector3.forward, 1200f, 0f);   // flat: any vertical speed is a fall
            Func<float, float> offset = s => 0.6f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(50f, 90f, s));
            Surface(road, offset);
            Physics.SyncTransforms();
            var car = Car(road, 10f, out var rb, out var rolling);
            var all = new List<TrafficCar> { car };
            for (int i = 0; i < 1000; i++) { car.Step(Dt, all, null); Physics.Simulate(Dt); }   // 10 s kinematic, onto the raised part
            float before = rb.position.y;
            car.Promote();
            Assert.IsTrue(car.Dynamic);
            float maxVy = 0f, minY = before;
            for (int i = 0; i < 150; i++)
            {
                car.Step(Dt, all, null);
                rolling.Step(Dt);
                Physics.Simulate(Dt);
                maxVy = Mathf.Max(maxVy, Mathf.Abs(rb.linearVelocity.y));
                minY = Mathf.Min(minY, rb.position.y);
            }
            Debug.Log($"[T1] promotion: origin {before:0.000} m, lowest after {minY:0.000} m (drop {before - minY:0.000} m), worst vertical speed {maxVy:0.00} m/s");
            Assert.LessOrEqual(maxVy, 0.3f, "no fall and no launch");
            Assert.LessOrEqual(before - minY, 0.05f, "it already stood on the surface");
            Assert.IsFalse(car.Crashed, car.CrashReason);
        }

        /// <summary>BUG-258: a traffic car brakes for a hostile on the combat director's list standing in its lane 30 m ahead; without the
        /// list it drives on at cruise speed.</summary>
        [Test]
        public void Traffic_BrakesForAListedHostileInItsLane()
        {
            var road = Road("bug258", new Vector3(X0, 0f, 0f), Vector3.forward, 400f, 0f);
            Surface(road, s => 0f);
            float Run(bool listed)
            {
                var car = Car(road, 20f, out _, out _);
                var hostile = new GameObject("Bug258Hostile") { layer = VeyraLayers.Vehicle };
                hostile.AddComponent<Rigidbody>().isKinematic = true;
                var vc = hostile.AddComponent<VehicleController>();
                hostile.transform.position = car.Pos + car.Forward * 30f;
                var all = new List<TrafficCar> { car };
                var list = listed ? new List<VehicleController> { vc } : null;
                for (int i = 0; i < 400; i++) { car.Step(Dt, all, null, list); Physics.Simulate(Dt); }
                float speed = car.Speed;
                Object.DestroyImmediate(car.gameObject);
                Object.DestroyImmediate(hostile);
                return speed;
            }
            float free = Run(false), yielding = Run(true);
            Assert.That(free, Is.EqualTo(Cruise).Within(0.5f), "without the list the car keeps its cruise speed");
            Assert.Less(yielding, 4f, "a listed hostile 30 m ahead in its lane: under 4 m/s after 4 s");
        }
    }
}
