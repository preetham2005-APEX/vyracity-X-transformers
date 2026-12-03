using UnityEngine;

namespace VeyraCity.Gameplay
{
    /// <summary>
    /// Tuning of a vehicle's combat (assault) form: how the transformation runs, how the body sits in that form and
    /// where the roof turret goes. One versioned asset per form (every tuning value lives in a versioned
    /// ScriptableObject); the code defaults below are the shipped values until the asset overrides them.
    /// </summary>
    [CreateAssetMenu(menuName = "Veyra/Combat Form Profile", fileName = "CombatFormProfile")]
    public sealed class CombatFormProfile : ScriptableObject
    {
        public string FormName = "Assault";
        [Tooltip("Bump when tuning changes; recorded in telemetry")] public int TuningVersion = 5;

        [Header("Transformation")]
        [Tooltip("Seconds from the normal to the assault form, and back")] public float DeploySeconds = 0.9f, RetractSeconds = 0.7f;
        [Tooltip("Assault stance: ride height offset in metres (negative = lower)")] public float RideHeightOffset = -0.04f;
        [Tooltip("Assault stance: spring (and anti-roll) scale, and damper scale")] public float SpringScale = 1.25f, DamperScale = 1.2f;

        [Header("Roof turret (placeholder art until the turret model card)")]
        [Tooltip("Mount height below the roof line, m")] public float MountBelowRoof = 0.02f;
        [Tooltip("Mount position along the body as a share of its length from the centre (+ = forward)")] public float MountAlongBody = -0.08f;
        [Tooltip("How far the turret rises out of the roof while it deploys, m")] public float TurretRise = 0.35f;
        [Tooltip("Barrel pitch while folded, degrees (negative = pointing up)")] public float FoldedPitchDeg = -75f;

        [Header("Weapon")]
        [Tooltip("Shots per second while the trigger is held")] public float ShotsPerSecond = 8f;
        [Tooltip("Hitscan range, m")] public float RangeMetres = 160f;
        [Tooltip("Dent strength on cars that take damage, 0..1")] [Range(0f, 1f)] public float DamageStrength = 0.35f;
        [Tooltip("Auto-aim: the target nearest the centre inside this cone round the aim (C3: the turret's free aim, not the car's nose) is tracked, degrees")] public float AutoAimConeDeg = 12f;
        [Tooltip("Auto-aim target scans per second")] public float AutoAimHz = 10f;
        [Tooltip("CB 4.2: while the trigger is held and no vehicle is in reach, a walker inside this narrower cone (degrees) " +
                 "and range (m) is tracked; shots meet the road ~58 m out anyway")]
        public float WalkerAimConeDeg = 8f, WalkerAimRange = 60f;
        [Tooltip("C3: turret traverse (yaw) and elevation rate, degrees per second")] public float SlewDegPerSec = 220f;
        [Tooltip("Turret yaw limit either side (C3: 180 = all the way round), and how far the barrels raise and lower, degrees")] public float MaxYawDeg = 180f, MaxElevationDeg = 14f, MaxDepressionDeg = 10f;
        [Tooltip("Barrel dip with no target, degrees down. The muzzle is ~1.45 m up on the stock Kite, so a level shot skims " +
                 "over sedan roofs; 1.5 meets a car or a person in the first ~40 m and lands on the road ~58 m out " +
                 "(measured by Veyra/Combat/Test)")] public float RestDepressionDeg = 1.5f;

        [Header("Hit reactions (CB12: bounded; the old 2,600 / 5,000 N·s pushes and the 6,500 N·s wreck lift threw cars, BUG-175)")]
        [Tooltip("Largest velocity change one hit gives a vehicle, m/s: a horizontal push along the shot at its centre-of-mass height")]
        public float HitMaxDv = 0.4f;
        [Tooltip("Largest spin change one hit gives a vehicle, rad/s (an off-centre hit yaws it a little; there is no roll lever)")]
        public float HitMaxSpin = 0.25f;
        [Tooltip("Velocity change a loose prop gets per hit, m/s (its push scales with its mass)")]
        public float PropHitDv = 2f;

        [Header("Traffic hits (CB 3.3, CB12)")]
        [Tooltip("A hit traffic car's driver brakes for this long, s, swerving away from the shot and back into the lane")]
        public float TrafficFlinchSeconds = 1.2f;
        [Tooltip("How far the flinching driver swerves away from the shot, m")]
        public float TrafficSwerveMetres = 0.8f;
        [Tooltip("Hits that disable a traffic car: it panic-brakes out of its lane, throws sparks and smokes until it is cleared 10 s later")]
        public int TrafficHitsToWreck = 4;

        [Header("Energy cell (a bounded meter like nitro; no heat)")]
        public float EnergyMax = 100f;
        [Tooltip("Energy per shot, regeneration per second, and the pause after a shot before it regenerates (s)")]
        public float EnergyPerShot = 4f, EnergyRegenPerSecond = 22f, RegenDelaySeconds = 0.6f;

        [Header("Look and sound")]
        [Tooltip("CB13: projectile speed, m/s, plus the shooter's own velocity; readable in flight, and the auto-aim leads moving targets")]
        public float BoltSpeed = 220f;
        [Tooltip("CB13: radius of the sphere a projectile sweeps each physics step, m (no tunnelling through thin walls)")]
        public float BoltRadius = 0.1f;
        [Tooltip("CB17: tracer glow width, m (its hot core is 30 % of it; never under ~4 px however far)")] public float TracerWidth = 0.5f;
        [Tooltip("CB17: the bright tracer is speed x this long, s; its fading trail speed x TrailSeconds")] public float TracerSeconds = 0.025f, TrailSeconds = 0.08f;
        [ColorUsage(false, true)] public Color BoltColour = new Color(5.0f, 1.9f, 0.45f, 1f);
        [ColorUsage(false, true)] public Color FlashColour = new Color(6.0f, 2.6f, 0.8f, 1f);
        [Tooltip("Scorch marks kept on walls and roads (the oldest is reused first)")] public int ScorchMarks = 48;
        [Range(0f, 1f)] public float Volume = 0.8f;
    }
}
