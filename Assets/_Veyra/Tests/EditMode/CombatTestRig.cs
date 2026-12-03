using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using VeyraCity.AI;
using VeyraCity.Assists;
using VeyraCity.Core;
using VeyraCity.EditorTools;
using VeyraCity.Gameplay;
using VeyraCity.VehiclePhysics;
using VeyraCity.World;
using Object = UnityEngine.Object;

namespace VeyraCity.Tests
{
    /// <summary>A scripted trigger for the combat tests (stands in for <c>PlayerDriverInput</c>).</summary>
    internal sealed class FakeTrigger : ICombatIntentSource
    {
        public bool Fire, Toggle, Lock;
        public Vector2 AimDelta;   // C3: turned once (cleared when read), like Toggle, Lock and Cycle
        public int Cycle;

        public CombatIntent ReadCombatIntent()
        {
            var i = new CombatIntent { ToggleTransform = Toggle, Fire = Fire, AimDelta = AimDelta, LockNearest = Lock, CycleTarget = Cycle };
            Toggle = Lock = false;
            AimDelta = default;
            Cycle = 0;
            return i;
        }
    }

    /// <summary>
    /// The stock Kite in the script-simulated harness with an assault form and a laser weapon driven by a
    /// <see cref="FakeTrigger"/>, plus the active material library (the game activates it from its scene).
    /// </summary>
    internal sealed class CombatTestRig : IDisposable
    {
        public const string KiteDef = "Assets/_Veyra/Data/Vehicles/Kite_Stock_RWD.asset";
        public const string CasualPreset = "Assets/_Veyra/Data/Assists/Casual.asset";
        public const string Asphalt = "Assets/_Veyra/Data/Surfaces/dry_asphalt.asset";

        public readonly VehicleTestHarness H;
        public readonly CombatFormProfile Profile;
        public readonly VehicleTransformation Form;
        public readonly VehicleCombatSystem Combat;
        public readonly FakeTrigger Trigger = new FakeTrigger();

        public static void ActivateLibrary()
        {
            var lib = AssetDatabase.LoadAssetAtPath<VeyraMaterialLibrary>(VeyraMaterialFactory.LibraryPath);
            Assert.IsNotNull(lib, VeyraMaterialFactory.LibraryPath + " is missing (Veyra/Materials/Build Material Library)");
            VeyraMaterialLibrary.Activate(lib, null);
        }

        public static VehicleDefinition KiteDefinition() => AssetDatabase.LoadAssetAtPath<VehicleDefinition>(KiteDef);
        public static SurfaceDefinition DryAsphalt() => AssetDatabase.LoadAssetAtPath<SurfaceDefinition>(Asphalt);

        public CombatTestRig(Pedestrians walkers = null, IReadOnlyList<VehicleController> rivals = null)
        {
            var def = KiteDefinition();
            var preset = AssetDatabase.LoadAssetAtPath<AssistPreset>(CasualPreset);
            var surface = DryAsphalt();
            if (def == null || preset == null || surface == null) Assert.Ignore("vehicle data assets missing");
            ActivateLibrary();
            H = VehicleTestHarness.Create(def, preset, surface, 100f);
            H.Settle();
            Profile = ScriptableObject.CreateInstance<CombatFormProfile>();
            Form = H.Vehicle.gameObject.AddComponent<VehicleTransformation>();
            Form.ManualTick = true;
            Form.Bind(H.Vehicle, Profile);
            Combat = H.Vehicle.gameObject.AddComponent<VehicleCombatSystem>();
            Combat.ManualTick = true;
            Combat.Bind(H.Vehicle, Form, Trigger, Profile, null, rivals, walkers);
        }

        public void Run(float seconds)
        {
            int n = H.StepsFor(seconds);
            for (int i = 0; i < n; i++)
            {
                Combat.Tick(H.Dt);
                Form.Tick(H.Dt);
                H.Step();
                Combat.Step(H.Dt);   // CB13: projectiles fly per physics step
            }
        }

        public void Deploy()
        {
            Trigger.Toggle = true;
            Run(Profile.DeploySeconds + 0.2f);
            Assert.IsTrue(Form.IsAssault, "deployed");
        }

        public void Dispose()
        {
            if (Combat != null && Combat.Fx != null) Object.DestroyImmediate(Combat.Fx.gameObject);
            H.Dispose();
            Object.DestroyImmediate(Profile);
        }
    }
}
