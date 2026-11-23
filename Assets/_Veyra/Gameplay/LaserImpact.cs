using UnityEngine;
using VeyraCity.VehiclePhysics;

namespace VeyraCity.Gameplay
{
    /// <summary>One laser hit, as it lands: where, which way the shot travelled, what it hit, and how hard.</summary>
    public struct LaserImpact
    {
        public Vector3 Point, Normal, Direction;
        public Collider Collider;
        public Rigidbody Body;
        /// <summary>Push in N·s and dent strength 0..1 (from the shooter's profile).</summary>
        public float Impulse, Damage;
        public VehicleController Shooter;
    }

    /// <summary>
    /// What a laser hit does to the world. CB 2.3: loose rigid bodies are pushed, static geometry (roads, walls,
    /// COL_ / UCX_ / UBX_ colliders) gets a scorch mark, every hit flashes and throws sparks. Allocation-free.
    /// </summary>
    public static class LaserImpacts
    {
        public static void Apply(in LaserImpact hit, CombatFxPool fx)
        {
            var rb = hit.Body;
            if (rb != null)
            {
                if (!rb.isKinematic) rb.AddForceAtPosition(hit.Direction * hit.Impulse, hit.Point, ForceMode.Impulse);
            }
            else if (fx != null) fx.Scorch(hit.Point, hit.Normal);
            if (fx != null) fx.Impact(hit.Point, hit.Normal);
        }
    }
}
