using NUnit.Framework;
using UnityEngine;
using VeyraCity.Gameplay;
using Object = UnityEngine.Object;

namespace VeyraCity.Tests
{
    /// <summary>CB11: what needs MonoBehaviour messages (EditMode runs none): a pooled traffic or parked car comes back whole when re-enabled.</summary>
    public class VehicleHealthPlayModeTests
    {
        [Test]
        public void APooledCar_ComesBackWhole()
        {
            var go = new GameObject("ParkedCar");
            go.AddComponent<BoxCollider>();
            go.AddComponent<Rigidbody>().isKinematic = true;
            var p = ScriptableObject.CreateInstance<VehicleDurabilityProfile>();
            try
            {
                var health = go.AddComponent<VehicleHealth>();
                health.Bind(p, VehicleHealth.Kind.Parked);
                for (int i = 0; i < 3; i++) health.TakeHit(go.transform.position);
                Assert.AreEqual(VehicleHealth.State.Critical, health.Condition, "75 damage: Critical");
                go.SetActive(false);   // pooled
                go.SetActive(true);    // reused
                Assert.AreEqual(health.Max, health.Health, "back to full health");
                Assert.AreEqual(VehicleHealth.State.Healthy, health.Condition);
            }
            finally
            {
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(p);
            }
        }
    }
}
