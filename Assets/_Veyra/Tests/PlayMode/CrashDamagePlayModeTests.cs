using System.Collections;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using VeyraCity.Assists;
using VeyraCity.Gameplay;
using VeyraCity.VehiclePhysics;
using VeyraCity.World;
using Object = UnityEngine.Object;

namespace VeyraCity.Tests
{
    /// <summary>
    /// T5: crash damage for human play, measured in the real player loop (EditMode runs no collision messages). The stock Kite with the
    /// arcade feel drives into walls and a parked car at set speeds; each run logs the speed at contact, the velocity change the car's
    /// <see cref="VehicleHealth"/> measured and the damage the player's car took with the shipped <c>VehicleDurability</c> asset.
    /// Target (BRIEF_SESSION2B T5): scrapes and bumps at city speed cost a few percent; 60+ km/h head-on hits hurt a lot.
    /// </summary>
    public class CrashDamagePlayModeTests
    {
        static T Load<T>(string path) where T : Object
        {
#if UNITY_EDITOR
            var a = UnityEditor.AssetDatabase.LoadAssetAtPath<T>(path);
            if (a == null) Assert.Ignore(path + " missing");
            return a;
#else
            Assert.Ignore("needs the editor's asset database");
            return null;
#endif
        }

        struct Run { public string Name; public float Kmh, ContactKmh, Dv, Damage; }

        [UnityTest]
        public IEnumerator Crashes_AreFairForHumanPlay()
        {
            var def = Load<VehicleDefinition>("Assets/_Veyra/Data/Vehicles/Kite_Stock_RWD.asset");
            var preset = Load<AssistPreset>("Assets/_Veyra/Data/Assists/Casual.asset");
            var surface = Load<SurfaceDefinition>("Assets/_Veyra/Data/Surfaces/dry_asphalt.asset");
            var feel = Load<HandlingFeel>("Assets/_Veyra/Data/Vehicles/HandlingFeel_Arcade.asset");
            var durability = Load<VehicleDurabilityProfile>("Assets/_Veyra/Data/Combat/VehicleDurability.asset");
            var ground = new GameObject("Ground");
            ground.AddComponent<BoxCollider>().size = new Vector3(3000f, 1f, 3000f);
            ground.transform.position = new Vector3(0f, -0.5f, 0f);
            ground.AddComponent<VehicleSurface>().Surface = surface;
            float timeScale = Time.timeScale;
            Time.timeScale = 2f;   // fixed steps are the same; the runs just take half the wall time
            // (name, target km/h, wall angle to the path in degrees; 0 = a parked 1,400 kg car in the lane)
            var cases = new (string name, float kmh, float angle)[]
            {
                ("scrape 15 deg at 50 km/h", 50f, 15f), ("wall 30 deg at 50 km/h", 50f, 30f), ("parked car at 25 km/h", 25f, 0f),
                ("head-on wall at 30 km/h", 30f, 90f), ("head-on wall at 60 km/h", 60f, 90f), ("head-on wall at 80 km/h", 80f, 90f),
            };
            var runs = new Run[cases.Length];
            try
            {
                for (int i = 0; i < cases.Length; i++)
                {
                    var (name, kmh, angle) = cases[i];
                    var car = VehicleFactory.Create(def, null, surface, new Vector3(0f, 0.05f, 0f), Quaternion.identity, interpolate: true);
                    car.Feel = feel;
                    float target = kmh / 3.6f;
                    var drv = car.gameObject.AddComponent<VehicleDriver>();
                    drv.Bind(car, new ScriptedDriver { Vehicle = car, Policy = v => new DriverIntent { Throttle = v.State.Speed < target ? 1f : 0f } }, preset);
                    var health = car.gameObject.AddComponent<VehicleHealth>();
                    health.Bind(durability, VehicleHealth.Kind.Car, drv);
                    health.IsPlayer = true;
                    const float hitZ = 130f;   // room to reach 80 km/h and coast a little
                    var obstacle = new GameObject("Obstacle");
                    if (angle <= 0f)
                    {
                        obstacle.transform.position = new Vector3(0f, 0.72f, hitZ);
                        obstacle.AddComponent<BoxCollider>().size = new Vector3(1.8f, 1.4f, 4.4f);
                        obstacle.AddComponent<Rigidbody>().mass = 1400f;
                    }
                    else
                    {
                        // a 300 m wall through the path at hitZ, running at `angle` to it
                        obstacle.transform.SetPositionAndRotation(new Vector3(0f, 1.5f, hitZ), Quaternion.Euler(0f, angle, 0f));
                        obstacle.AddComponent<BoxCollider>().size = new Vector3(1f, 3f, 300f);
                    }
                    float contactSpeed = 0f, t = 0f;
                    while (t < 20f && health.MaxCrashDv <= 0f)
                    {
                        contactSpeed = car.Body.linearVelocity.magnitude;   // the last frame before the first contact
                        t += Time.deltaTime;
                        yield return null;
                    }
                    yield return new WaitForSeconds(1.5f);   // any second contact of the same crash
                    runs[i] = new Run { Name = name, Kmh = kmh, ContactKmh = contactSpeed * 3.6f, Dv = health.MaxCrashDv, Damage = health.Max - health.Health };
                    Object.Destroy(car.gameObject);
                    Object.Destroy(obstacle);
                    yield return null;
                }
            }
            finally
            {
                Time.timeScale = timeScale;
                Object.Destroy(ground);
            }
            var sb = new StringBuilder($"[T5] crash damage, player car (VehicleDurability v{durability.TuningVersion}: {durability.CrashDamagePerDv}/m/s above {durability.CrashDamageDv} m/s, " +
                                       $"cap {durability.CrashDamageCap}, player x{durability.PlayerCrashScale}):\n");
            foreach (var r in runs) sb.AppendLine($"[T5]   {r.Name}: contact {r.ContactKmh:0} km/h, dv {r.Dv:0.0} m/s, damage {r.Damage:0.0} % " +
                                                  $"(AI would take {VehicleHealth.CrashDamage(durability, r.Dv, false):0.0}, v1 took {Mathf.Max(0f, (r.Dv - 4f) * 6f):0.0})");
            Debug.Log(sb.ToString());
            foreach (var r in runs) Assert.Greater(r.Dv, 0.5f, r.Name + ": the contact was measured");
            Assert.LessOrEqual(runs[0].Damage, 3f, "a wall scrape at city speed costs a few percent at most");
            Assert.LessOrEqual(runs[2].Damage, 3f, "bumping a parked car at city speed costs a few percent at most");
            Assert.GreaterOrEqual(runs[4].Damage, 30f, "a 60 km/h head-on hit hurts a lot");
            Assert.GreaterOrEqual(runs[5].Damage, runs[4].Damage, "80 km/h hurts at least as much as 60");
            Assert.Less(runs[5].Damage, 100f, "one crash never destroys a healthy car (cap)");
        }
    }
}
