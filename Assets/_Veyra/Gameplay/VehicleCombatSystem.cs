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
    /// C3: the turret goes all the way round. The aim is the player's (the mouse or the right stick turn it; the lock keys hold the
    /// nearest target, or cycle round the car); the auto-aim cone is round that aim, not the car's nose. With no aim input, no trigger
    /// and no lock for <see cref="AimHoldSeconds"/> it goes back to the nose (an AI never aims: its aim is always its nose). The barrels
    /// never fire through the car's own body: they rise where the hull is in the way, and a shot is held while it still is.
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
        // C3: the free aim, a world heading (turning the car does not swing it) and a raise above the rest dip; the nose until the player aims
        float aimHeading, aimRaise, sinceAim = 99f;
        bool aimFree;
        Rigidbody locked;
        Collider[] ownColliders;
        readonly List<Rigidbody> lockCandidates = new List<Rigidbody>(64);
        readonly List<bool> lockHostile = new List<bool>(64);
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

        /// <summary>C3: seconds with no aim input, no trigger and no lock before the aim goes back to the car's nose (and the camera behind the car).</summary>
        public const float AimHoldSeconds = 1.5f;
        /// <summary>C3: the aim is the player's (aim input, a lock, or the trigger held since), not the car's nose: the camera looks along it.</summary>
        public bool Aiming => aimFree && WeaponsFree && form != null && form.IsAssault;
        /// <summary>C3: where the aim points, flat, in world space (the car's nose unless <see cref="Aiming"/>).</summary>
        public Vector3 AimDirection => Quaternion.Euler(0f, aimHeading, 0f) * Vector3.forward;
        /// <summary>C3: the turret's yaw relative to the car now, degrees (-180..180, + = right): the HUD's turret indicator.</summary>
        public float TurretYaw => aimYaw;
        /// <summary>C3: the car the lock keys hold (the nearest in any direction, or cycled round the car), or null.</summary>
        public Rigidbody LockedTarget => locked;
        /// <summary>C3: no barrel passes through, or would fire into, the car's own body at the turret's pose now.</summary>
        public bool HullClearNow => !HullBlocks(aimYaw, aimPitch);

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
            inCone = Vector3.Angle(AimDirection, point - from) <= (target != null ? profile.AutoAimConeDeg : profile.WalkerAimConeDeg);   // C3: round the aim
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
            ownColliders = v != null ? v.GetComponentsInChildren<Collider>(true) : null;   // C3: the hull the barrels never fire through
            aimHeading = v != null ? Heading(v.transform.forward) : 0f;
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
                UpdateAim(dt, armed, intent);   // C3: the free aim, the lock keys and the hold
                Aim(dt, armed, intent.Fire);
                // C3: never through our own body (held while the barrels are still rising clear of it)
                if (armed && intent.Fire && !HullBlocks(aimYaw, aimPitch) && (!RequireClearShot || ClearShot()) && weapon.TryFire(profile)) Fire();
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
            // C3: with nothing tracked the barrels follow the free aim (relative to the car), raised or lowered from the rest dip
            float wantYaw = aimFree ? Mathf.DeltaAngle(Heading(vehicle.transform.forward), aimHeading) : 0f;
            float wantPitch = Mathf.Clamp(profile.RestDepressionDeg - aimRaise, -profile.MaxElevationDeg, profile.MaxDepressionDeg);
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
                wantYaw = a.x;
                wantPitch = Mathf.Clamp(a.y, -profile.MaxElevationDeg, profile.MaxDepressionDeg);
            }
            if (profile.MaxYawDeg < 180f) wantYaw = Mathf.Clamp(wantYaw, -profile.MaxYawDeg, profile.MaxYawDeg);   // C3: 180 = all the way round
            // C3: the barrels rise where the hull is in the way, at the yaw they go to and the yaw they pass now
            if (form.Deploy01 > 0f) wantPitch = Mathf.Min(ClearPitch(wantYaw, wantPitch), ClearPitch(aimYaw, wantPitch));
            float step = profile.SlewDegPerSec * dt;
            aimYaw = Mathf.DeltaAngle(0f, Mathf.MoveTowardsAngle(aimYaw, wantYaw, step));   // C3: the short way round, kept in -180..180
            aimPitch = Mathf.MoveTowards(aimPitch, wantPitch, step);
            turret.SetAim(aimYaw, aimPitch);
            if (form.Deploy01 > 0f) turret.Pose(form.Deploy01);
        }

        void FindTarget(Vector3 from, bool firing)
        {
            target = null;
            targetWalker = -1;
            float best = float.MaxValue;
            Vector3 fwd = AimDirection;   // C3: the cone is round the aim, not the car's nose
            if (locked != null)   // C3: a lock is tracked in any direction while it can be seen
            {
                aimError = AimErrorDeg > 0f ? UnityEngine.Random.insideUnitCircle * AimErrorDeg : Vector2.zero;
                target = Cast(from, locked.worldCenterOfMass - from, profile.RangeMetres, out var seen) && seen.rigidbody == locked ? locked : null;
                targetCar = null;
                if (target != null) target.TryGetComponent(out targetCar);
                return;
            }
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

        /// <summary>C3: the aim from the intent: the mouse or the stick turn it (any direction), the lock keys hold a target, and with no
        /// aim input, no trigger and no lock for <see cref="AimHoldSeconds"/> it goes back to the car's nose. An AI never aims, so its
        /// aim is always its nose, as before C3.</summary>
        void UpdateAim(float dt, bool armed, in CombatIntent intent)
        {
            float nose = Heading(vehicle.transform.forward);
            if (!armed) { aimFree = false; locked = null; sinceAim = 99f; }
            else
            {
                if (intent.LockNearest) locked = locked != null ? null : PickLock(0);
                if (intent.CycleTarget != 0) { var next = PickLock(intent.CycleTarget > 0 ? 1 : -1); if (next != null) locked = next; }
                if (locked != null && !Lockable(locked)) locked = null;   // destroyed, gone or out of range
                bool turned = intent.AimDelta.sqrMagnitude > 1e-8f;
                if (turned)
                {
                    if (!aimFree) { aimHeading = nose; aimRaise = 0f; }   // it starts from the nose
                    locked = null;   // the mouse or the stick take over from a lock
                    aimHeading = Mathf.Repeat(aimHeading + intent.AimDelta.x, 360f);
                    aimRaise = Mathf.Clamp(aimRaise + intent.AimDelta.y, profile.RestDepressionDeg - profile.MaxDepressionDeg, profile.RestDepressionDeg + profile.MaxElevationDeg);
                    aimFree = true;
                }
                if (locked != null) aimFree = true;
                sinceAim = turned || locked != null || (intent.Fire && aimFree) ? 0f : sinceAim + dt;
                if (aimFree && sinceAim >= AimHoldSeconds) aimFree = false;   // back to the nose; the camera eases back behind the car
            }
            if (!aimFree) { aimHeading = nose; aimRaise = 0f; }
            else if (locked != null)
            {
                Vector3 to = locked.worldCenterOfMass - vehicle.transform.position;
                if (to.x * to.x + to.z * to.z > 0.01f) aimHeading = Heading(to);
            }
        }

        static float Heading(Vector3 v) => Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;

        /// <summary>C3: a target for the lock keys: <paramref name="dir"/> 0 the nearest in any direction (a hostile first), +1 / -1 the next
        /// one clockwise / anticlockwise round the car from the aim. Only targets in range with a clear line; null when there is none.</summary>
        Rigidbody PickLock(int dir)
        {
            var turret = form != null ? form.Turret : null;
            Vector3 from = turret != null ? turret.Pitch.position : vehicle.transform.position;
            GatherLockCandidates();
            float aim = locked != null ? Heading(locked.worldCenterOfMass - from) : aimHeading;
            Rigidbody best = null;
            float bestScore = float.MaxValue;
            for (int i = 0; i < lockCandidates.Count; i++)
            {
                var rb = lockCandidates[i];
                if (dir != 0 && rb == locked) continue;
                Vector3 to = rb.worldCenterOfMass - from;
                float d = to.magnitude;
                if (d < 2f || d > profile.RangeMetres) continue;
                float score;
                if (dir == 0) score = d - (lockHostile[i] ? HostileLockBonusMetres : 0f);
                else
                {
                    score = Mathf.Repeat(Mathf.DeltaAngle(aim, Heading(to)) * dir, 360f);   // how far round, the way it cycles
                    if (score < 1f) score += 360f;   // one straight along the aim comes last
                }
                if (score >= bestScore) continue;
                if (!Cast(from, to, profile.RangeMetres, out var hit) || hit.rigidbody != rb) continue;   // out of sight
                bestScore = score;
                best = rb;
            }
            return best;
        }

        /// <summary>C3: the nearest-target lock takes a hostile as if it were this much nearer, m.</summary>
        const float HostileLockBonusMetres = 40f;

        void GatherLockCandidates()
        {
            lockCandidates.Clear();
            lockHostile.Clear();
            if (traffic != null)
            {
                var cars = traffic.Cars;
                for (int i = 0; i < cars.Count; i++)
                {
                    var c = cars[i];
                    if (c != null && c.enabled && !c.Wrecked && c.gameObject.activeInHierarchy && c.TryGetComponent<Rigidbody>(out var rb)) { lockCandidates.Add(rb); lockHostile.Add(false); }
                }
            }
            AddLockCars(rivals, false);
            AddLockCars(ExtraTargets, true);
        }

        void AddLockCars(IReadOnlyList<VehicleController> list, bool hostile)
        {
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
            {
                var r = list[i];
                if (r == null || r == vehicle || !r.enabled || !r.gameObject.activeInHierarchy || r.Body == null) continue;
                if (r.TryGetComponent<VehicleHealth>(out var h) && h.Condition == VehicleHealth.State.Destroyed) continue;
                lockCandidates.Add(r.Body);
                lockHostile.Add(hostile);
            }
        }

        /// <summary>C3: a held lock is kept while its car is whole, active and within range (10 % slack).</summary>
        bool Lockable(Rigidbody rb)
        {
            if (rb == null || !rb.gameObject.activeInHierarchy) return false;
            if (rb.TryGetComponent<VehicleHealth>(out var h) && h.Condition == VehicleHealth.State.Destroyed) return false;
            if (rb.TryGetComponent<TrafficCar>(out var tc) && (tc.Wrecked || !tc.enabled)) return false;
            return (rb.worldCenterOfMass - vehicle.transform.position).sqrMagnitude < profile.RangeMetres * profile.RangeMetres * 1.21f;
        }

        /// <summary>C3: a barrel at this yaw and pitch (relative to the car, deployed) would pass through, or fire into, the car's own body
        /// within <see cref="HullCheckMetres"/>.</summary>
        public bool HullBlocks(float yawDeg, float pitchDeg)
        {
            var turret = form != null ? form.Turret : null;
            if (turret == null || ownColliders == null) return false;
            for (int b = 0; b < 2; b++)
            {
                var ray = turret.BarrelRay(yawDeg, pitchDeg, b);
                for (int i = 0; i < ownColliders.Length; i++)
                {
                    var c = ownColliders[i];
                    if (c != null && c.enabled && !c.isTrigger && c.Raycast(ray, out _, HullCheckMetres)) return true;
                }
            }
            return false;
        }

        /// <summary>C3: the lowest pitch at or above <paramref name="want"/> (2 degree steps, up to the elevation limit) at which no barrel
        /// meets the hull; the limit itself when even that is blocked (Tick then holds the trigger).</summary>
        float ClearPitch(float yawDeg, float want)
        {
            if (!HullBlocks(yawDeg, want)) return want;
            for (float p = want - 2f; p >= -profile.MaxElevationDeg; p -= 2f)
                if (!HullBlocks(yawDeg, p)) return p;
            return -profile.MaxElevationDeg;
        }

        /// <summary>C3: how far along a barrel the hull check looks, m (the whole car is within it).</summary>
        const float HullCheckMetres = 8f;

        /// <summary>C3: where the barrels point now: the first thing along them within range, else the end of the range (the HUD's reticle).</summary>
        public bool TryGetAimPoint(out Vector3 point)
        {
            point = default;
            var turret = form != null ? form.Turret : null;
            if (turret == null || !turret.gameObject.activeInHierarchy) return false;
            Vector3 from = turret.Pitch.position, dir = turret.Muzzle.forward;
            point = Cast(from, dir, profile.RangeMetres, out var hit) ? hit.point : from + dir * profile.RangeMetres;
            return true;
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
