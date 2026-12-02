using System.Collections;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using VeyraCity.Assists;
using VeyraCity.Core;
using VeyraCity.Gameplay;
using VeyraCity.VehiclePhysics;
using VeyraCity.World;

namespace VeyraCity.Tests
{
    /// <summary>
    /// CB 2.5: the combat system in the real player loop (Update and FixedUpdate, no manual ticking): a parked Kite
    /// transforms, its laser fires at a crate on the ground and the crate is knocked back; transforming back retracts
    /// the turret and restores the stance. CB 4.2: when the car goes, the weapon writes its <c>[Combat]</c> session line to
    /// the log (OnDestroy runs only in play, so this is where it is checked).
    /// </summary>
    public class CombatPlayModeTests
    {
        sealed class Trigger : ICombatIntentSource
        {
            public bool Fire, Toggle;

            public CombatIntent ReadCombatIntent()
            {
                var i = new CombatIntent { ToggleTransform = Toggle, Fire = Fire };
                Toggle = false;
                return i;
            }
        }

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

        [UnityTest]
        public IEnumerator AssaultForm_FiresAndRetracts_InThePlayerLoop()
        {
            var def = Load<VehicleDefinition>("Assets/_Veyra/Data/Vehicles/Kite_Stock_RWD.asset");
            var preset = Load<AssistPreset>("Assets/_Veyra/Data/Assists/Casual.asset");
            var surface = Load<SurfaceDefinition>("Assets/_Veyra/Data/Surfaces/dry_asphalt.asset");
            var lib = Load<VeyraMaterialLibrary>("Assets/_Veyra/World/Generated/Materials/VeyraMaterialLibrary.asset");
            VeyraMaterialLibrary.Activate(lib, null);

            var ground = new GameObject("Ground");
            ground.AddComponent<BoxCollider>().size = new Vector3(2000f, 1f, 2000f);
            ground.transform.position = new Vector3(0f, -0.5f, 0f);
            ground.AddComponent<VehicleSurface>().Surface = surface;
            var car = VehicleFactory.Create(def, null, surface, new Vector3(0f, 0.05f, 0f), Quaternion.identity, interpolate: true);
            car.gameObject.AddComponent<VehicleDriver>().Bind(car, new ScriptedDriver { Vehicle = car }, preset);   // parked, no input
            var profile = ScriptableObject.CreateInstance<CombatFormProfile>();
            var form = car.gameObject.AddComponent<VehicleTransformation>();
            form.Bind(car, profile);
            var trigger = new Trigger();
            var combat = car.gameObject.AddComponent<VehicleCombatSystem>();
            combat.Bind(car, form, trigger, profile);
            var crate = new GameObject("Crate");
            crate.transform.position = new Vector3(0f, 1.0f, 16f);
            crate.AddComponent<BoxCollider>().size = new Vector3(2f, 2f, 1f);
            crate.AddComponent<Rigidbody>().mass = 150f;
            try
            {
                yield return new WaitForSeconds(0.6f);   // settle on the springs
                Vector3 crateStart = crate.transform.position;
                trigger.Toggle = true;
                yield return new WaitForSeconds(profile.DeploySeconds + 0.3f);
                Assert.IsTrue(form.IsAssault, "the assault form is up");
                Assert.AreEqual(profile.RideHeightOffset, car.RideHeightTrim, 2e-3f, "and the stance with it");

                trigger.Fire = true;
                yield return new WaitForSeconds(0.6f);
                trigger.Fire = false;
                yield return new WaitForSeconds(0.4f);
                Assert.Greater(combat.ShotsFired, 3, "the trigger fires in the player loop");
                Assert.Greater((crate.transform.position - crateStart).magnitude, 0.3f, "the crate is knocked back");

                trigger.Toggle = true;
                yield return new WaitForSeconds(profile.RetractSeconds + 0.4f);
                Assert.AreEqual(VehicleTransformation.Form.Normal, form.State, "back to the normal form");
                Assert.IsFalse(form.Turret.gameObject.activeSelf, "turret stowed");
                Assert.AreEqual(0f, car.RideHeightTrim, 2e-3f, "normal stance");

                LogAssert.Expect(LogType.Log, new Regex(@"^\[Combat\] session: \d+ shots; hits: traffic 0, cars wrecked 0, people 0, other bodies [1-9]"));
                Object.Destroy(car.gameObject);   // the weapon goes with the car and logs its session
                yield return null;
            }
            finally
            {
                Object.Destroy(crate);
                if (car != null) Object.Destroy(car.gameObject);
                Object.Destroy(ground);
                Object.Destroy(profile);
            }
        }
    }
}
