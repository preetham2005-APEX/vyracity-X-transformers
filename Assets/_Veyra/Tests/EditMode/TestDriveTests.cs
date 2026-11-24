using NUnit.Framework;
using UnityEngine;
using VeyraCity.Gameplay;
using VeyraCity.VehiclePhysics;

namespace VeyraCity.Tests
{
    /// <summary>CB 3.1: F5 in free roam (Development builds) steps through the drivable catalog cars. CB 4.1: every save
    /// owns every starter car (the Phoenix 455 '71 joined the Kite), and a new save starts in the first one.</summary>
    public class TestDriveTests
    {
        [Test]
        public void GrantStarters_GivesNewAndOlderSavesEveryStarter_AndKeepsTheFirstAsCurrent()
        {
            var cars = new[]
            {
                new CarEntry { Id = "kite", Starter = true, DefaultPaint = Color.grey },
                new CarEntry { Id = "strata" },
                new CarEntry { Id = "phoenix_455", Starter = true, DefaultPaint = Color.yellow },
            };
            var fresh = new SaveData();
            Assert.AreEqual(2, fresh.GrantStarters(cars), "a new save owns both starters");
            Assert.AreEqual("kite", fresh.CurrentCar, "and drives the first one, not the last");
            Assert.AreEqual(Color.yellow, fresh.Owned("phoenix_455").Paint, "in its default paint");

            var older = new SaveData { CurrentCar = "strata" };
            older.Cars.Add(new OwnedCar { CarId = "kite" });
            older.Cars.Add(new OwnedCar { CarId = "strata" });
            Assert.AreEqual(1, older.GrantStarters(cars), "an older save gets the new starter");
            Assert.AreEqual("strata", older.CurrentCar, "and keeps the car it was driving");
            Assert.AreEqual(0, older.GrantStarters(cars), "a second run changes nothing");
        }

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
