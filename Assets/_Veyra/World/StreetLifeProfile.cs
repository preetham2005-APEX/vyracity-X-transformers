using UnityEngine;

namespace VeyraCity.World
{
    /// <summary>
    /// T1b (session 2B, the user: "far too many parked cars and too much traffic cutting in"): street-life tuning per Settings level
    /// (Off, Low, Medium, High), versioned. Read by GameFlow (Settings → TrafficSystem / ParkedCars). The pre-T1b values were traffic
    /// density 0 / 0.45 / 0.8 / 1.2 of 64 cars, half of the spawn attempts on the player's own road, 22 m spawn spacing, and parked
    /// occupancy 0.42 of the kerbside slots with at most 70 cars, at every level (Logs/T1b/before).
    /// </summary>
    [CreateAssetMenu(menuName = "Veyra/World/Street Life Profile")]
    public sealed class StreetLifeProfile : ScriptableObject
    {
        [Tooltip("Bump on every change")] public int TuningVersion = 1;

        [Header("Moving traffic")]
        [Tooltip("Share of TrafficSystem.MaxCars alive at Off / Low / Medium / High")]
        public float[] TrafficDensity = { 0f, 0.2f, 0.38f, 0.58f };
        public int TrafficMaxCars = 64;
        [Tooltip("Share of spawn attempts placed on the player's own road (ahead or behind)")]
        [Range(0f, 1f)] public float OwnRoadShare = 0.25f;
        [Tooltip("No spawn this close (m) to another traffic car; on the player's own road the wider spacing (fewer, spread-out groups)")]
        public float MinSpacing = 30f, OwnRoadSpacing = 70f;

        [Header("Parked cars")]
        [Tooltip("Share of kerbside slots with a car at Off / Low / Medium / High")]
        public float[] ParkedOccupancy = { 0f, 0.12f, 0.2f, 0.3f };
        [Tooltip("Most parked cars spawned at once at Off / Low / Medium / High")]
        public int[] ParkedMaxCars = { 0, 20, 33, 50 };

        [Header("QA (explicit, so checks do not move with the defaults)")]
        [Tooltip("The combat playtest's street life: the pre-T1b Medium, enough targets")]
        public float CombatTestTrafficDensity = 0.8f;
        public float CombatTestParkedOccupancy = 0.42f;
        public int CombatTestParkedMax = 70;

        public float Traffic(int level) => TrafficDensity[Mathf.Clamp(level, 0, TrafficDensity.Length - 1)];
        public float Parked(int level) => ParkedOccupancy[Mathf.Clamp(level, 0, ParkedOccupancy.Length - 1)];
        public int ParkedMax(int level) => ParkedMaxCars[Mathf.Clamp(level, 0, ParkedMaxCars.Length - 1)];
    }
}
