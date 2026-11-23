using NUnit.Framework;
using UnityEngine;
using VeyraCity.Gameplay;
using VeyraCity.VehiclePhysics;

namespace VeyraCity.Tests
{
    /// <summary>CB 3.1: F5 in free roam (Development builds) steps through the drivable catalog cars.</summary>
    public class TestDriveTests
    {
        [Test]
        public void NextCarId_SkipsUndrivableCars_AndWraps()
        {
            var model = new GameObject("Model");
            var def = ScriptableObject.CreateInstance<VehicleDefinition>();
            try
            {
                var cars = new[]
                {
                    new CarEntry { Id = "kite", Definition = def, Model = model },
                    new CarEntry { Id = "rival_only", Definition = def, Model = model, AIOnly = true },
                    new CarEntry { Id = "no_model", Definition = def },
                    new CarEntry { Id = "phoenix_455", Definition = def, Model = model },
                };
                Assert.AreEqual("phoenix_455", GameFlow.NextCarId(cars, "kite"), "AI-only and model-less entries are skipped");
                Assert.AreEqual("kite", GameFlow.NextCarId(cars, "phoenix_455"), "it wraps round to the start");
                Assert.AreEqual("kite", GameFlow.NextCarId(cars, "sold_car"), "an unknown car starts at the top");
                Assert.IsNull(GameFlow.NextCarId(new CarEntry[0], "kite"), "an empty catalog gives nothing");
            }
            finally
            {
                Object.DestroyImmediate(model);
                Object.DestroyImmediate(def);
            }
        }
    }
}
