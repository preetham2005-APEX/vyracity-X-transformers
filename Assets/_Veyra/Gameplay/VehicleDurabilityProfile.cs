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
        [Tooltip("Bump when tuning changes; recorded in telemetry")] public int TuningVersion = 1;

        [Header("Health")]
        [Tooltip("Health of a drivable car (player, rivals), of a traffic car and of a parked car")]
        public float CarHealth = 100f, TrafficHealth = 100f, ParkedHealth = 100f;
        [Tooltip("Below these shares of its health a car is Damaged (light smoke), then Critical (heavy smoke, less power)")]
        [Range(0f, 1f)] public float DamagedBelow = 0.6f, CriticalBelow = 0.3f;   // 25-damage hits: 75 Healthy, 50 Damaged, 25 Critical, 0 Destroyed
        [Tooltip("Engine power while Critical, share of normal")] [Range(0f, 1f)] public float CriticalPower = 0.55f;

        [Header("Damage")]
        [Tooltip("Damage per weapon hit (4 hits take a traffic car's 100)")] public float WeaponHitDamage = 25f;
        [Tooltip("Collisions: no damage below this velocity change, m/s, then this much per m/s above it")]
        public float CrashDamageDv = 4f, CrashDamagePerDv = 6f;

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
