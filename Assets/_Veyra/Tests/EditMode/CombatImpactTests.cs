using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using VeyraCity.AI;
using VeyraCity.Gameplay;
using VeyraCity.VehiclePhysics;
using Object = UnityEngine.Object;

namespace VeyraCity.Tests
{
    /// <summary>
    /// CB 2.4: what a laser hit does. A traffic car crashes out of its lane and is pushed; a static collider is scorched
    /// and a loose body pushed; a car with a readable body is dented (and a car without one is left alone); walkers near
    /// an impact dive clear while far ones do not; the auto-aim locks onto a rival off-centre.
    /// CB 3.2: a walker the shot meets is knocked down, lies still, and returns to the pool. CB 3.3: a traffic car swerves,
    /// carries its scorch marks, and is wrecked (lifted, smoking) after enough hits. CB 4.2: while firing, the auto-aim
    /// tracks a walker in its narrower cone; every hit is counted by kind for the session log line.
    /// </summary>
    public class CombatImpactTests
    {
        static (GameObject go, TrafficCar car, Rigidbody rb) TrafficBody(Vector3 at)
        {
            var go = new GameObject("TrafficCar");
            go.transform.position = at;
            go.AddComponent<BoxCollider>().size = new Vector3(1.8f, 1.4f, 4.4f);
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = 1300f;
            rb.isKinematic = true;   // driving its lane
            var car = go.AddComponent<TrafficCar>();
            Physics.SyncTransforms();
            return (go, car, rb);
        }

        /// <summary>Impulses reach a body's velocity on the next physics step: step once in script mode.</summary>
        static void StepPhysics()
        {
            var mode = Physics.simulationMode;
            Physics.simulationMode = SimulationMode.Script;
            try { Physics.Simulate(0.01f); }
            finally { Physics.simulationMode = mode; }
        }

        [Test]
        public void TrafficCar_Hit_CrashesOutOfItsLane_AndIsPushed()
        {
            var (go, car, rb) = TrafficBody(new Vector3(500f, 0.7f, 0f));
            try
            {
                car.Hit(go.transform.position, new Vector3(0f, 0f, 2600f));
                Assert.IsTrue(car.Crashed, "crashed");
                Assert.IsFalse(rb.isKinematic, "a loose body now");
                StepPhysics();
                Assert.AreEqual(2600f / 1300f, rb.linearVelocity.z, 0.05f, "pushed by impulse / mass");
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void LaserImpacts_RouteEachKindOfHit()
        {
            CombatTestRig.ActivateLibrary();
            var profile = ScriptableObject.CreateInstance<CombatFormProfile>();
            var fx = CombatFxPool.Create(profile, null);
            var (trafficGo, car, trafficRb) = TrafficBody(new Vector3(500f, 0.7f, 20f));
            var loose = new GameObject("Crate");
            loose.transform.position = new Vector3(520f, 0.5f, 0f);
            var looseCol = loose.AddComponent<BoxCollider>();
            var looseRb = loose.AddComponent<Rigidbody>();
            looseRb.mass = 100f;
            var wall = new GameObject("COL_Wall");
            wall.transform.position = new Vector3(540f, 1f, 0f);
            var wallCol = wall.AddComponent<BoxCollider>();
            Physics.SyncTransforms();
            try
            {
                Assert.AreEqual(ImpactKind.Traffic, LaserImpacts.Apply(new LaserImpact { Point = trafficGo.transform.position, Normal = Vector3.back,
                    Direction = Vector3.forward, Collider = trafficGo.GetComponent<Collider>(), Body = trafficRb, Impulse = 2600f }, fx));
                Assert.IsTrue(car.Crashed, "a traffic car crashes out of its lane");
                Assert.AreEqual(ImpactKind.Body, LaserImpacts.Apply(new LaserImpact { Point = loose.transform.position, Normal = Vector3.back,
                    Direction = Vector3.forward, Collider = looseCol, Body = looseRb, Impulse = 500f }, fx));
                StepPhysics();
                Assert.AreEqual(2f, trafficRb.linearVelocity.z, 0.05f, "and is pushed");
                Assert.AreEqual(5f, looseRb.linearVelocity.z, 0.05f, "a loose body is pushed");
                Assert.AreEqual(1, fx.ScorchCount, "the traffic car carries a mark (CB 3.3); a loose crate gets none");

                Assert.AreEqual(ImpactKind.Static, LaserImpacts.Apply(new LaserImpact { Point = wall.transform.position, Normal = Vector3.back,
                    Direction = Vector3.forward, Collider = wallCol, Body = null, Impulse = 2600f }, fx));
                Assert.AreEqual(2, fx.ScorchCount, "static geometry is scorched");
                Assert.AreEqual(3, fx.ImpactCount, "every hit flashes");
            }
            finally
            {
                Object.DestroyImmediate(trafficGo);
                Object.DestroyImmediate(loose);
                Object.DestroyImmediate(wall);
                Object.DestroyImmediate(fx.gameObject);
                Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void TrafficCar_IsWreckedAfterEnoughHits_TipsOverAndSmokes()
        {
            CombatTestRig.ActivateLibrary();
            var profile = ScriptableObject.CreateInstance<CombatFormProfile>();
            var fx = CombatFxPool.Create(profile, null);
            var (go, car, rb) = TrafficBody(new Vector3(500f, 0.7f, 60f));
            try
            {
                var hit = new LaserImpact
                {
                    Point = go.transform.position + Vector3.back * 2.2f, Normal = Vector3.back, Direction = Vector3.forward,
                    Collider = go.GetComponent<Collider>(), Body = rb, Impulse = profile.ImpulseNs,
                };
                for (int i = 0; i < profile.TrafficHitsToWreck - 1; i++) LaserImpacts.Apply(hit, fx, null, profile);
                Assert.IsFalse(car.Wrecked, "not before the last hit");
                Assert.AreEqual(0, fx.Smoking);
                StepPhysics();
                Assert.Greater(Mathf.Abs(rb.angularVelocity.y), 0.2f, "a hit on the centre line still makes it swerve");

                Assert.AreEqual(ImpactKind.Wreck, LaserImpacts.Apply(hit, fx, null, profile), "reported as the wrecking hit");
                Assert.IsTrue(car.Wrecked, "wrecked on the last hit");
                Assert.AreEqual(1, fx.Smoking, "and smoking");
                StepPhysics();
                Assert.Greater(rb.linearVelocity.y, 1f, "the wreck is lifted");
                Assert.AreEqual(profile.TrafficHitsToWreck, fx.ScorchCount, "every hit left a mark that rides on the car");

                float vz = rb.linearVelocity.z;
                LaserImpacts.Apply(hit, fx, null, profile);
                StepPhysics();
                Assert.AreEqual(profile.ImpulseNs / rb.mass, rb.linearVelocity.z - vz, 0.1f,
                                "a wreck takes only the normal push, not the traffic push (CB 5.2: no juggling)");

                go.SetActive(false);   // the traffic system pools it after 10 s
                fx.Tick(0.1f);
                Assert.AreEqual(0, fx.Smoking, "the smoke stops when the car is cleared");
            }
            finally
            {
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(fx.gameObject);
                Object.DestroyImmediate(profile);
            }
        }

        /// <summary>A readable 2 x 2 m grid named Body_LOD0 on the car's nose (z = +2 m, facing forward).</summary>
        static Mesh NoseGrid()
        {
            const int n = 21;
            var v = new Vector3[n * n];
            var tris = new List<int>();
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    v[y * n + x] = new Vector3(-1f + 2f * x / (n - 1), -0.2f + 2f * y / (n - 1), 2f);
                    if (x < n - 1 && y < n - 1)
                    {
                        int i = y * n + x;
                        tris.AddRange(new[] { i, i + n, i + 1, i + 1, i + n, i + n + 1 });
                    }
                }
            var m = new Mesh { name = "NoseGrid", vertices = v };
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            return m;
        }

        [Test]
        public void CarDamage_ApplyImpact_DentsAReadableBody()
        {
            CombatTestRig.ActivateLibrary();
            var def = CombatTestRig.KiteDefinition();
            var surface = CombatTestRig.DryAsphalt();
            if (def == null || surface == null) Assert.Ignore("vehicle data assets missing");
            var vc = VehicleFactory.Create(def, null, surface, Vector3.zero, Quaternion.identity, interpolate: false);
            var body = new GameObject("Body_LOD0");
            body.transform.SetParent(vc.transform, false);
            var grid = NoseGrid();
            body.AddComponent<MeshFilter>().sharedMesh = grid;
            body.AddComponent<MeshRenderer>();
            var damage = vc.gameObject.AddComponent<CarDamage>();
            damage.Bind(vc);
            var before = grid.vertices;

            damage.ApplyImpact(new Vector3(0f, 0.8f, 2f), Vector3.forward, 0.35f);

            var after = body.GetComponent<MeshFilter>().sharedMesh.vertices;
            float deepest = 0f;
            for (int i = 0; i < before.Length; i++) deepest = Mathf.Max(deepest, before[i].z - after[i].z);
            Assert.Greater(deepest, 0.02f, "the body is dented inward at the hit");
            Assert.LessOrEqual(deepest, damage.MaxDepth + 1e-4f, "never deeper than a crash dent");
            Assert.Greater(damage.Damage01, 0f, "damage is counted");
            Object.DestroyImmediate(vc.gameObject);
            Object.DestroyImmediate(grid);
        }

        [Test]
        public void CarDamage_ApplyImpact_OnACarWithoutABodyMesh_DoesNothing()
        {
            var def = CombatTestRig.KiteDefinition();
            var surface = CombatTestRig.DryAsphalt();
            if (def == null || surface == null) Assert.Ignore("vehicle data assets missing");
            var vc = VehicleFactory.Create(def, null, surface, Vector3.zero, Quaternion.identity, interpolate: false);
            var damage = vc.gameObject.AddComponent<CarDamage>();
            damage.Bind(vc);
            Assert.DoesNotThrow(() => damage.ApplyImpact(new Vector3(0f, 0.8f, 2f), Vector3.forward, 1f));
            Assert.AreEqual(0f, damage.Damage01);
            Object.DestroyImmediate(vc.gameObject);
        }

        [Test]
        public void Pedestrians_Alarm_NearbyWalkersDive_FarOnesDoNot()
        {
            CombatTestRig.ActivateLibrary();
            var go = new GameObject("Walkers");
            var walkers = go.AddComponent<Pedestrians>();
            walkers.Active = false;
            walkers.SpawnWaitingAt(new Vector3(3f, 0f, 0f), 0f);
            walkers.SpawnWaitingAt(new Vector3(40f, 0f, 0f), 0f);
            Assert.AreEqual(1, walkers.Alarm(Vector3.zero, LaserImpacts.PanicRadius), "only the walker within the panic radius reacts");
            Assert.AreEqual(0, walkers.Alarm(Vector3.zero, LaserImpacts.PanicRadius), "a walker already diving is not re-triggered");
            Assert.AreEqual(1, walkers.AlarmsRaised);
            Object.DestroyImmediate(go);
        }

        [Test]
        public void Firing_NearAWalker_OutsideTheAimCone_MakesThemPanic()
        {
            CombatTestRig.ActivateLibrary();
            var go = new GameObject("Walkers");
            var walkers = go.AddComponent<Pedestrians>();
            walkers.Active = false;
            using (var r = new CombatTestRig(walkers))
            {
                r.H.AddWall(new Vector3(0f, 2f, 25f), new Vector3(8f, 4f, 0.5f), 0f);
                walkers.SpawnWaitingAt(new Vector3(4f, 0f, 22f), 0f);   // 4 m beside the impact, 10 degrees off the nose (cone 8)
                r.Deploy();
                r.Trigger.Fire = true;
                r.Run(0.3f);
                r.Trigger.Fire = false;
                r.Run(0.3f);
                Assert.Greater(r.Combat.Fx.ScorchCount, 0, "the shots hit the wall");
                Assert.Greater(walkers.AlarmsRaised, 0, "the walker near the impact dived clear");
                Assert.IsNull(r.Combat.Target, "no vehicle to track");
                Assert.AreEqual(-1, r.Combat.TargetWalker, "outside the walker cone, so not tracked");
                Assert.AreEqual(0, walkers.KnockedDown, "a walker beside the line of fire is not hit");
            }
            Object.DestroyImmediate(go);
        }

        [Test]
        public void Pedestrians_Raycast_FindsTheWalkerInLine_AndKnockDownReturnsThemToThePool()
        {
            CombatTestRig.ActivateLibrary();
            var go = new GameObject("Walkers");
            var walkers = go.AddComponent<Pedestrians>();
            walkers.Active = false;
            try
            {
                var inLine = walkers.SpawnWaitingAt(new Vector3(0f, 0f, 20f), 0f);
                walkers.SpawnWaitingAt(new Vector3(3f, 0f, 20f), 0f);
                var eye = new Vector3(0f, 1.2f, 0f);
                Assert.IsTrue(walkers.Raycast(eye, Vector3.forward, 100f, out float d, out int w), "the walker in line is met");
                Assert.AreEqual(19.6f, d, 0.02f, "at the front of their body (0.4 m hit radius)");
                Assert.IsTrue(walkers.NearestInCone(new Vector3(0f, 1.4f, 0f), Vector3.forward, 8f, 60f, out int aimed, out Vector3 chest),
                              "the auto-aim finds someone in its cone");
                Assert.AreEqual(w, aimed, "the walker on the centre line, not the one 3 m aside (8.5 degrees)");
                Assert.That(chest.y, Is.InRange(0.9f, 1.2f), "aimed at the chest");
                Assert.IsFalse(walkers.Raycast(eye, Vector3.forward, 15f, out _, out _), "out of reach");
                Assert.IsFalse(walkers.Raycast(new Vector3(0f, 2.5f, 0f), Vector3.forward, 100f, out _, out _), "over their head");

                Assert.IsTrue(walkers.KnockDown(w, eye + Vector3.forward * d, Vector3.forward * 5f), "knocked down");
                Assert.IsFalse(walkers.KnockDown(w, eye + Vector3.forward * d, Vector3.forward * 5f), "not twice");
                Assert.AreEqual(1, walkers.KnockedDown);
                Assert.IsFalse(walkers.Raycast(eye, Vector3.forward, 100f, out _, out _), "a downed walker is not met again");
                Assert.AreEqual(1, walkers.Alarm(new Vector3(0f, 0f, 20f), 5f), "only the standing walker dives; the downed one is skipped");

                walkers.StepDowned(0.4f);
                Assert.Greater(Vector3.Angle(inLine.up, Vector3.up), 80f, "they fall flat");
                Assert.Greater(inLine.position.z, 20.5f, "thrown along the shot");
                for (int i = 0; i < 40; i++) walkers.StepDowned(0.1f);
                Assert.IsFalse(inLine.gameObject.activeSelf, "after about 3.6 s they are back in the pool");
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void Firing_AtAWalkerInLine_KnocksThemDown()
        {
            CombatTestRig.ActivateLibrary();
            var go = new GameObject("Walkers");
            var walkers = go.AddComponent<Pedestrians>();
            walkers.Active = false;
            using (var r = new CombatTestRig(walkers))
            {
                r.H.AddWall(new Vector3(0f, 2f, 40f), new Vector3(8f, 4f, 0.5f), 0f);
                var person = walkers.SpawnWaitingAt(new Vector3(0f, 0f, 25f), 180f);   // in the line of fire, facing the car
                r.Deploy();
                r.Trigger.Fire = true;
                r.Run(0.3f);
                r.Trigger.Fire = false;
                r.Run(0.3f);
                walkers.StepDowned(0.5f);
                Assert.AreEqual(1, walkers.KnockedDown, "the walker in the line of fire is knocked down");
                Assert.Greater(Vector3.Angle(person.up, Vector3.up), 60f, "and falls");
                Assert.Greater(r.Combat.Fx.ScorchCount, 0, "the next shots pass on to the wall");
                Assert.AreEqual(-1, r.Combat.TargetWalker, "a downed walker is let go");
            }
            Object.DestroyImmediate(go);
        }

        [Test]
        public void AutoAim_TracksAWalkerOffTheShotLine_OnlyWhileTheTriggerIsHeld()
        {
            CombatTestRig.ActivateLibrary();
            var go = new GameObject("Walkers");
            var walkers = go.AddComponent<Pedestrians>();
            walkers.Active = false;
            using (var r = new CombatTestRig(walkers))
            {
                walkers.SpawnWaitingAt(new Vector3(2.5f, 0f, 25f), 180f);   // ~6 degrees right of the nose, off the shot line
                r.Deploy();
                r.Run(0.3f);
                Assert.AreEqual(-1, r.Combat.TargetWalker, "not tracked while the trigger is up");
                r.Trigger.Fire = true;
                r.Run(0.6f);
                r.Trigger.Fire = false;
                r.Run(0.3f);
                walkers.StepDowned(0.3f);
                Assert.AreEqual(1, walkers.KnockedDown, "the turret turned to them and a shot knocked them down");
                Assert.AreEqual(1, r.Combat.Hits(ImpactKind.Walker), "counted as a hit on a person");
                StringAssert.IsMatch(@"^\[Combat\] session: \d+ shots; hits: traffic 0 \(0 wrecked\), people 1,", r.Combat.SessionLine(),
                                     "the log line counts it (written by OnDestroy in play: CombatPlayModeTests)");
            }
            Object.DestroyImmediate(go);
        }

        [Test]
        public void AutoAim_LocksOntoARivalOffCentre_AndHitsIt()
        {
            var def = CombatTestRig.KiteDefinition();
            var surface = CombatTestRig.DryAsphalt();
            if (def == null || surface == null) Assert.Ignore("vehicle data assets missing");
            var rival = VehicleFactory.Create(def, null, surface, new Vector3(3f, 0.05f, 22f), Quaternion.identity, interpolate: false);
            rival.ManualStepping = true;
            Physics.SyncTransforms();
            using (var r = new CombatTestRig(null, new List<VehicleController> { rival }))
            {
                var hitBodies = new List<Rigidbody>();
                r.Combat.Impact += hit => hitBodies.Add(hit.Body);
                r.Deploy();
                r.Trigger.Fire = true;
                r.Run(0.6f);
                Assert.AreSame(rival.Body, r.Combat.Target, "the rival 8 degrees right of the nose is tracked");
                Assert.Greater(r.Combat.Form.Turret.Yaw.localEulerAngles.y, 3f, "the turret turned toward it");
                Assert.Contains(rival.Body, hitBodies, "and the shots land on it");
            }
            Object.DestroyImmediate(rival.gameObject);
        }
    }
}
