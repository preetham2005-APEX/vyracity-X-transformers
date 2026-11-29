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

        /// <summary>
        /// CB13: where to aim from <paramref name="from"/> so a projectile leaving at <paramref name="speed"/> along the aim plus the
        /// shooter's velocity meets a target at <paramref name="at"/> moving at <paramref name="targetVelocity"/> (both straight lines):
        /// the earliest positive time of |p + v t| = speed t, with p and v relative to the shooter. No solution (a target outrunning the
        /// shot): the target itself.
        /// </summary>
        public static Vector3 Intercept(Vector3 from, Vector3 shooterVelocity, Vector3 at, Vector3 targetVelocity, float speed)
        {
            Vector3 p = at - from, v = targetVelocity - shooterVelocity;
            float a = Vector3.Dot(v, v) - speed * speed, b = 2f * Vector3.Dot(p, v), c = Vector3.Dot(p, p);
            float t;
            if (Mathf.Abs(a) < 1e-4f) t = b < 0f ? -c / b : -1f;
            else
            {
                float disc = b * b - 4f * a * c;
                if (disc < 0f) return at;
                float sq = Mathf.Sqrt(disc), t1 = (-b - sq) / (2f * a), t2 = (-b + sq) / (2f * a);
                t = t1 > 0f && (t1 < t2 || t2 <= 0f) ? t1 : t2;
            }
            return t > 0f ? at + v * t : at;
        }
    }
}
