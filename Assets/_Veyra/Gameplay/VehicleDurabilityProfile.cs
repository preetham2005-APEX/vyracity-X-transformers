using UnityEngine;

namespace VeyraCity.Gameplay
{
    /// <summary>
    /// CB11: how much a vehicle takes before it is damaged, critical and destroyed, and how its destruction plays. One versioned
    /// asset (<c>Data/Combat/VehicleDurability.asset</c>, made by <c>Veyra/Combat/Test</c>); the code defaults are the shipped values
    /// until the asset overrides them.
    /// </summary>
    [CreateAssetMenu(menuName = "Veyra/Vehicle Durability Profile", fileName = "VehicleDurability")]
    public sealed class VehicleDurabilityProfile : ScriptableObject
    {
        [Tooltip("Bump when tuning changes; recorded in telemetry")] public int TuningVersion = 4;

        [Header("Health")]
        [Tooltip("Health of a drivable car (player, rivals), of a traffic car and of a parked car")]
        public float CarHealth = 100f, TrafficHealth = 100f, ParkedHealth = 100f;
        [Tooltip("Below these shares of its health a car is Damaged (light smoke), then Critical (heavy smoke, less power)")]
        [Range(0f, 1f)] public float DamagedBelow = 0.6f, CriticalBelow = 0.3f;   // 25-damage hits: 75 Healthy, 50 Damaged, 25 Critical, 0 Destroyed
        [Tooltip("Engine power while Critical, share of normal")] [Range(0f, 1f)] public float CriticalPower = 0.55f;

        [Header("Damage")]
        [Tooltip("Damage per weapon hit on a traffic or parked car (4 hits take a traffic car's 100)")] public float WeaponHitDamage = 25f;
        // T6 (v3): drivable cars fight each other for seconds, not a quarter of a second: the cell pays for ~25 shots, then ~1.3 a second.
        // C3 (v4): the lock key lands nearly every shot, so 4.5 (~22 hits) killed from one full cell in ~3 s; 3.5 needs ~29, past the cell
        [Tooltip("C3: damage per weapon hit on another drivable car (a hostile, a race rival): ~29 hits, 6-10 s of accurate fire (90 % hits)")]
        public float CarWeaponHitDamage = 3.5f;
        [Tooltip("T6: damage per weapon hit on the player's car: one hostile's focused fire takes 15-25 s")]
        public float PlayerWeaponHitDamage = 3f;
        // T5 (v2): v1 took 6 per m/s above 4 m/s, so ordinary bumps and wall touches at city speed cost a human 10-20 % each. A 50 km/h
        // glancing wall hit is a velocity change of ~4-7 m/s and a 60 km/h head-on one ~17 m/s (CrashDamagePlayModeTests)
        [Tooltip("Collisions: no damage below this velocity change, m/s, then this much per m/s above it")]
        public float CrashDamageDv = 7f, CrashDamagePerDv = 5f;
        [Tooltip("T5: the most one collision can take (before the player's scale), so one crash never destroys a healthy car")]
        public float CrashDamageCap = 60f;
        [Tooltip("T5: share of crash damage the player's car takes (AI, traffic and parked cars take it all)")]
        [Range(0f, 1f)] public float PlayerCrashScale = 0.8f;

        [Header("Destruction")]
        [Tooltip("The explosion: upward velocity change, m/s (2.5 lifts the centre about 0.32 m), and spin change, rad/s")]
        public float ExplosionDv = 2.5f, ExplosionSpin = 1.5f;
        [Tooltip("Burnt paint: the colour a destroyed car's lit materials take")] public Color BurntTint = new Color(0.10f, 0.09f, 0.085f, 1f);

        [Header("Player")]
        [Tooltip("Seconds from destruction to the respawn, then of invulnerability (and ghosting through cars) after it")]
        public float RespawnDelaySeconds = 3f, RespawnShieldSeconds = 2f;

        static VehicleDurabilityProfile defaults;
        /// <summary>The code defaults (no asset in the database yet; tests).</summary>
        public static VehicleDurabilityProfile Defaults => defaults != null ? defaults : (defaults = CreateInstance<VehicleDurabilityProfile>());
    }
}
