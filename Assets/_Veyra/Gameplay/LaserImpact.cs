using UnityEngine;
using VeyraCity.AI;
using VeyraCity.Core;
using VeyraCity.VehiclePhysics;

namespace VeyraCity.Gameplay
{
    /// <summary>One laser hit, as it lands: where, which way the shot travelled, what it hit, and how hard it dents.</summary>
    public struct LaserImpact
    {
        public Vector3 Point, Normal, Direction;
        public Collider Collider;
        public Rigidbody Body;
        /// <summary>Dent strength 0..1 (from the shooter's profile). The push is no longer per shot: see <see cref="LaserImpacts.Push"/>.</summary>
        public float Damage;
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
    /// <item>CB12: a vehicle takes a small bounded push (<see cref="Push"/>): no hit throws a car any more (BUG-175);</item>
    /// <item>a traffic car's driver flinches (brakes, swerves away from the shot, eases back into the lane,
    /// <see cref="TrafficCar.Hit"/>); the hit that reaches <see cref="CombatFormProfile.TrafficHitsToWreck"/> disables it: it
    /// panic-brakes out of its lane, sparks and smokes (no lift); the scorch mark rides with it;</item>
    /// <item>a kinematic parked car turns dynamic with its parking brake on, so it takes the push like any car;</item>
    /// <item>any other loose body is pushed by its mass times <see cref="CombatFormProfile.PropHitDv"/>; a car with <see cref="CarDamage"/> also takes a dent;</item>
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

        static CombatFormProfile defaults;
        /// <summary>The code-default tuning, for callers without a shooter's profile (tests).</summary>
        static CombatFormProfile Defaults => defaults != null ? defaults : defaults = ScriptableObject.CreateInstance<CombatFormProfile>();

        /// <summary>
        /// CB12: the bounded physical reaction to one hit, returned as an impulse (N·s) to apply at <paramref name="at"/>. A vehicle takes a
        /// horizontal push along the shot at its centre-of-mass height (no roll or pitch lever), sized so its velocity changes by at most
        /// <see cref="CombatFormProfile.HitMaxDv"/> and its spin by at most <see cref="CombatFormProfile.HitMaxSpin"/> (an off-centre hit
        /// yaws it a little); any other body takes <see cref="CombatFormProfile.PropHitDv"/> times its mass at the hit point.
        /// </summary>
        public static Vector3 Push(Rigidbody rb, bool vehicle, Vector3 point, Vector3 shot, CombatFormProfile profile, out Vector3 at)
        {
            at = point;
            if (rb == null) return Vector3.zero;
            if (profile == null) profile = Defaults;
            if (!vehicle) return shot.normalized * (rb.mass * profile.PropHitDv);
            Vector3 dir = Vector3.ProjectOnPlane(shot, Vector3.up);
            if (dir.sqrMagnitude < 1e-6f) return Vector3.zero;   // a shot straight down pushes a car into the road: nothing to give
            dir.Normalize();
            at = new Vector3(point.x, rb.worldCenterOfMass.y, point.z);
            float j = rb.mass * profile.HitMaxDv;
            float spinPerNs = VehicleEventLog.SpinChange(rb, at, dir).magnitude;   // rad/s per N·s (it is linear in the impulse)
            if (spinPerNs > 1e-6f) j = Mathf.Min(j, profile.HitMaxSpin / spinPerNs);
            return dir * j;
        }

        /// <summary>A car: on the Vehicle layer (P1) or carrying a car component (scripted test bodies may be on Default).</summary>
        static bool IsVehicle(Rigidbody rb, Collider col) =>
            (col != null && col.gameObject.layer == VeyraLayers.Vehicle) || rb.gameObject.layer == VeyraLayers.Vehicle
            || rb.TryGetComponent<VehicleController>(out _) || rb.TryGetComponent<ParkedCar>(out _) || rb.TryGetComponent<TrafficCar>(out _);

        /// <summary>Applies one hit with the shooter's <paramref name="profile"/> (the code defaults without one). Returns what was hit.</summary>
        public static ImpactKind Apply(in LaserImpact hit, CombatFxPool fx, Pedestrians walkers = null, CombatFormProfile profile = null)
        {
            if (profile == null) profile = Defaults;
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
                // CB11: a car with health takes the hit's damage first (its destruction smokes, burns and, for traffic, wrecks it)
                bool hasHealth = rb.TryGetComponent<VehicleHealth>(out var health);
                bool destroyed = hasHealth && health.TakeHit(hit.Point);
                var push = Push(rb, IsVehicle(rb, hit.Collider), hit.Point, hit.Direction, profile, out var at);
                if (rb.TryGetComponent<TrafficCar>(out var traffic))
                {
                    kind = destroyed ? ImpactKind.Wreck : ImpactKind.Traffic;
                    // without health (QA bodies) the shooter's TrafficHitsToWreck disables it
                    if (traffic.Hit(at, push, hasHealth ? 0 : profile.TrafficHitsToWreck, profile.TrafficFlinchSeconds, profile.TrafficSwerveMetres))
                    {
                        kind = ImpactKind.Wreck;
                        if (fx != null) fx.Wreck(rb.transform, hit.Point);
                    }
                    if (fx != null) fx.Scorch(hit.Point, hit.Normal, rb.transform);
                }
                else
                {
                    kind = destroyed ? ImpactKind.Wreck : ImpactKind.Body;
                    if (rb.isKinematic && rb.TryGetComponent<ParkedCar>(out var parked)) parked.Wake();
                    if (!rb.isKinematic)
                    {
                        VehicleEventLog.Impulse("weapon hit on a body", rb, at, push);
                        rb.AddForceAtPosition(push, at, ForceMode.Impulse);
                    }
                    else if (VehicleEventLog.Enabled) VehicleEventLog.Event("impulse", rb.name, hit.Point, "weapon hit on a kinematic body: no push");
                }
                if (hit.Damage > 0f && rb.TryGetComponent<CarDamage>(out var damage))
                {
                    if (VehicleEventLog.Enabled) VehicleEventLog.Event("damage", rb.name, hit.Point, $"dent strength {hit.Damage:0.00}");
                    damage.ApplyImpact(hit.Point, hit.Normal, hit.Damage);
                }
            }
            else if (fx != null) fx.Scorch(hit.Point, hit.Normal);
            if (fx != null) fx.Impact(hit.Point, hit.Normal, kind);   // CB17: the effect by what was hit
            if (people) walkers.Alarm(hit.Point, PanicRadius);
            return kind;
        }
    }
}
