using System;
using System.Collections.Generic;
using UnityEngine;
using VeyraCity.AI;
using VeyraCity.Core;
using VeyraCity.VehiclePhysics;

namespace VeyraCity.Gameplay
{
    /// <summary>
    /// The vehicle's laser weapon and the single reader of its <see cref="CombatIntent"/>: the transformation toggle
    /// goes to <see cref="VehicleTransformation"/>; in the assault form a held trigger fires hitscan shots from the
    /// roof turret's alternating barrels at <see cref="CombatFormProfile.ShotsPerSecond"/>, paid from a bounded energy
    /// cell. A 10 Hz auto-aim picks the traffic car or rival nearest the centre of a cone ahead (with line of sight) and
    /// slews the turret to it; without a target it fires ahead, dipped <see cref="CombatFormProfile.RestDepressionDeg"/>.
    /// A shot's hit lands when its visible bolt arrives (<see cref="CombatFxPool"/>) and is applied by
    /// <see cref="LaserImpacts"/>. The auto-aim never picks pedestrians, but a walker the shot meets is knocked down
    /// (CB 3.2). Allocation-free after <see cref="Bind"/>; the cost is reported to <see cref="FrameCost"/> as "Combat".
    /// </summary>
    public sealed class VehicleCombatSystem : MonoBehaviour
    {
        VehicleController vehicle;
        VehicleTransformation form;
        ICombatIntentSource source;
        CombatFormProfile profile;
        CombatFxPool fx;
        TrafficSystem traffic;
        IReadOnlyList<VehicleController> rivals;
        Pedestrians walkers;
        Action<LaserImpact> onArrived;
        bool ownsProfile;
        CombatMath.WeaponState weapon;
        Rigidbody target;
        float aimYaw, aimPitch, scanTimer, sinceMuzzleAlarm = 99f;
        int barrel;
        /// <summary>Walkers this close to a firing turret run from it, m (at most every 0.4 s).</summary>
        const float MuzzlePanicRadius = 7f;

        /// <summary>When true, nothing advances on its own; the owner (a test, a harness) calls <see cref="Tick"/>.</summary>
        public bool ManualTick { get; set; }
        /// <summary>Set false where weapons are not allowed (races, menus); the transformation still works.</summary>
        public bool WeaponsFree { get; set; } = true;
        public float Energy01 => profile != null && profile.EnergyMax > 0f ? weapon.Energy / profile.EnergyMax : 0f;
        /// <summary>The body the turret is tracking, or null.</summary>
        public Rigidbody Target => target;
        public int ShotsFired { get; private set; }
        public CombatFxPool Fx => fx;
        public VehicleTransformation Form => form;
        public CombatFormProfile Profile => profile;
        /// <summary>Raised when a shot leaves the barrel (HUD, camera kick).</summary>
        public event Action<VehicleCombatSystem> Fired;
        /// <summary>Raised when a shot lands (hit markers, scoring).</summary>
        public event Action<LaserImpact> Impact;

        /// <summary>Binds the weapon to a vehicle and its transformation. Traffic and rivals are optional auto-aim
        /// targets; walkers (optional) panic near impacts and a firing turret. Without a profile the transformation's
        /// (or the code defaults) is used.</summary>
        public void Bind(VehicleController v, VehicleTransformation t, ICombatIntentSource s, CombatFormProfile p,
                         TrafficSystem trafficSystem = null, IReadOnlyList<VehicleController> rivalCars = null,
                         Pedestrians pedestrians = null)
        {
            vehicle = v;
            form = t;
            source = s;
            traffic = trafficSystem;
            rivals = rivalCars;
            walkers = pedestrians;
            if (p != null) profile = p;
            else if (t != null && t.Profile != null) profile = t.Profile;
            else if (profile == null) { profile = ScriptableObject.CreateInstance<CombatFormProfile>(); ownsProfile = true; }
            weapon = CombatMath.WeaponState.Full(profile);
            onArrived ??= OnArrived;   // one delegate for the lifetime: no allocation per shot
            if (fx == null) fx = CombatFxPool.Create(profile, onArrived);
            if (form != null)
            {
                form.FormChanged -= OnFormChanged;
                form.FormChanged += OnFormChanged;
            }
        }

        void Update()
        {
            if (!ManualTick) Tick(Time.deltaTime);
        }

        /// <summary>One frame of the weapon. With dt = 0 (paused) the intent is drained and nothing moves.</summary>
        public void Tick(float dt)
        {
            if (vehicle == null || profile == null) return;
            long t0 = FrameCost.Start();
            var intent = source != null ? source.ReadCombatIntent() : default;
            if (dt > 0f)
            {
                if (intent.ToggleTransform && form != null) form.Toggle();
                weapon.Tick(dt, profile);
                sinceMuzzleAlarm += dt;
                bool armed = WeaponsFree && form != null && form.IsAssault && form.Turret != null;
                Aim(dt, armed);
                if (armed && intent.Fire && weapon.TryFire(profile)) Fire();
                fx.Tick(dt);
            }
            FrameCost.Stop("Combat", t0);
        }

        void Aim(float dt, bool armed)
        {
            var turret = form != null ? form.Turret : null;
            if (turret == null) return;
            if (!armed) target = null;
            else
            {
                scanTimer -= dt;
                if (scanTimer <= 0f)
                {
                    scanTimer = 1f / Mathf.Max(1f, profile.AutoAimHz);
                    FindTarget(turret.Pitch.position);
                }
            }
            float wantYaw = 0f, wantPitch = profile.RestDepressionDeg;
            if (target != null)
            {
                var a = CombatMath.AimAngles(vehicle.transform.rotation, turret.Pitch.position, target.worldCenterOfMass);
                wantYaw = Mathf.Clamp(a.x, -profile.MaxYawDeg, profile.MaxYawDeg);
                wantPitch = Mathf.Clamp(a.y, -profile.MaxElevationDeg, profile.MaxDepressionDeg);
            }
            float step = profile.SlewDegPerSec * dt;
            aimYaw = Mathf.MoveTowards(aimYaw, wantYaw, step);
            aimPitch = Mathf.MoveTowards(aimPitch, wantPitch, step);
            turret.SetAim(aimYaw, aimPitch);
            if (form.Deploy01 > 0f) turret.Pose(form.Deploy01);
        }

        void FindTarget(Vector3 from)
        {
            target = null;
            float best = float.MaxValue;
            Vector3 fwd = vehicle.transform.forward;
            if (traffic != null)
            {
                var cars = traffic.Cars;
                for (int i = 0; i < cars.Count; i++)
                {
                    var c = cars[i];
                    if (c != null && c.enabled && c.gameObject.activeInHierarchy && c.TryGetComponent<Rigidbody>(out var rb))
                        Score(rb, from, fwd, ref best);
                }
            }
            if (rivals != null)
                for (int i = 0; i < rivals.Count; i++)
                {
                    var r = rivals[i];
                    if (r != null && r != vehicle && r.enabled && r.gameObject.activeInHierarchy) Score(r.Body, from, fwd, ref best);
                }
            if (target != null && (!Cast(from, target.worldCenterOfMass - from, profile.RangeMetres, out var hit) || hit.rigidbody != target))
                target = null;   // something is in the way
        }

        void Score(Rigidbody rb, Vector3 from, Vector3 fwd, ref float best)
        {
            if (rb == null) return;
            Vector3 to = rb.worldCenterOfMass - from;
            float d = to.magnitude;
            if (d < 2f || d > profile.RangeMetres) return;
            float angle = Vector3.Angle(fwd, to);
            if (angle > profile.AutoAimConeDeg) return;
            float score = angle + d * 0.05f;   // nearest the centre first, then nearer
            if (score < best) { best = score; target = rb; }
        }

        void Fire()
        {
            var muzzle = form.Turret.Muzzle;
            Vector3 dir = muzzle.forward;
            barrel ^= 1;
            Vector3 origin = muzzle.position + muzzle.right * ((barrel == 0 ? -0.10f : 0.10f) * muzzle.lossyScale.x);
            var impact = default(LaserImpact);
            Vector3 end = origin + dir * profile.RangeMetres;
            bool hasHit = Cast(origin, dir, profile.RangeMetres, out var h);
            if (hasHit)
            {
                end = h.point;
                impact = new LaserImpact
                {
                    Point = h.point, Normal = h.normal, Direction = dir, Collider = h.collider, Body = h.rigidbody,
                    Impulse = profile.ImpulseNs, Damage = profile.DamageStrength, Shooter = vehicle,
                };
            }
            bool people = walkers != null && walkers.enabled && walkers.gameObject.activeInHierarchy;
            // CB 3.2: a walker in front of whatever the ray met takes the shot
            if (people && walkers.Raycast(origin, dir, hasHit ? Vector3.Distance(origin, h.point) : profile.RangeMetres,
                                          out float walkerDistance, out int walker))
            {
                end = origin + dir * walkerDistance;
                impact = new LaserImpact
                {
                    Point = end, Normal = -dir, Direction = dir, HitWalker = true, Walker = walker,
                    Impulse = profile.ImpulseNs, Damage = profile.DamageStrength, Shooter = vehicle,
                };
                hasHit = true;
            }
            fx.Launch(origin, end, hasHit, impact);
            fx.Muzzle(origin, dir);
            if (people && sinceMuzzleAlarm >= 0.4f)
            {
                walkers.Alarm(origin, MuzzlePanicRadius);   // people near a firing car run from it
                sinceMuzzleAlarm = 0f;
            }
            ShotsFired++;
            Fired?.Invoke(this);
        }

        /// <summary>Nearest hit along a ray that is not this vehicle (a shot that starts inside or above our own body
        /// passes through it). Allocation-free.</summary>
        bool Cast(Vector3 origin, Vector3 dir, float range, out RaycastHit hit)
        {
            hit = default;
            if (dir.sqrMagnitude < 1e-8f) return false;
            dir.Normalize();
            Rigidbody own = vehicle.Body;
            float travelled = 0f;
            for (int k = 0; k < 4; k++)
            {
                if (!Physics.Raycast(origin + dir * travelled, dir, out hit, range - travelled, Physics.DefaultRaycastLayers,
                                     QueryTriggerInteraction.Ignore)) return false;
                if (hit.rigidbody == null || hit.rigidbody != own) return true;
                travelled += hit.distance + 0.05f;
                if (travelled >= range) return false;
            }
            return false;
        }

        void OnArrived(LaserImpact hit)
        {
            LaserImpacts.Apply(hit, fx, walkers, profile);
            Impact?.Invoke(hit);
        }

        void OnFormChanged(VehicleTransformation t, VehicleTransformation.Form f)
        {
            if (fx != null && (f == VehicleTransformation.Form.Deploying || f == VehicleTransformation.Form.Retracting))
                fx.PlayTransform(t.transform.position, f == VehicleTransformation.Form.Deploying);
        }

        void OnDestroy()
        {
            if (form != null) form.FormChanged -= OnFormChanged;
            if (fx != null) Kill(fx.gameObject);
            if (ownsProfile && profile != null) Kill(profile);
        }

        static void Kill(UnityEngine.Object o)
        {
            if (Application.isPlaying) Destroy(o);
            else DestroyImmediate(o);
        }
    }
}
