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
        [Tooltip("Bump when tuning changes; recorded in telemetry")] public int TuningVersion = 1;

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
        [Tooltip("Push given to a loose body that is hit, N·s")] public float ImpulseNs = 2600f;
        [Tooltip("Dent strength on cars that take damage, 0..1")] [Range(0f, 1f)] public float DamageStrength = 0.35f;
        [Tooltip("Auto-aim: the target nearest the centre inside this cone (from the car's nose) is tracked, degrees")] public float AutoAimConeDeg = 12f;
        [Tooltip("Auto-aim target scans per second")] public float AutoAimHz = 10f;
        [Tooltip("CB 4.2: while the trigger is held and no vehicle is in reach, a walker inside this narrower cone (degrees) " +
                 "and range (m) is tracked; shots meet the road ~58 m out anyway")]
        public float WalkerAimConeDeg = 8f, WalkerAimRange = 60f;
        [Tooltip("Turret slew rate, degrees per second")] public float SlewDegPerSec = 220f;
        [Tooltip("Turret yaw limit either side, and how far the barrels raise and lower, degrees")] public float MaxYawDeg = 35f, MaxElevationDeg = 14f, MaxDepressionDeg = 10f;
        [Tooltip("Barrel dip with no target, degrees down. The muzzle is ~1.45 m up on the stock Kite, so a level shot skims " +
                 "over sedan roofs; 1.5 meets a car or a person in the first ~40 m and lands on the road ~58 m out " +
                 "(measured by Veyra/Combat/Test)")] public float RestDepressionDeg = 1.5f;

        [Header("Traffic hits (CB 3.3)")]
        [Tooltip("Push on a traffic car per hit, N·s (1350 kg: ~3.7 m/s), levered off the centre line so the car swerves")]
        public float TrafficImpulseNs = 5000f;
        [Tooltip("Hits that wreck a traffic car: it tips over, throws sparks and smokes until it is cleared 10 s later")]
        public int TrafficHitsToWreck = 4;
        [Tooltip("Upward push of a wreck, N·s, at the side nearest the shot, so the car tips away from it")]
        public float WreckLiftNs = 6500f;

        [Header("Energy cell (a bounded meter like nitro; no heat)")]
        public float EnergyMax = 100f;
        [Tooltip("Energy per shot, regeneration per second, and the pause after a shot before it regenerates (s)")]
        public float EnergyPerShot = 4f, EnergyRegenPerSecond = 22f, RegenDelaySeconds = 0.6f;

        [Header("Look and sound")]
        [Tooltip("Visible bolt speed, m/s; the hit lands when the bolt arrives")] public float BoltSpeed = 420f;
        [Tooltip("Bolt streak length and thickness, m")] public float BoltLength = 2.6f, BoltWidth = 0.08f;
        [ColorUsage(false, true)] public Color BoltColour = new Color(5.0f, 1.9f, 0.45f, 1f);
        [ColorUsage(false, true)] public Color FlashColour = new Color(6.0f, 2.6f, 0.8f, 1f);
        [Tooltip("Scorch marks kept on walls and roads (the oldest is reused first)")] public int ScorchMarks = 48;
        [Range(0f, 1f)] public float Volume = 0.8f;
    }
}
