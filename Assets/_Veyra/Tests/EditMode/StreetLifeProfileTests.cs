using NUnit.Framework;
using UnityEditor;
using UnityEngine;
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

        /// <summary>W1 (the user: "reduce the traffic even more"): every level is at most 55 % of v1 (T1b), the player's road gets
        /// fewer, wider-spaced spawns, the levels stay ordered, and Medium still has about 12 moving and up to 16 parked cars.</summary>
        [Test]
        public void StreetLife_IsAtMost55PercentOfV1_AndMediumIsNotEmpty()
        {
            var sl = AssetDatabase.LoadAssetAtPath<GameDatabase>("Assets/_Veyra/Data/GameDatabase.asset").StreetLife;
            float[] v1Traffic = { 0f, 0.2f, 0.38f, 0.58f }, v1Parked = { 0f, 0.12f, 0.2f, 0.3f };
            int[] v1Max = { 0, 20, 33, 50 };
            Assert.GreaterOrEqual(sl.TuningVersion, 2, "version bumped");
            for (int level = 1; level < 4; level++)
            {
                Assert.LessOrEqual(sl.Traffic(level), 0.55f * v1Traffic[level] + 1e-4f, $"traffic, level {level}");
                Assert.LessOrEqual(sl.Parked(level), 0.55f * v1Parked[level] + 1e-4f, $"parked occupancy, level {level}");
                Assert.LessOrEqual(sl.ParkedMax(level), Mathf.CeilToInt(0.55f * v1Max[level]), $"parked cars at once, level {level}");
                if (level > 1)
                {
                    Assert.Greater(sl.Traffic(level), sl.Traffic(level - 1), $"traffic grows with the level ({level})");
                    Assert.Greater(sl.Parked(level), sl.Parked(level - 1), $"parked grows with the level ({level})");
                }
            }
            Assert.LessOrEqual(sl.OwnRoadShare, 0.15f + 1e-4f, "spawns on the player's own road");
            Assert.Greater(sl.OwnRoadSpacing, 70f, "wider spacing on the player's own road than v1");
            const int Medium = 2;
            Assert.GreaterOrEqual(sl.Traffic(Medium) * sl.TrafficMaxCars, 10f, "Medium keeps about 12 moving cars");
            Assert.GreaterOrEqual(sl.ParkedMax(Medium), 12, "Medium keeps parked cars");
            Assert.AreEqual(0.8f, sl.CombatTestTrafficDensity, 1e-4f, "the combat playtest keeps its own street life");
        }
    }
}
