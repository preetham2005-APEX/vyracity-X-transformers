using UnityEngine;
using VeyraCity.AI;

namespace VeyraCity.Gameplay
{
    /// <summary>
    /// T6: tuning of the free-roam hostile encounter (<see cref="CombatEncounterDirector"/>): waves, spawning, rewards, the hostiles' weapon and
    /// their driver (<see cref="CombatAITuning"/>). One versioned asset (<c>Data/Combat/CombatEncounter.asset</c>, in the GameDatabase); the code
    /// defaults are the shipped values until the asset overrides them.
    /// </summary>
    [CreateAssetMenu(menuName = "Veyra/Combat Encounter Profile", fileName = "CombatEncounter")]
    public sealed class CombatEncounterProfile : ScriptableObject
    {
        [Tooltip("Bump when tuning changes; recorded in the arena test's log")] public int TuningVersion = 3;

        [Header("Waves")]
        [Tooltip("Hostiles in the first wave, and the most at once (the brief: 2-4)")] public int FirstWave = 2, MaxHostiles = 4;
        [Tooltip("Skill of the first wave, added per wave, and the most")] [Range(0f, 1f)] public float SkillFirst = 0.35f, SkillPerWave = 0.15f, SkillMax = 0.95f;
        [Tooltip("Seconds between a cleared wave and the next, and between two spawns of a wave")] public float WaveBreakSeconds = 6f, SpawnInterval = 0.7f;

        [Header("Spawning (on roads, out of view)")]
        [Tooltip("Spawn this far from the player, m (never nearer than 120 m), and at least this far from another hostile")] public float SpawnMin = 125f, SpawnMax = 200f, SpawnSpacing = 50f;
        [Tooltip("A hostile further than DespawnDistance for DespawnAfter s is taken away and sent in again nearer; a wreck goes after WreckClearSeconds")]
        public float DespawnDistance = 450f, DespawnAfter = 6f, WreckClearSeconds = 8f;
        [Tooltip("Stuck this long, s (upside down: 2 s): placed back on the nearest lane when out of view (the brief: no AI stuck over 6 s)")] public float ReplaceAfter = 4f;

        [Header("Rewards (through the save)")]
        [Tooltip("Cash and XP per kill, times the wave number")] public int CashPerKill = 300, XpPerKill = 40;
        [Tooltip("Cash and XP for clearing a wave, times the wave number")] public int CashPerWave = 500, XpPerWave = 80;

        [Header("Hostile weapon (a runtime copy of the player's CombatForm with these changes)")]
        [Tooltip("Auto-aim cone from the hostile's nose, degrees (it engages from behind or beside the player)")] public float WeaponConeDeg = 24f;
        [Tooltip("Shots per second")] public float WeaponShotsPerSecond = 7f;
        [Tooltip("Scorch marks per hostile (each hostile has its own effects pool)")] public int WeaponScorchMarks = 12;

        [Header("Look")]
        [Tooltip("Hostile paints, used in turn (dark and red: they read as hostile)")]
        public Color[] Paints = { new Color(0.06f, 0.06f, 0.065f), new Color(0.55f, 0.03f, 0.04f), new Color(0.16f, 0.02f, 0.2f), new Color(0.2f, 0.21f, 0.23f) };

        [Header("Arena QA (-veyraCombatArenaTest)")]
        [Tooltip("Hostiles and their skill in the arena test")] public int ArenaHostiles = 3;
        [Range(0f, 1f)] public float ArenaSkill = 0.55f;

        [Header("Hostile driver")]
        public CombatAITuning Driver = new CombatAITuning();

        static CombatEncounterProfile defaults;
        /// <summary>The code defaults (no asset in the database; tests).</summary>
        public static CombatEncounterProfile Defaults => defaults != null ? defaults : (defaults = CreateInstance<CombatEncounterProfile>());

        /// <summary>Hostiles in wave <paramref name="wave"/> (1-based) and their skill.</summary>
        public int CountFor(int wave) => Mathf.Clamp(FirstWave + wave - 1, 1, Mathf.Max(1, MaxHostiles));
        public float SkillFor(int wave) => Mathf.Min(SkillMax, SkillFirst + SkillPerWave * Mathf.Max(0, wave - 1));
    }
}
