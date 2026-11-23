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
    }
}
