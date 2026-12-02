using System;
using UnityEngine;
using VeyraCity.AI;
using VeyraCity.Assists;
using VeyraCity.Core;
using VeyraCity.VehiclePhysics;

namespace VeyraCity.Gameplay
{
    /// <summary>
    /// CB11: a vehicle's health. Weapon hits (<see cref="TakeHit"/>) and collisions above
    /// <see cref="VehicleDurabilityProfile.CrashDamageDv"/> take it from Healthy through Damaged (light smoke) and Critical (heavy
    /// smoke, less power) to Destroyed: driver off, brakes on, lamps out, burnt paint, fire and smoke, and one bounded explosion
    /// (≤ <see cref="VehicleDurabilityProfile.ExplosionDv"/> up, ≤ <see cref="VehicleDurabilityProfile.ExplosionSpin"/>). A destroyed
    /// traffic car panic-brakes out of its lane instead (<see cref="TrafficCar.Wreck"/>: no explosion, no lift). <see cref="Restore"/>
    /// brings a car back whole with a shield; a pooled car comes back whole when it is enabled again.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class VehicleHealth : MonoBehaviour
    {
        public enum Kind { Car, Traffic, Parked }
        public enum State { Healthy, Damaged, Critical, Destroyed }

        public Kind Type { get; private set; }
        public State Condition { get; private set; }
        public float Health { get; private set; }
        public float Max { get; private set; }
        public float Health01 => Max > 0f ? Health / Max : 0f;
        public bool Shielded => Time.time < shieldUntil;
        /// <summary>T5: the player's own car (takes <see cref="VehicleDurabilityProfile.PlayerCrashScale"/> of crash damage). Set by
        /// <see cref="Bind"/> when this is <see cref="GameFlow"/>'s player car; tests set it.</summary>
        public bool IsPlayer { get; set; }
        /// <summary>T5: velocity change of the last collision and the largest since <see cref="Restore"/>, m/s (evidence for the crash tuning).</summary>
        public float LastCrashDv { get; private set; }
        public float MaxCrashDv { get; private set; }
        /// <summary>T5: the paint colour before it burnt (wreck debris wears it), read when the car is destroyed.</summary>
        public Color PaintColour { get; private set; } = new Color(0.5f, 0.5f, 0.52f, 1f);
        /// <summary>Raised on every change of state (and with Healthy after <see cref="Restore"/>).</summary>
        public event Action<VehicleHealth, State> Changed;
        /// <summary>CB19-Q: damage taken (amount, where), whether or not the state changes.</summary>
        public event Action<VehicleHealth, float, Vector3> Damaged;

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        VehicleDurabilityProfile profile;
        Rigidbody rb;
        VehicleDriver driver;
        TrafficCar traffic;
        ParkedCar parked;
        CarDamage carDamage;
        CarLampFX lamps;
        float shieldUntil;
        Renderer[] rends;
        MaterialPropertyBlock[][] saved;
        MaterialPropertyBlock tint;
        bool burnt;

        /// <summary>Sets the car up; <paramref name="carDriver"/> is the driver whose controls a Critical or Destroyed car limits.</summary>
        public void Bind(VehicleDurabilityProfile p, Kind kind, VehicleDriver carDriver = null)
        {
            profile = p != null ? p : VehicleDurabilityProfile.Defaults;
            Type = kind;
            rb = GetComponent<Rigidbody>();
            traffic = GetComponent<TrafficCar>();
            parked = GetComponent<ParkedCar>();
            carDamage = GetComponent<CarDamage>();
            lamps = GetComponentInChildren<CarLampFX>(true);
            if (driver != null) driver.PostProcess -= Filter;
            driver = carDriver;
            if (driver != null) driver.PostProcess += Filter;
            var flow = GameFlow.Instance;
            IsPlayer = kind == Kind.Car && flow != null && flow.PlayerCar != null && flow.PlayerCar.gameObject == gameObject;
            Restore(0f);
        }

        void OnEnable() { if (profile != null) Restore(0f); }   // a pooled traffic or parked car comes back whole

        void OnDestroy() { if (driver != null) driver.PostProcess -= Filter; }

        /// <summary>Full health, Healthy, paint and lamps back, and <paramref name="shieldSeconds"/> of invulnerability.</summary>
        public void Restore(float shieldSeconds)
        {
            if (profile == null) return;
            Max = Type == Kind.Traffic ? profile.TrafficHealth : Type == Kind.Parked ? profile.ParkedHealth : profile.CarHealth;
            Health = Max;
            MaxCrashDv = 0f;
            shieldUntil = Time.time + shieldSeconds;
            if (carDamage != null) carDamage.SmokeFloor01 = 0f;
            if (lamps != null) lamps.Dead = false;
            CombatFxPool.ReleaseEverywhere(transform);   // T6 follow-up: no wreck smoke or fire left riding on a restored car
            Burn(false);
            bool changed = Condition != State.Healthy;
            Condition = State.Healthy;
            if (changed) Changed?.Invoke(this, State.Healthy);
        }

        /// <summary>A weapon hit: <see cref="VehicleDurabilityProfile.WeaponHitDamage"/> on traffic and parked cars, T6:
        /// <see cref="VehicleDurabilityProfile.PlayerWeaponHitDamage"/> on the player, <see cref="VehicleDurabilityProfile.CarWeaponHitDamage"/>
        /// on other drivable cars. True on the hit that destroyed the car.</summary>
        public bool TakeHit(Vector3 at) => profile != null && Damage(WeaponDamage(profile, Type, IsPlayer), at, "weapon hit");

        /// <summary>T6: one weapon hit's damage on a car of this kind.</summary>
        public static float WeaponDamage(VehicleDurabilityProfile p, Kind kind, bool player) =>
            kind != Kind.Car ? p.WeaponHitDamage : player ? p.PlayerWeaponHitDamage : p.CarWeaponHitDamage;

        void OnCollisionEnter(Collision c)
        {
            if (profile == null || rb == null || Condition == State.Destroyed) return;
            TakeCrash(c.impulse.magnitude / Mathf.Max(1f, rb.mass), c.contactCount > 0 ? c.GetContact(0).point : transform.position);
        }

        /// <summary>T5 (BUG-250): contacts within this long of a damaging one are the same crash (one collision raises a contact per collider).</summary>
        public const float CrashWindowSeconds = 0.25f;
        float crashAt = -99f, crashTaken;

        /// <summary>A collision with velocity change <paramref name="dv"/> (m/s), damaged by <see cref="CrashDamage"/>; within
        /// <see cref="CrashWindowSeconds"/> of a damaging contact only the part above what that crash already took counts (<paramref name="now"/>:
        /// the game time, tests pass their own). True when it destroyed the car.</summary>
        public bool TakeCrash(float dv, Vector3 at, float now = -1f)
        {
            if (profile == null) return false;
            LastCrashDv = dv;
            MaxCrashDv = Mathf.Max(MaxCrashDv, dv);
            float amount = CrashDamage(profile, dv, IsPlayer);
            if (amount <= 0f) return false;
            if (now < 0f) now = Time.time;
            if (now - crashAt <= CrashWindowSeconds)
            {
                float extra = amount - crashTaken;
                if (extra <= 0f) return false;
                crashTaken = amount;
                amount = extra;
            }
            else { crashAt = now; crashTaken = amount; }
            return Damage(amount, at, $"crash {dv:0.0} m/s");
        }

        /// <summary>T5: crash damage for a velocity change <paramref name="dv"/>: none up to <see cref="VehicleDurabilityProfile.CrashDamageDv"/>,
        /// then <see cref="VehicleDurabilityProfile.CrashDamagePerDv"/> per m/s above it, at most <see cref="VehicleDurabilityProfile.CrashDamageCap"/>,
        /// times <see cref="VehicleDurabilityProfile.PlayerCrashScale"/> for the player.</summary>
        public static float CrashDamage(VehicleDurabilityProfile p, float dv, bool player)
        {
            if (p == null || dv <= p.CrashDamageDv) return 0f;
            float d = Mathf.Min(p.CrashDamageCap, (dv - p.CrashDamageDv) * p.CrashDamagePerDv);
            return player ? d * p.PlayerCrashScale : d;
        }

        bool Damage(float amount, Vector3 at, string why)
        {
            if (Condition == State.Destroyed || amount <= 0f || Shielded) return false;
            Health = Mathf.Max(0f, Health - amount);
            Damaged?.Invoke(this, amount, at);   // CB19-Q: the HUD's damage-direction arcs
            float f = Health01;
            var next = Health <= 0f ? State.Destroyed : f < profile.CriticalBelow ? State.Critical : f < profile.DamagedBelow ? State.Damaged : State.Healthy;
            if (VehicleEventLog.Enabled) VehicleEventLog.Event("health", name, at, $"{why}: -{amount:0} -> {Health:0}/{Max:0} ({next})");
            if (next == Condition) return false;
            Condition = next;
            Enter(next, at);
            Changed?.Invoke(this, next);
            return next == State.Destroyed;
        }

        void Enter(State s, Vector3 at)
        {
            if (carDamage != null) carDamage.SmokeFloor01 = s == State.Damaged ? 0.65f : s == State.Critical ? 0.85f : s == State.Destroyed ? 1f : 0f;
            if (s != State.Destroyed) return;
            if (lamps != null) lamps.Dead = true;
            Burn(true);
            var fx = CombatFxPool.Active;
            if (fx != null) fx.Wreck(transform, at, PaintColour);   // flash, sparks, smoke that rides with the car until it is pooled; T5: debris in its paint
            if (traffic != null) { traffic.Wreck(); return; }   // panic-brakes out of its lane: no explosion, no lift
            if (parked != null) parked.Wake();
            if (rb == null || rb.isKinematic) return;
            // one bounded explosion: a hop (2.5 m/s lifts the centre about 0.32 m) and a flat twist, not a launch. The twist is about the
            // vertical only: with a roll part the car came down on one side and the landing spun it up to 1.9 rad/s (VehicleHealthTests)
            rb.AddForce(Vector3.up * profile.ExplosionDv, ForceMode.VelocityChange);
            rb.AddTorque(Vector3.up * profile.ExplosionSpin, ForceMode.VelocityChange);
            if (VehicleEventLog.Enabled) VehicleEventLog.Event("explosion", name, at, $"dv up {profile.ExplosionDv:0.00} m/s, dw {profile.ExplosionSpin:0.00} rad/s");
        }

        /// <summary>Destroyed: no throttle or steering, brakes and handbrake on; Critical: the engine gives <see cref="VehicleDurabilityProfile.CriticalPower"/>.</summary>
        void Filter(ref VehicleControls c, in DriverIntent intent, float dt)
        {
            if (Condition == State.Critical) c.TorqueScale = (c.TorqueScale > 0f ? c.TorqueScale : 1f) * profile.CriticalPower;
            else if (Condition == State.Destroyed)
            {
                c.Throttle = 0f; c.Steer = 0f; c.SteerIntent = 0f; c.ExtraThrust = 0f; c.WantsReverse = false; c.DriftRequest = false;
                c.Brake = 1f; c.Handbrake = 1f;
            }
        }

        /// <summary>
        /// Burnt paint: the paint slots only (M_Paint*, Traffic_Body*), which traffic and parked cars already draw with property blocks.
        /// Tinting every lit slot (glass, tyres, trim) took them off the SRP Batcher and the first destruction of a session hitched 389 ms
        /// building their new pipeline states. Every slot's own block is kept and put back on restore, so paint and liveries return exactly.
        /// </summary>
        void Burn(bool on)
        {
            if (on == burnt) return;
            if (rends == null) rends = GetComponentsInChildren<Renderer>(true);
            if (on)
            {
                if (saved == null) saved = new MaterialPropertyBlock[rends.Length][];
                tint ??= new MaterialPropertyBlock();
                bool paintRead = false;
                for (int r = 0; r < rends.Length; r++)
                {
                    var rend = rends[r];
                    if (rend == null) continue;
                    var mats = rend.sharedMaterials;
                    if (saved[r] == null || saved[r].Length != mats.Length) saved[r] = new MaterialPropertyBlock[mats.Length];
                    for (int i = 0; i < mats.Length; i++)
                    {
                        var m = mats[i];
                        if (m == null || !m.HasProperty(BaseColorId) || !(m.name.StartsWith("M_Paint") || m.name.StartsWith("Traffic_Body") || m.name.Contains("Paint"))) { saved[r][i] = null; continue; }
                        saved[r][i] ??= new MaterialPropertyBlock();
                        rend.GetPropertyBlock(saved[r][i], i);
                        if (!paintRead)   // T5: traffic and parked cars paint by property block, drivable cars by a painted material copy
                        {
                            paintRead = true;
                            PaintColour = saved[r][i].HasColor(BaseColorId) ? saved[r][i].GetColor(BaseColorId) : m.GetColor(BaseColorId);
                        }
                        rend.GetPropertyBlock(tint, i);
                        tint.SetColor(BaseColorId, profile.BurntTint);
                        rend.SetPropertyBlock(tint, i);
                    }
                }
            }
            else if (saved != null)
            {
                for (int r = 0; r < rends.Length; r++)
                {
                    if (rends[r] == null || saved[r] == null) continue;
                    for (int i = 0; i < saved[r].Length; i++)
                        if (saved[r][i] != null) rends[r].SetPropertyBlock(saved[r][i].isEmpty ? null : saved[r][i], i);
                }
            }
            burnt = on;
        }
    }
}
