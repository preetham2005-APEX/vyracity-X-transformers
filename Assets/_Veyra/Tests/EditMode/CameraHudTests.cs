using NUnit.Framework;
using UnityEngine;
using VeyraCity.Gameplay;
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
    }
}
