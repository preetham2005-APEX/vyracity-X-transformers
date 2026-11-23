using UnityEngine;
using VeyraCity.AI;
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
        /// <summary>CB 3.2: the shot met a walker (<see cref="Pedestrians.Raycast"/>); <see cref="Walker"/> is their handle.</summary>
        public bool HitWalker;
        public int Walker;
    }

    /// <summary>
    /// What a laser hit does to the world (allocation-free):
    /// <list type="bullet">
    /// <item>a walker the shot meets is knocked down, thrown along the shot (<see cref="Pedestrians.KnockDown"/>);</item>
    /// <item>a traffic car crashes out of its lane and takes the push (<see cref="TrafficCar.Hit"/>);</item>
    /// <item>any other loose rigid body is pushed; a car with <see cref="CarDamage"/> also takes a dent;</item>
    /// <item>static geometry (roads, walls, COL_ / UCX_ / UBX_ colliders) gets a scorch mark;</item>
    /// <item>other walkers near the impact panic and dive clear (<see cref="Pedestrians.Alarm"/>);</item>
    /// <item>every hit flashes, throws sparks and cracks.</item>
    /// </list>
    /// </summary>
    public static class LaserImpacts
    {
        /// <summary>Walkers within this distance of an impact dive clear, m.</summary>
        public const float PanicRadius = 10f;
        /// <summary>How fast a hit walker is thrown along the shot, m/s.</summary>
        public const float WalkerThrowSpeed = 5f;

        public static void Apply(in LaserImpact hit, CombatFxPool fx, Pedestrians walkers = null)
        {
            bool people = walkers != null && walkers.enabled && walkers.gameObject.activeInHierarchy;
            var rb = hit.Body;
            if (hit.HitWalker)
            {
                if (people) walkers.KnockDown(hit.Walker, hit.Point, hit.Direction * WalkerThrowSpeed);
            }
            else if (rb != null)
            {
                Vector3 push = hit.Direction * hit.Impulse;
                if (rb.TryGetComponent<TrafficCar>(out var traffic)) traffic.Hit(hit.Point, push);
                else if (!rb.isKinematic) rb.AddForceAtPosition(push, hit.Point, ForceMode.Impulse);
                if (hit.Damage > 0f && rb.TryGetComponent<CarDamage>(out var damage)) damage.ApplyImpact(hit.Point, hit.Normal, hit.Damage);
            }
            else if (fx != null) fx.Scorch(hit.Point, hit.Normal);
            if (fx != null) fx.Impact(hit.Point, hit.Normal);
            if (people) walkers.Alarm(hit.Point, PanicRadius);
        }
    }
}
