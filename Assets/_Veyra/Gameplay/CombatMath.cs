using UnityEngine;

namespace VeyraCity.Gameplay
{
    /// <summary>The weapon's pure rules (unit-tested): fire rate, the bounded energy cell, and turret aim angles.</summary>
    public static class CombatMath
    {
        /// <summary>
        /// Fire rate and energy: a shot needs the cooldown elapsed and one shot's energy; the cell regenerates after a
        /// short pause from the last shot (a bounded meter like nitro, never heat).
        /// </summary>
        public struct WeaponState
        {
            public float Energy, Cooldown, SinceShot;

            public static WeaponState Full(CombatFormProfile p) => new WeaponState { Energy = p.EnergyMax, SinceShot = 999f };

            public void Tick(float dt, CombatFormProfile p)
            {
                Cooldown = Mathf.Max(0f, Cooldown - dt);
                SinceShot += dt;
                if (SinceShot >= p.RegenDelaySeconds) Energy = Mathf.Min(p.EnergyMax, Energy + p.EnergyRegenPerSecond * dt);
            }

            /// <summary>True (and the shot is paid for) when a shot may leave now.</summary>
            public bool TryFire(CombatFormProfile p)
            {
                if (Cooldown > 0f || Energy < p.EnergyPerShot) return false;
                Energy -= p.EnergyPerShot;
                Cooldown += 1f / Mathf.Max(0.5f, p.ShotsPerSecond);
                SinceShot = 0f;
                return true;
            }
        }

        /// <summary>
        /// Yaw and pitch in degrees, in the frame of <paramref name="basis"/>, that point from <paramref name="from"/>
        /// at <paramref name="to"/>: yaw positive to the right, pitch in Unity's sense (positive = down).
        /// </summary>
        public static Vector2 AimAngles(Quaternion basis, Vector3 from, Vector3 to)
        {
            Vector3 local = Quaternion.Inverse(basis) * (to - from);
            float flat = Mathf.Sqrt(local.x * local.x + local.z * local.z);
            return new Vector2(Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg, -Mathf.Atan2(local.y, flat) * Mathf.Rad2Deg);
        }
    }
}
