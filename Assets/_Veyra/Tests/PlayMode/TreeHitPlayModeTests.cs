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
    /// W2 (the user: "if you hit trees you stop"): the stock Kite with the arcade feel drives into a tree trunk as PropColliderBuilder
    /// builds it (a static capsule, radius 0.26 m = the broadleaf trunk at the smallest placement scale, 4 m of trunk, the lower cap
    /// buried) at 30 and 60 km/h head-on and at 60 km/h with the trunk 0.6 m off the car's centre line. Every hit: the car is not
    /// launched (body rise under 0.25 m, pitch and roll under 12 degrees: no climbing the trunk). Head-on it also stops (under 2 m/s
    /// within 1.5 s), never gets past the trunk and takes crash damage through the shipped VehicleDurability (60 km/h: at least 20 %);
    /// the glancing hit may slide the car round the round trunk (logged). As in CrashDamagePlayModeTests.
    /// </summary>
    public class TreeHitPlayModeTests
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

        struct Run { public string Name; public float ContactKmh, After, Rise, Pitch, Roll, PastTrunk, Damage, Dv; }

        [UnityTest]
        public IEnumerator ATreeStopsTheCar_WithoutLaunchingIt()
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
            Time.timeScale = 2f;
            var cases = new (string name, float kmh, float offset)[] { ("head-on at 30 km/h", 30f, 0f), ("head-on at 60 km/h", 60f, 0f), ("0.6 m off centre at 60 km/h", 60f, 0.6f) };
            var runs = new Run[cases.Length];
            const float hitZ = 110f, radius = 0.26f, trunk = 4f;
            try
            {
                for (int i = 0; i < cases.Length; i++)
                {
                    var (name, kmh, offset) = cases[i];
                    var car = VehicleFactory.Create(def, null, surface, new Vector3(0f, 0.05f, 0f), Quaternion.identity, interpolate: true);
                    car.Feel = feel;
                    float target = kmh / 3.6f;
                    bool hit = false;
                    var drv = car.gameObject.AddComponent<VehicleDriver>();
                    // after the hit: the handbrake, not the brake (held at a standstill, the arcade brake engages reverse: the first run read 2.3 m/s of reversing)
                    drv.Bind(car, new ScriptedDriver { Vehicle = car, Policy = v => new DriverIntent { Throttle = !hit && v.State.Speed < target ? 1f : 0f, Handbrake = hit ? 1f : 0f } }, preset);
                    var health = car.gameObject.AddComponent<VehicleHealth>();
                    health.Bind(durability, VehicleHealth.Kind.Car, drv);
                    health.IsPlayer = true;
                    var tree = new GameObject("Trunks_test") { isStatic = true };
                    var cap = tree.AddComponent<CapsuleCollider>();   // PropColliderBuilder's trunk: cylinder from the ground up, lower cap buried
                    cap.direction = 1;
                    cap.radius = radius;
                    cap.height = trunk + 2f * radius;
                    cap.center = new Vector3(offset, 0.5f * trunk, hitZ);
                    float y0 = 0f, contact = 0f, t = 0f;
                    while (t < 20f && health.MaxCrashDv <= 0f)
                    {
                        contact = car.Body.linearVelocity.magnitude;   // the last frame before the first contact
                        y0 = car.Body.position.y;
                        t += Time.deltaTime;
                        yield return null;
                    }
                    hit = true;
                    float rise = 0f, pitch = 0f, roll = 0f, past = float.NegativeInfinity, after = 0f;
                    for (float w = 0f; w < 1.5f; w += Time.deltaTime)
                    {
                        rise = Mathf.Max(rise, car.Body.position.y - y0);
                        var e = car.transform.eulerAngles;
                        pitch = Mathf.Max(pitch, Mathf.Abs(Mathf.DeltaAngle(0f, e.x)));
                        roll = Mathf.Max(roll, Mathf.Abs(Mathf.DeltaAngle(0f, e.z)));
                        past = Mathf.Max(past, car.Body.position.z - hitZ);
                        yield return null;
                    }
                    after = car.Body.linearVelocity.magnitude;
                    runs[i] = new Run { Name = name, ContactKmh = contact * 3.6f, After = after, Rise = rise, Pitch = pitch, Roll = roll, PastTrunk = past,
                                        Damage = health.Max - health.Health, Dv = health.MaxCrashDv };
                    Object.Destroy(car.gameObject);
                    Object.Destroy(tree);
                    yield return null;
                }
            }
            finally
            {
                Time.timeScale = timeScale;
                Object.Destroy(ground);
            }
            var sb = new StringBuilder($"[W2] tree hits (trunk r {radius} m, static capsule, VehicleDurability v{durability.TuningVersion}):\n");
            foreach (var r in runs)
                sb.AppendLine($"[W2]   {r.Name}: contact {r.ContactKmh:0} km/h, dv {r.Dv:0.0} m/s, damage {r.Damage:0.0} %, speed 1.5 s later {r.After:0.0} m/s, "
                              + $"body rise {r.Rise:0.00} m, pitch {r.Pitch:0.0} deg, roll {r.Roll:0.0} deg, car centre vs trunk {r.PastTrunk:0.0} m");
            Debug.Log(sb.ToString());
            foreach (var r in runs)
            {
                Assert.Greater(r.Dv, 0.5f, r.Name + ": the hit was measured");
                Assert.Less(r.Rise, 0.25f, r.Name + ": not launched");
                Assert.Less(r.Pitch, 12f, r.Name + ": no climbing the trunk (pitch)");
                Assert.Less(r.Roll, 12f, r.Name + ": no climbing the trunk (roll)");
            }
            for (int i = 0; i < 2; i++)   // head-on (a glancing hit on a round trunk may slide the car round it: logged, not judged)
            {
                Assert.Less(runs[i].PastTrunk, 0f, runs[i].Name + ": the car never gets past the trunk");
                Assert.Less(runs[i].After, 2f, runs[i].Name + ": stopped");
            }
            // damage only from 60 km/h: a 30 km/h hit measures dv 7.0-8.4 m/s, right at VehicleDurability.CrashDamageDv (7), so whether it
            // deals damage depends on how the contact splits over physics steps (T7 run: 7.0, no damage; earlier runs: 8.4, 5.6 %)
            Assert.GreaterOrEqual(runs[1].Damage, 20f, "a 60 km/h tree hurts");
        }
    }
}
