using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using VeyraCity.Assists;
using VeyraCity.Gameplay;
using VeyraCity.VehiclePhysics;

namespace VeyraCity.Tests
{
    /// <summary>P3: the shipped body settings asset is assigned in the game database, inside the documented ranges, and a drawn car gets them.</summary>
    public class VehicleBodySettingsTests
    {
        const string DbPath = "Assets/_Veyra/Data/GameDatabase.asset";

        [Test]
        public void TheGameDatabase_AssignsTheShippedBodySettings()
        {
            var db = AssetDatabase.LoadAssetAtPath<GameDatabase>(DbPath);
            Assert.NotNull(db);
            Assert.NotNull(db.BodySettings, "run Veyra/Tuning/Ensure Tuning Assets");
            var b = db.BodySettings;
            Assert.IsTrue(b.Interpolate, "drawn cars interpolate");
            Assert.GreaterOrEqual(b.MaxDepenetrationVelocity, 1.5f); Assert.LessOrEqual(b.MaxDepenetrationVelocity, 2f);
            Assert.GreaterOrEqual(b.SolverIterations, 8); Assert.LessOrEqual(b.SolverIterations, 12);
            Assert.GreaterOrEqual(b.SolverVelocityIterations, 4); Assert.LessOrEqual(b.SolverVelocityIterations, 6);
            Assert.AreNotEqual(CollisionDetectionMode.Discrete, b.CollisionDetection);
        }

        [Test]
        public void ADrawnCar_GetsTheBodySettings_AndATestBodyKeepsUnitysDefaults()
        {
            var def = AssetDatabase.LoadAssetAtPath<VehicleDefinition>("Assets/_Veyra/Data/Vehicles/Kite_Stock_RWD.asset");
            var surface = AssetDatabase.LoadAssetAtPath<SurfaceDefinition>("Assets/_Veyra/Data/Surfaces/dry_asphalt.asset");
            if (def == null || surface == null) Assert.Ignore("vehicle data assets missing");
            VehicleController drawn = null, test = null;
            try
            {
                drawn = VehicleFactory.Create(def, null, surface, Vector3.zero, Quaternion.identity, interpolate: true);
                var s = VehicleBodySettings.Active;
                Assert.AreEqual(RigidbodyInterpolation.Interpolate, drawn.Body.interpolation);
                Assert.AreEqual(s.CollisionDetection, drawn.Body.collisionDetectionMode);
                Assert.AreEqual(s.MaxDepenetrationVelocity, drawn.Body.maxDepenetrationVelocity, 1e-4f);
                Assert.AreEqual(s.SolverIterations, drawn.Body.solverIterations);
                Assert.AreEqual(s.SolverVelocityIterations, drawn.Body.solverVelocityIterations);
                test = VehicleFactory.Create(def, null, surface, Vector3.one * 50f, Quaternion.identity, interpolate: false);
                Assert.AreEqual(RigidbodyInterpolation.None, test.Body.interpolation);
                Assert.AreEqual(CollisionDetectionMode.Discrete, test.Body.collisionDetectionMode);
            }
            finally
            {
                if (drawn != null) Object.DestroyImmediate(drawn.gameObject);
                if (test != null) Object.DestroyImmediate(test.gameObject);
            }
        }
    }
}
