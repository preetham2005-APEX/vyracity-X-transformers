using System.Collections.Generic;

namespace VeyraCity.Gameplay
{
    /// <summary>
    /// C1: which cars the garage's car picker offers. With <see cref="SettingsData.AllCarsUnlocked"/> on (the default), every drivable catalog
    /// car with a real model, owned or not (an unowned one drives in its default paint, with no upgrades), and every car the save owns; off,
    /// only the cars the save owns. The career is unchanged: prices, levels, upgrades and paint stay with owned cars, and races always use
    /// <see cref="CareerCar"/>.
    /// </summary>
    public static class FreeRoamCars
    {
        /// <summary>A car the player can drive: a vehicle definition and a real model, not AI-only (so never an S6 placeholder box car).</summary>
        public static bool Drivable(CarEntry c) => c != null && c.Definition != null && c.Model != null && !c.AIOnly;

        /// <summary>The picker's cars: every drivable catalog car and every owned car in catalog order (unlocked), else the owned cars in the order they were bought.</summary>
        public static List<CarEntry> Picker(CarEntry[] cars, SaveData save)
        {
            var list = new List<CarEntry>();
            if (save.Settings.AllCarsUnlocked)
            {
                foreach (var c in cars) if (Drivable(c) || (c != null && save.Owned(c.Id) != null)) list.Add(c);   // an owned S6 box car stays the player's
                return list;
            }
            foreach (var oc in save.Cars)
                foreach (var c in cars)
                    if (c != null && c.Id == oc.CarId) { list.Add(c); break; }
            return list;
        }

        /// <summary>The owned car career races use: the current car when the save owns it, else the last owned car picked, else the first owned car.</summary>
        public static string CareerCar(SaveData save)
        {
            if (save.Owned(save.CurrentCar) != null) return save.CurrentCar;
            if (!string.IsNullOrEmpty(save.CareerCar) && save.Owned(save.CareerCar) != null) return save.CareerCar;
            return save.Cars.Count > 0 ? save.Cars[0].CarId : save.CurrentCar;
        }

        /// <summary>With the setting off, a current car the save does not own (picked while it was on) goes back to <see cref="CareerCar"/>.</summary>
        public static void ApplySetting(SaveData save)
        {
            if (!save.Settings.AllCarsUnlocked && save.Owned(save.CurrentCar) == null) save.CurrentCar = CareerCar(save);
        }
    }
}
