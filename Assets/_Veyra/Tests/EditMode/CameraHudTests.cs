using NUnit.Framework;
using UnityEngine;
using VeyraCity.Gameplay;
using VeyraCity.UI;
using Object = UnityEngine.Object;

namespace VeyraCity.Tests
{
    /// <summary>
    /// CAM-Q: the chase camera blends a mode change instead of cutting, frames higher and further back while the assault form is
    /// out, and puts the bonnet eye clear of the car's own colliders. CB19-Q: HUD toasts merge repeats, and a hit lights the
    /// damage arc on its side.
    /// </summary>
    public class CameraHudTests
    {
        [Test]
        public void ChaseCamera_BlendsModeChanges_FramesCombat_HoodEyeClearOfTheBody()
        {
            using (var r = new CombatTestRig())
            {
                var go = new GameObject("Cam", typeof(Camera));
                try
                {
                    var cam = go.AddComponent<ChaseCamera>();
                    cam.SetTarget(r.H.Vehicle);
                    var t = r.H.Vehicle.transform;
                    Vector3 eye = t.TransformPoint(cam.HoodEye);
                    if (ChaseCamera.BodyTopAt(t, new Vector2(cam.HoodEye.x, cam.HoodEye.z), 5f, out float top))   // T5: over the visible body
                        Assert.AreEqual(top + ChaseCamera.HoodMeshClearance, cam.HoodEye.y, 0.01f, "the bonnet eye sits just over the visible body");
                    else
                        foreach (var c in Physics.OverlapSphere(eye, ChaseCamera.HoodClearance - 0.01f))
                            Assert.AreNotEqual(r.H.Vehicle.Body, c.attachedRigidbody, "the bonnet eye is clear of the car's own colliders: " + c.name);
                    for (int i = 0; i < 50; i++) cam.Tick(0.02f);   // the chase framing settles
                    Vector3 chase = go.transform.position;
                    float total = Vector3.Distance(chase, eye);
                    Assert.Greater(total, 1f);
                    cam.SetMode(ChaseCamera.Mode.Bonnet);
                    cam.Tick(0.02f);
                    Assert.Less(Vector3.Distance(chase, go.transform.position), total * 0.2f, "no cut: one frame in, the view has barely moved");
                    for (int i = 0; i < 25; i++) cam.Tick(0.02f);
                    Assert.Less(Vector3.Distance(go.transform.position, eye), 0.01f, "after the blend it is at the bonnet eye");
                    cam.SetMode(ChaseCamera.Mode.Chase);
                    for (int i = 0; i < 40; i++) cam.Tick(0.02f);
                    float plain = go.transform.position.y - t.position.y;
                    cam.Combat = true;
                    for (int i = 0; i < 60; i++) cam.Tick(0.02f);
                    float combat = go.transform.position.y - t.position.y;
                    Debug.Log($"[CAM-Q] chase height {plain:0.00} m, combat {combat:0.00} m, hood eye {cam.HoodEye}");
                    Assert.AreEqual(ChaseCamera.CombatHeight, combat, 0.25f, "combat framing height");
                    Assert.Greater(combat, plain + 0.5f, "higher than the plain chase view");
                }
                finally { Object.DestroyImmediate(go); }
            }
        }

        [Test]
        public void HoodEye_SitsOverTheVisibleBody_NotOverTheConvexHull()
        {
            // T5 (BUG-182): a convex hull reaches far above the bonnet; the eye follows the render mesh instead
            using (var r = new CombatTestRig())
            {
                var t = r.H.Vehicle.transform;
                foreach (Transform child in t.GetComponentsInChildren<Transform>(true))
                    if (child != t && child.name.StartsWith("Body")) child.name = "Old" + child.name;   // only the test's body below counts
                var body = new GameObject("Body_LOD0");
                body.transform.SetParent(t, false);
                var quad = new Mesh { name = "BonnetQuad" };
                quad.vertices = new[] { new Vector3(-1f, 0.9f, -3f), new Vector3(1f, 0.9f, -3f), new Vector3(1f, 0.9f, 3f), new Vector3(-1f, 0.9f, 3f) };
                quad.triangles = new[] { 0, 2, 1, 0, 3, 2 };
                body.AddComponent<MeshFilter>().sharedMesh = quad;
                var hull = new GameObject("UCX_TestHull");
                hull.transform.SetParent(t, false);
                hull.AddComponent<BoxCollider>().size = new Vector3(2f, 3.2f, 5f);   // a hull top 1.6 m over the car's origin
                try
                {
                    Assert.IsTrue(ChaseCamera.BodyTopAt(t, new Vector2(0f, 1f), 5f, out float top), "the ray meets the body");
                    Assert.AreEqual(0.9f, top, 1e-3f, "the bonnet's height");
                    Vector3 eye = ChaseCamera.HoodEyeFor(r.H.Vehicle);
                    Assert.AreEqual(0.9f + ChaseCamera.HoodMeshClearance, eye.y, 1e-3f, "just over the bonnet, inside the hull's box (not 1.8 m up)");
                    Assert.IsFalse(ChaseCamera.BodyTopAt(t, new Vector2(0f, 9f), 5f, out _), "nothing past the body");
                }
                finally { Object.DestroyImmediate(body); Object.DestroyImmediate(hull); Object.DestroyImmediate(quad); }
            }
        }

        [Test]
        public void CameraCollision_OnlyStaticGeometryPullsTheCameraIn()
        {
            // T5 (rest of BUG-182): far traffic and parked cars are kinematic bodies; they never pull the chase camera in, a wall does
            using (var r = new CombatTestRig())
            {
                var go = new GameObject("Cam", typeof(Camera));
                var block = GameObject.CreatePrimitive(PrimitiveType.Cube);
                try
                {
                    var cam = go.AddComponent<ChaseCamera>();
                    cam.SetTarget(r.H.Vehicle);
                    for (int i = 0; i < 50; i++) cam.Tick(0.02f);
                    var t = r.H.Vehicle.transform;
                    float free = Vector3.Distance(go.transform.position, t.position);
                    block.transform.position = t.position - t.forward * 3.2f + Vector3.up * 1.6f;   // between the car and the camera
                    block.transform.localScale = new Vector3(4f, 3f, 0.5f);
                    var rb = block.AddComponent<Rigidbody>();
                    rb.isKinematic = true;   // a far traffic car or a parked car
                    Physics.SyncTransforms();
                    for (int i = 0; i < 10; i++) cam.Tick(0.02f);
                    Assert.AreEqual(free, Vector3.Distance(go.transform.position, t.position), 0.3f, "a kinematic body does not pull the camera in");
                    Object.DestroyImmediate(rb);   // the same block as static geometry
                    Physics.SyncTransforms();
                    for (int i = 0; i < 10; i++) cam.Tick(0.02f);
                    Assert.Less(Vector3.Distance(go.transform.position, t.position), free - 1f, "a wall does");
                }
                finally { Object.DestroyImmediate(go); Object.DestroyImmediate(block); }
            }
        }

        [Test]
        public void HitMarkers_PulseThenSettle()
        {
            Assert.Greater(HudController.MarkerPulse(0f), 1.3f, "T5: a hit marker starts big");
            Assert.AreEqual(1f, HudController.MarkerPulse(0.2f), 1e-4f, "and settles within a fifth of a second");
        }

        [Test]
        public void HudToasts_MergeRepeats_DamageArcsBySide()
        {
            HudController.SplitToast("NEAR MISS  +5", out string key, out long value, out bool numeric);
            Assert.AreEqual("NEAR MISS", key);
            Assert.AreEqual(5, value);
            Assert.IsTrue(numeric);
            HudController.SplitToast("DRIFT +1,200", out key, out value, out numeric);
            Assert.AreEqual("DRIFT", key);
            Assert.AreEqual(1200, value, "thousands separators");
            HudController.SplitToast("RECOVERED TO THE ROAD", out key, out _, out numeric);
            Assert.AreEqual("RECOVERED TO THE ROAD", key);
            Assert.IsFalse(numeric);
            Assert.AreEqual("NEAR MISS ×4  +20", HudController.MergedToast("NEAR MISS", 4, 20, true));
            Assert.AreEqual("RECOVERED TO THE ROAD ×2", HudController.MergedToast("RECOVERED TO THE ROAD", 2, 0, false));
            Assert.AreEqual(0, HudController.DamageSector(10f), "ahead");
            Assert.AreEqual(1, HudController.DamageSector(100f), "right");
            Assert.AreEqual(2, HudController.DamageSector(-170f), "behind");
            Assert.AreEqual(3, HudController.DamageSector(-80f), "left");
        }
    }
}
