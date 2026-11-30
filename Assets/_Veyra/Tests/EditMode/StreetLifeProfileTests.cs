using NUnit.Framework;
using UnityEditor;
using VeyraCity.Gameplay;
using VeyraCity.World;

namespace VeyraCity.Tests
{
    /// <summary>T1b: the game database's street life at the default level (Normal) is at most half of the pre-T1b values (the user's
    /// request), every level is below them, and Off is empty.</summary>
    public class StreetLifeProfileTests
    {
        [Test]
        public void StreetLife_DefaultIsAtMostHalfOfTheOldValues()
        {
            var db = AssetDatabase.LoadAssetAtPath<GameDatabase>("Assets/_Veyra/Data/GameDatabase.asset");
            Assert.IsNotNull(db, "GameDatabase");
            var sl = db.StreetLife;
            Assert.IsNotNull(sl, "GameDatabase.StreetLife");
            float[] oldTraffic = { 0f, 0.45f, 0.8f, 1.2f };
            const int Normal = 2;   // SettingsData's default for both
            Assert.LessOrEqual(sl.Traffic(Normal) * sl.TrafficMaxCars, 0.5f * oldTraffic[Normal] * 64f + 1e-3f, "traffic at the default level");
            Assert.LessOrEqual(sl.Parked(Normal), 0.5f * 0.42f + 1e-3f, "parked occupancy at the default level");
            Assert.LessOrEqual(sl.ParkedMax(Normal), 35, "parked cars at once at the default level");
            for (int level = 0; level < 4; level++)
            {
                Assert.LessOrEqual(sl.Traffic(level) * sl.TrafficMaxCars, oldTraffic[level] * 64f * 0.5f + 1e-3f, $"traffic, level {level}");
                Assert.Less(sl.Parked(level), 0.42f, $"parked occupancy, level {level}");
                Assert.Less(sl.ParkedMax(level), 70, $"parked cars at once, level {level}");
            }
            Assert.AreEqual(0f, sl.Traffic(0)); Assert.AreEqual(0f, sl.Parked(0)); Assert.AreEqual(0, sl.ParkedMax(0));
            Assert.LessOrEqual(sl.OwnRoadShare, 0.25f, "spawns on the player's own road");
            Assert.Greater(sl.Traffic(2), 0f, "Medium is not an empty city");
            Assert.Greater(sl.Parked(2), 0f);
            Assert.AreEqual(0.8f, sl.CombatTestTrafficDensity, 1e-4f, "the combat playtest keeps the old Medium, explicitly");
        }
    }
}
