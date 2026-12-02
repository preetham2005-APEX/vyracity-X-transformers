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
    /// <see cref="LaserImpacts"/>; a walker the shot meets is knocked down (CB 3.2). CB 4.2: while the trigger is held and
    /// no vehicle is in reach, the auto-aim tracks the walker nearest the centre of a narrower cone (vehicles first), and
    /// each landed hit is counted by kind for a <c>[Combat]</c> session line in the log. Allocation-free after
    /// <see cref="Bind"/> (the log line is written once, when the weapon goes); the cost shows in <see cref="FrameCost"/>
    /// as "Combat".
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
        TrafficCar targetCar;   // CB13: a kinematic traffic target's motion is its lane speed, not its rigidbody's velocity
        int targetWalker = -1;
        readonly int[] hitsByKind = new int[5];   // by ImpactKind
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
        /// <summary>CB 4.2: the walker the turret is tracking (a <see cref="Pedestrians"/> handle), or -1.</summary>
        public int TargetWalker => targetWalker;
        /// <summary>CB 4.2: landed hits of one kind since this weapon was bound.</summary>
        public int Hits(ImpactKind kind) => hitsByKind[(int)kind];
        public int ShotsFired { get; private set; }
        /// <summary>T6: set on a hostile's weapon (its car's name): its session line reads "[Combat] hostile &lt;tag&gt; session: ..." so it is never
        /// taken for the player's.</summary>
        public string SessionTag { get; set; }
        /// <summary>CB16: the barrel the last shot left (0 left, 1 right).</summary>
        public int LastBarrel => barrel;
        public CombatFxPool Fx => fx;
        public VehicleTransformation Form => form;
        public CombatFormProfile Profile => profile;
        /// <summary>Raised when a shot leaves the barrel (HUD, camera kick).</summary>
        public event Action<VehicleCombatSystem> Fired;
        /// <summary>Raised when a shot lands (hit markers, scoring).</summary>
        public event Action<LaserImpact> Impact;
        /// <summary>CB19-Q: raised with what each landed shot hit (Wreck = this hit destroyed it): hit and kill markers.</summary>
        public event Action<ImpactKind> Landed;
        /// <summary>CB19-Q: the trigger is held while the weapon is armed.</summary>
        public bool TriggerHeld { get; private set; }
        /// <summary>CB19-Q: the cell holds at least one shot.</summary>
        public bool CanFire => profile != null && weapon.Energy >= profile.EnergyPerShot;
        /// <summary>T6: more cars the auto-aim may pick, like rivals (the hostiles of a free-roam fight); destroyed ones are skipped.</summary>
        public IReadOnlyList<VehicleController> ExtraTargets { get; set; }
        /// <summary>T6: a hostile's weapon fires only when the shot leaving the next barrel has a clear line to the car it tracks (never
        /// without a line of sight, whatever its driver's 10 Hz view says).</summary>
        public bool RequireClearShot { get; set; }
        /// <summary>T6: aim error, degrees (an AI's skill): the turret aims off by up to this much, re-rolled at each target scan.</summary>
        public float AimErrorDeg { get; set; }
        Vector2 aimError;

        /// <summary>
        /// CB19-Q: what the auto-aim is tracking (a vehicle's centre of mass or a walker's chest) and whether it is inside the aim cone
        /// now (it had a clear line of sight at the last scan, 10 Hz). False with nothing tracked.
        /// </summary>
        public bool TryGetLock(out Vector3 point, out bool inCone)
        {
            point = default;
            inCone = false;
            if (target != null) point = target.worldCenterOfMass;
            else if (targetWalker < 0 || walkers == null || !walkers.ChestOf(targetWalker, out point)) return false;
            var turret = form != null ? form.Turret : null;
            Vector3 from = turret != null ? turret.Pitch.position : vehicle.transform.position;
            inCone = Vector3.Angle(vehicle.transform.forward, point - from) <= (target != null ? profile.AutoAimConeDeg : profile.WalkerAimConeDeg);
            return true;
        }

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

        void FixedUpdate()
        {
            if (!ManualTick) Step(Time.fixedDeltaTime);
        }

        /// <summary>CB13: one physics step of the projectiles in flight (public so script-simulated tests can drive it).</summary>
        public void Step(float dt)
        {
            if (fx == null) return;
            long t0 = FrameCost.Start();
            fx.Step(dt, walkers);
            FrameCost.Stop("Combat", t0);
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
                TriggerHeld = armed && intent.Fire;
                Aim(dt, armed, intent.Fire);
                if (armed && intent.Fire && (!RequireClearShot || ClearShot()) && weapon.TryFire(profile)) Fire();
                if (form != null && form.Turret != null) form.Turret.Animate(dt);   // CB16: after the shot, so its recoil shows this frame
                fx.Tick(dt);
            }
            FrameCost.Stop("Combat", t0);
        }

        void Aim(float dt, bool armed, bool firing)
        {
            var turret = form != null ? form.Turret : null;
            if (turret == null) return;
            if (!armed) { target = null; targetWalker = -1; }
            else
            {
                if (!firing) targetWalker = -1;   // people are tracked only while the trigger is held
                scanTimer -= dt;
                if (scanTimer <= 0f)
                {
                    scanTimer = 1f / Mathf.Max(1f, profile.AutoAimHz);
                    FindTarget(turret.Pitch.position, firing);
                }
            }
            float wantYaw = 0f, wantPitch = profile.RestDepressionDeg;
            Vector3 aimAt = default;
            bool tracking = false;
            if (target != null)
            {
                // CB13: lead it: the shot is a projectile now, so aim where the target will be when the shot gets there
                Vector3 targetVel = target.isKinematic && targetCar != null ? targetCar.Forward * targetCar.Speed : target.linearVelocity;
                aimAt = CombatMath.Intercept(turret.Pitch.position, vehicle.Body.linearVelocity, target.worldCenterOfMass, targetVel, Mathf.Max(10f, profile.BoltSpeed));
                tracking = true;
            }
            else if (targetWalker >= 0)
            {
                tracking = walkers != null && walkers.ChestOf(targetWalker, out aimAt);
                if (!tracking) targetWalker = -1;   // down or gone
            }
            if (tracking)
            {
                var a = CombatMath.AimAngles(vehicle.transform.rotation, turret.Pitch.position, aimAt) + aimError;   // T6: an AI's aim error
                wantYaw = Mathf.Clamp(a.x, -profile.MaxYawDeg, profile.MaxYawDeg);
                wantPitch = Mathf.Clamp(a.y, -profile.MaxElevationDeg, profile.MaxDepressionDeg);
            }
            float step = profile.SlewDegPerSec * dt;
            aimYaw = Mathf.MoveTowards(aimYaw, wantYaw, step);
            aimPitch = Mathf.MoveTowards(aimPitch, wantPitch, step);
            turret.SetAim(aimYaw, aimPitch);
            if (form.Deploy01 > 0f) turret.Pose(form.Deploy01);
        }

        void FindTarget(Vector3 from, bool firing)
        {
            target = null;
            targetWalker = -1;
            float best = float.MaxValue;
            Vector3 fwd = vehicle.transform.forward;
            if (traffic != null)
            {
                var cars = traffic.Cars;
                for (int i = 0; i < cars.Count; i++)
                {
                    var c = cars[i];
                    // CB 5.2: never a wreck (the playtest saw the turret juggle one over the houses: 80 hits for 6 wrecks)
                    if (c != null && c.enabled && !c.Wrecked && c.gameObject.activeInHierarchy && c.TryGetComponent<Rigidbody>(out var rb))
                        Score(rb, from, fwd, ref best);
                }
            }
            ScoreCars(rivals, from, fwd, ref best, 0f);
            ScoreCars(ExtraTargets, from, fwd, ref best, HostileBonus);   // T6: in a fight the hostiles come before traffic
            aimError = AimErrorDeg > 0f ? UnityEngine.Random.insideUnitCircle * AimErrorDeg : Vector2.zero;
            if (target != null && (!Cast(from, target.worldCenterOfMass - from, profile.RangeMetres, out var hit) || hit.rigidbody != target))
                target = null;   // something is in the way
            targetCar = null;
            if (target != null) target.TryGetComponent(out targetCar);
            // CB 4.2: no vehicle in reach and the trigger held: the walker nearest the centre of a narrower cone, if nothing
            // solid stands between (walkers have no colliders, so any physics hit short of them blocks the shot)
            if (target == null && firing && walkers != null && walkers.enabled && walkers.gameObject.activeInHierarchy
                && walkers.NearestInCone(from, fwd, profile.WalkerAimConeDeg, profile.WalkerAimRange, out int walker, out Vector3 chest)
                && !Cast(from, chest - from, Vector3.Distance(from, chest), out _))
                targetWalker = walker;
        }

        /// <summary>T6: an extra target scores as if this many degrees nearer the centre of the cone.</summary>
        const float HostileBonus = 8f;

        void ScoreCars(IReadOnlyList<VehicleController> list, Vector3 from, Vector3 fwd, ref float best, float bonus)
        {
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
            {
                var r = list[i];
                if (r == null || r == vehicle || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                if (r.TryGetComponent<VehicleHealth>(out var h) && h.Condition == VehicleHealth.State.Destroyed) continue;   // T6: never a wreck
                Score(r.Body, from, fwd, ref best, bonus);
            }
        }

        void Score(Rigidbody rb, Vector3 from, Vector3 fwd, ref float best, float bonus = 0f)
        {
            if (rb == null) return;
            Vector3 to = rb.worldCenterOfMass - from;
            float d = to.magnitude;
            if (d < 2f || d > profile.RangeMetres) return;
            float angle = Vector3.Angle(fwd, to);
            if (angle > profile.AutoAimConeDeg) return;
            float score = angle + d * 0.05f - bonus;   // nearest the centre first, then nearer (T6: hostiles first)
            if (score < best) { best = score; target = rb; }
        }

        void Fire()
        {
            var turret = form.Turret;
            Vector3 dir = turret.Muzzle.forward;
            barrel ^= 1;
            Vector3 origin = turret.MuzzlePoint(barrel);
            // CB13: a projectile at the muzzle speed plus the car's own velocity; what it hits is found in flight (CombatFxPool.Step).
            // CB16: the projectile, the flash, the light, the sound and the recoil all leave the same barrel in this call
            fx.Launch(origin, dir * Mathf.Max(10f, profile.BoltSpeed) + vehicle.Body.linearVelocity,
                      new LaserImpact { Direction = dir, Damage = profile.DamageStrength, Shooter = vehicle });
            bool people = walkers != null && walkers.enabled && walkers.gameObject.activeInHierarchy;
            fx.Muzzle(origin, dir);
            turret.Kick(barrel);
            if (people && sinceMuzzleAlarm >= 0.4f)
            {
                walkers.Alarm(origin, MuzzlePanicRadius);   // people near a firing car run from it
                sinceMuzzleAlarm = 0f;
            }
            ShotsFired++;
            Fired?.Invoke(this);
        }

        /// <summary>T6: the next barrel has a clear line to the tracked target (<see cref="RequireClearShot"/>).</summary>
        bool ClearShot()
        {
            if (target == null || form == null || form.Turret == null) return false;
            Vector3 origin = form.Turret.MuzzlePoint(barrel ^ 1);
            return Cast(origin, target.worldCenterOfMass - origin, profile.RangeMetres, out var hit) && hit.rigidbody == target;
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
                if (!Physics.Raycast(origin + dir * travelled, dir, out hit, range - travelled, VeyraCity.Core.VeyraLayers.CombatMask,
                                     QueryTriggerInteraction.Ignore)) return false;
                if (hit.rigidbody == null || hit.rigidbody != own) return true;
                travelled += hit.distance + 0.05f;
                if (travelled >= range) return false;
            }
            return false;
        }

        void OnArrived(LaserImpact hit)
        {
            var kind = LaserImpacts.Apply(hit, fx, walkers, profile);
            hitsByKind[(int)kind]++;
            Impact?.Invoke(hit);
            Landed?.Invoke(kind);   // CB19-Q: in the same physics step as the impact effect, so the marker shows on the same frame
        }

        void OnFormChanged(VehicleTransformation t, VehicleTransformation.Form f)
        {
            if (fx != null && (f == VehicleTransformation.Form.Deploying || f == VehicleTransformation.Form.Retracting))
                fx.PlayTransform(t.Turret != null ? t.Turret.MountWorld : t.transform.position, f == VehicleTransformation.Form.Deploying);
        }

        /// <summary>CB 4.2: the session summary logged when the weapon goes: playtest evidence in Player.log.</summary>
        public string SessionLine() =>
            $"[Combat] session: {ShotsFired} shots; hits: traffic {Hits(ImpactKind.Traffic)}, cars wrecked {Hits(ImpactKind.Wreck)}, " +
            $"people {Hits(ImpactKind.Walker)}, other bodies {Hits(ImpactKind.Body)}, walls/road {Hits(ImpactKind.Static)}";   // T6 follow-up: a kill is not a traffic hit

        void OnDestroy()
        {
            if (ShotsFired > 0) Debug.Log(string.IsNullOrEmpty(SessionTag) ? SessionLine() : SessionLine().Replace("[Combat] session", "[Combat] hostile " + SessionTag + " session"));   // once per car: F5 swaps, respawns and quitting all end a session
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
