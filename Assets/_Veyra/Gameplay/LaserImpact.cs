using UnityEngine;
using VeyraCity.AI;
using VeyraCity.Core;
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

    /// <summary>What a landed shot hit (CB 4.2: counted per session for the <c>[Combat]</c> log line).</summary>
    public enum ImpactKind { Static, Body, Traffic, Wreck, Walker }

    /// <summary>
    /// What a laser hit does to the world (allocation-free):
    /// <list type="bullet">
    /// <item>a walker the shot meets is knocked down, thrown along the shot (<see cref="Pedestrians.KnockDown"/>);</item>
    /// <item>a traffic car crashes out of its lane (<see cref="TrafficCar.Hit"/>); CB 3.3: with a profile it takes a
    /// heavier push levered off its centre line (it swerves), the scorch mark rides with it, and the hit that reaches
    /// <see cref="CombatFormProfile.TrafficHitsToWreck"/> wrecks it: lifted at the near side so it tips away, sparks, smoke;</item>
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
        /// <summary>How fast a hit walker is thrown along the shot, m/s (CB 4.2: 7, a hit that reads at a distance).</summary>
        public const float WalkerThrowSpeed = 7f;
        /// <summary>A traffic car's push acts this far to the side of the hit, m, so the car swerves and spins.</summary>
        const float SpinLever = 0.6f;
        /// <summary>A wreck's lift acts this far from the centre on the side nearest the shot, m, so it tips away.</summary>
        const float WreckLever = 0.4f;

        /// <summary>Applies one hit. <paramref name="profile"/> (the shooter's) sets the traffic push and wreck; without
        /// one a traffic car takes <see cref="LaserImpact.Impulse"/> and is never wrecked. Returns what was hit.</summary>
        public static ImpactKind Apply(in LaserImpact hit, CombatFxPool fx, Pedestrians walkers = null, CombatFormProfile profile = null)
        {
            bool people = walkers != null && walkers.enabled && walkers.gameObject.activeInHierarchy;
            var rb = hit.Body;
            var kind = ImpactKind.Static;
            if (hit.HitWalker)
            {
                kind = ImpactKind.Walker;
                if (people) walkers.KnockDown(hit.Walker, hit.Point, hit.Direction * WalkerThrowSpeed);
            }
            else if (rb != null)
            {
                if (rb.TryGetComponent<TrafficCar>(out var traffic))
                {
                    kind = ImpactKind.Traffic;
                    Vector3 right = rb.transform.right;
                    float side = Vector3.Dot(hit.Point - rb.worldCenterOfMass, right) >= 0f ? 1f : -1f;
                    float impulse = profile != null && !traffic.Wrecked ? profile.TrafficImpulseNs : hit.Impulse;   // CB 5.2: a wreck takes the normal push
                    int toWreck = profile != null ? profile.TrafficHitsToWreck : 0;
                    if (traffic.Hit(hit.Point + right * (side * SpinLever), hit.Direction * impulse, toWreck))
                    {
                        kind = ImpactKind.Wreck;
                        Vector3 away = Vector3.ProjectOnPlane(hit.Direction, Vector3.up).normalized;
                        VehicleEventLog.Impulse("wreck lift", rb, rb.worldCenterOfMass - away * WreckLever, Vector3.up * profile.WreckLiftNs);
                        rb.AddForceAtPosition(Vector3.up * profile.WreckLiftNs, rb.worldCenterOfMass - away * WreckLever, ForceMode.Impulse);
                        if (fx != null) fx.Wreck(rb.transform, hit.Point);
                    }
                    if (fx != null) fx.Scorch(hit.Point, hit.Normal, rb.transform);
                }
                else
                {
                    kind = ImpactKind.Body;
                    if (!rb.isKinematic)
                    {
                        if (VehicleEventLog.Enabled) VehicleEventLog.Impulse("weapon hit on a body", rb, hit.Point, hit.Direction * hit.Impulse);
                        rb.AddForceAtPosition(hit.Direction * hit.Impulse, hit.Point, ForceMode.Impulse);
                    }
                    else if (VehicleEventLog.Enabled) VehicleEventLog.Event("impulse", rb.name, hit.Point, $"weapon hit on a kinematic body: no push, {hit.Impulse:0} N*s ignored");
                }
                if (hit.Damage > 0f && rb.TryGetComponent<CarDamage>(out var damage))
                {
                    if (VehicleEventLog.Enabled) VehicleEventLog.Event("damage", rb.name, hit.Point, $"dent strength {hit.Damage:0.00}");
                    damage.ApplyImpact(hit.Point, hit.Normal, hit.Damage);
                }
            }
            else if (fx != null) fx.Scorch(hit.Point, hit.Normal);
            if (fx != null) fx.Impact(hit.Point, hit.Normal);
            if (people) walkers.Alarm(hit.Point, PanicRadius);
            return kind;
        }
    }
}
