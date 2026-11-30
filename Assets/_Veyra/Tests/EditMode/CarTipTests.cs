using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using VeyraCity.AI;
using VeyraCity.Core;
using VeyraCity.Gameplay;

namespace VeyraCity.Tests
{
    /// <summary>
    /// T1 (session 2B): a traffic or parked car knocked onto its side or roof rests on the road, not half sunk into it (the wrecked
    /// police car in Screenshots/2026-11-30_RD3/after/crash_zoom.png). Every traffic model, built as TrafficSystem builds it, dropped
    /// from 1 m on its side and on its roof onto a flat road: after 4 s no vertex of its first LOD is more than 2 cm below the surface.
    /// </summary>
    public class CarTipTests
    {
        SimulationMode saved;
        GameObject ground;

        [SetUp]
        public void SetUp()
        {
            saved = Physics.simulationMode;
            Physics.simulationMode = SimulationMode.Script;
            ground = new GameObject("TipTestGround");
            var box = ground.AddComponent<BoxCollider>();
            box.size = new Vector3(200f, 1f, 200f);
            ground.transform.position = new Vector3(30000f, -0.5f, 0f);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(ground);
            Physics.simulationMode = saved;
        }

        static float LowestVertex(GameObject car)
        {
            var renderers = new List<Renderer>();
            var lod = car.GetComponentInChildren<LODGroup>();
            if (lod != null && lod.GetLODs().Length > 0) renderers.AddRange(lod.GetLODs()[0].renderers);
            else renderers.AddRange(car.GetComponentsInChildren<Renderer>());
            float min = float.MaxValue;
            foreach (var r in renderers)
            {
                var mf = r != null ? r.GetComponent<MeshFilter>() : null;
                if (mf == null || mf.sharedMesh == null || !mf.sharedMesh.isReadable) { if (r != null) min = Mathf.Min(min, r.bounds.min.y); continue; }
                var m = r.transform.localToWorldMatrix;
                foreach (var v in mf.sharedMesh.vertices) min = Mathf.Min(min, m.MultiplyPoint3x4(v).y);
            }
            return min;
        }

        [Test]
        public void TippedTrafficCars_RestOnTheRoad_NotInIt()
        {
            var db = AssetDatabase.LoadAssetAtPath<GameDatabase>("Assets/_Veyra/Data/GameDatabase.asset");
            Assert.IsNotNull(db);
            Assert.Greater(db.TrafficModels.Length, 0);
            var report = new StringBuilder();
            var failures = new List<string>();
            foreach (var prefab in db.TrafficModels)
                foreach (var (label, roll) in new[] { ("side", 90f), ("roof", 180f) })
                {
                    var go = Object.Instantiate(prefab);
                    foreach (var col in go.GetComponentsInChildren<Collider>(true)) col.gameObject.layer = VeyraLayers.Vehicle;
                    var rb = go.GetComponent<Rigidbody>();
                    if (rb == null) rb = go.AddComponent<Rigidbody>();   // not ??: a missing component is a fake null in the Editor
                    rb.mass = 1350f;
                    rb.isKinematic = false;
                    var rolling = go.GetComponent<RollingBody>();
                    if (rolling == null) rolling = go.AddComponent<RollingBody>();
                    var hull = go.GetComponent<TippedHull>();
                    if (hull == null) hull = go.AddComponent<TippedHull>();   // as TrafficSystem.CreateCar and ParkedCars build them
                    hull.Build();   // Awake does not run on an EditMode instance
                    go.transform.SetPositionAndRotation(new Vector3(30000f, 1.6f, 0f), Quaternion.Euler(0f, 0f, roll));
                    Physics.SyncTransforms();
                    for (int i = 0; i < 400; i++) { hull.Tick(); rolling.Step(0.01f); Physics.Simulate(0.01f); }
                    float lowest = LowestVertex(go);
                    report.AppendLine($"{prefab.name,-24} {label}: lowest vertex {lowest:+0.000;-0.000} m, up.y {go.transform.up.y:+0.00;-0.00}, speed {rb.linearVelocity.magnitude:0.00} m/s");
                    if (lowest < -0.02f) failures.Add($"{prefab.name} on its {label}: {lowest:0.000} m");
                    Object.DestroyImmediate(go);
                }
            Debug.Log("[T1] tipped cars\n" + report);
            Assert.IsEmpty(failures, "sunk into the road: " + string.Join("; ", failures));
        }
    }
}
