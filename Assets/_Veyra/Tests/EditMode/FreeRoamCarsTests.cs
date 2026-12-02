using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using VeyraCity.Gameplay;

namespace VeyraCity.Tests
{
    /// <summary>
    /// C1: the free-roam car picker. With "All cars unlocked" (on by default, also for an old save) it lists every drivable catalog car
    /// with a real model and every owned car, in catalog order, and never an AI-only or unowned S6 placeholder box car; off, only the owned
    /// cars. Career races keep using an owned car, and turning the setting off puts an unowned current car back to it.
    /// </summary>
    public class FreeRoamCarsTests
    {
        const string DatabasePath = "Assets/_Veyra/Data/GameDatabase.asset";

        static GameDatabase Db()
        {
            var db = AssetDatabase.LoadAssetAtPath<GameDatabase>(DatabasePath);
            if (db == null) Assert.Ignore(DatabasePath + " missing");
            return db;
        }

        static SaveData NewSave(GameDatabase db)
        {
            var save = new SaveData();
            save.GrantStarters(db.Cars);
            return save;
        }

        [Test]
        public void Unlocked_ListsEveryDrivableModelledCar_AndNoBoxCar()
        {
            var db = Db();
            var save = NewSave(db);
            Assert.IsTrue(save.Settings.AllCarsUnlocked, "on by default");
            Assert.IsTrue(JsonUtility.FromJson<SettingsData>("{\"Quality\":1}").AllCarsUnlocked, "an old save without the setting gets it on");
            var list = FreeRoamCars.Picker(db.Cars, save);
            var expected = db.Cars.Where(c => c != null && c.Definition != null && c.Model != null && !c.AIOnly).Select(c => c.Id).ToList();
            CollectionAssert.AreEqual(expected, list.Select(c => c.Id).ToList(), "a new save: every drivable catalog car with a real model, in catalog order");
            Assert.IsTrue(list.All(c => c.Model != null), "no S6 placeholder box car (no model)");
            Assert.IsTrue(list.All(c => !c.AIOnly), "no AI-only car");
            var boxCars = db.Cars.Where(c => c != null && c.Model == null).Select(c => c.Id).ToList();
            foreach (var id in boxCars) Assert.IsFalse(list.Any(c => c.Id == id), id + " is a box car");
            Assert.Greater(list.Count, save.Cars.Count, "more than the starters the save owns");
            foreach (var oc in save.Cars) Assert.IsTrue(list.Any(c => c.Id == oc.CarId), "the owned starter " + oc.CarId);
            Debug.Log($"[C1] picker: {list.Count} cars ({string.Join(", ", list.Select(c => c.Id))}); left out as box cars: {string.Join(", ", boxCars)}");
        }

        [Test]
        public void Unlocked_KeepsAnOwnedBoxCar()
        {
            var db = Db();
            var box = db.Cars.FirstOrDefault(c => c != null && c.Model == null && !c.AIOnly);
            if (box == null) Assert.Ignore("no S6 placeholder box car in the catalog");
            var save = NewSave(db);
            save.Cars.Add(new OwnedCar { CarId = box.Id });   // bought at the Dealership before C1
            var list = FreeRoamCars.Picker(db.Cars, save);
            Assert.IsTrue(list.Contains(box), box.Id + ", owned, stays in My cars");
            Assert.AreEqual(1, list.Count(c => c.Model == null), "and no unowned box car");
        }

        [Test]
        public void Locked_ListsOnlyTheOwnedCars()
        {
            var db = Db();
            var save = NewSave(db);
            save.Settings.AllCarsUnlocked = false;
            var list = FreeRoamCars.Picker(db.Cars, save);
            CollectionAssert.AreEqual(save.Cars.Select(c => c.CarId).ToList(), list.Select(c => c.Id).ToList(), "the owned cars, as before C1");
        }

        [Test]
        public void CareerCar_IsAlwaysAnOwnedCar()
        {
            var db = Db();
            var save = NewSave(db);
            Assert.Greater(save.Cars.Count, 1, "two starters");
            save.CurrentCar = save.Cars[1].CarId;   // not the first-owned fallback, so only the remembered car can pass the unlocked case
            string own = save.CurrentCar;
            Assert.IsNotNull(save.Owned(own));
            Assert.AreEqual(own, FreeRoamCars.CareerCar(save), "an owned current car is the career car");
            var unowned = FreeRoamCars.Picker(db.Cars, save).First(c => save.Owned(c.Id) == null);
            save.CareerCar = save.CurrentCar;   // what GameFlow.PickCar does when leaving an owned car
            save.CurrentCar = unowned.Id;
            Assert.AreEqual(own, FreeRoamCars.CareerCar(save), "driving an unlocked car, races still use the remembered owned one");
            save.CareerCar = null;   // an old save
            Assert.AreEqual(save.Cars[0].CarId, FreeRoamCars.CareerCar(save), "no remembered car: the first owned car");
            save.CareerCar = unowned.Id;   // never an unowned one, whatever is stored
            Assert.AreEqual(save.Cars[0].CarId, FreeRoamCars.CareerCar(save));
        }

        [Test]
        public void SettingOff_PutsAnUnownedCurrentCarBackToTheCareerCar()
        {
            var db = Db();
            var save = NewSave(db);
            string own = save.Cars[1].CarId;
            var unowned = FreeRoamCars.Picker(db.Cars, save).First(c => save.Owned(c.Id) == null);
            save.CareerCar = own;   // PickCar left the second starter for an unlocked car
            save.CurrentCar = unowned.Id;
            FreeRoamCars.ApplySetting(save);
            Assert.AreEqual(unowned.Id, save.CurrentCar, "on: the picked car stays");
            save.Settings.AllCarsUnlocked = false;
            FreeRoamCars.ApplySetting(save);
            Assert.AreEqual(own, save.CurrentCar, "off: back to the remembered owned car");
            FreeRoamCars.ApplySetting(save);
            Assert.AreEqual(own, save.CurrentCar, "an owned current car stays");
        }
    }
}
