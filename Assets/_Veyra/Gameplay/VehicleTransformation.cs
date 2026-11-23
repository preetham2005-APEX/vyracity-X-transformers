using System;
using UnityEngine;
using VeyraCity.VehiclePhysics;

namespace VeyraCity.Gameplay
{
    /// <summary>
    /// Switches a vehicle between its normal and its assault form while it drives: the roof turret rises and unfolds
    /// (<see cref="CombatTurretRig"/>) and the stance drops lower and stiffer through
    /// <see cref="VehicleController.SetSuspensionTrim"/>, eased over the same time so the body never jolts.
    /// States Normal → Deploying → Assault → Retracting → Normal; a toggle half-way reverses from where it is.
    /// Raises <see cref="FormChanged"/> for audio, FX and UI. The tuning comes from a <see cref="CombatFormProfile"/>.
    /// Allocation-free after <see cref="Bind"/>.
    /// </summary>
    public sealed class VehicleTransformation : MonoBehaviour
    {
        public enum Form { Normal, Deploying, Assault, Retracting }

        VehicleController vehicle;
        CombatFormProfile profile;
        CombatTurretRig turret;
        bool ownsProfile, ownsTurret;

        public Form State { get; private set; } = Form.Normal;
        /// <summary>Transformation progress: 0 = normal form, 1 = assault form.</summary>
        public float Deploy01 { get; private set; }
        public bool IsAssault => State == Form.Assault;
        public CombatFormProfile Profile => profile;
        public CombatTurretRig Turret => turret;
        /// <summary>When true, nothing advances on its own; the owner (a test, a harness) calls <see cref="Tick"/>.</summary>
        public bool ManualTick { get; set; }
        /// <summary>Raised on every state change (audio cues, FX, HUD).</summary>
        public event Action<VehicleTransformation, Form> FormChanged;

        /// <summary>Binds to a vehicle. Without a profile the code defaults are used; without a turret the placeholder
        /// is built on the roof. Binding again keeps the existing turret.</summary>
        public void Bind(VehicleController v, CombatFormProfile p, CombatTurretRig existingTurret = null)
        {
            vehicle = v;
            if (p != null) profile = p;
            else if (profile == null) { profile = ScriptableObject.CreateInstance<CombatFormProfile>(); ownsProfile = true; }
            if (existingTurret != null) turret = existingTurret;
            else if (turret == null && v != null)
            {
                Vector3 d = v.Definition != null ? v.Definition.Chassis.Dimensions : new Vector3(1.9f, 1.3f, 4.5f);
                var mount = new Vector3(0f, d.y - profile.MountBelowRoof, d.z * profile.MountAlongBody);
                turret = CombatTurretRig.Build(v.transform, mount, Mathf.Clamp(d.x / 1.9f, 0.8f, 1.3f), profile.TurretRise, profile.FoldedPitchDeg);
                ownsTurret = true;
            }
            State = Form.Normal;
            Deploy01 = 0f;
            if (turret != null) turret.Pose(0f);
        }

        /// <summary>Starts the transformation toward the other form (or reverses one that is under way).</summary>
        public void Toggle()
        {
            if (profile == null) return;
            if (State == Form.Normal || State == Form.Retracting) Begin(Form.Deploying);
            else Begin(Form.Retracting);
        }

        void Begin(Form next)
        {
            bool deploying = next == Form.Deploying;
            float remaining = deploying ? profile.DeploySeconds * (1f - Deploy01) : profile.RetractSeconds * Deploy01;
            if (vehicle != null)
            {
                if (deploying) vehicle.SetSuspensionTrim(profile.RideHeightOffset, profile.SpringScale, profile.DamperScale, remaining);
                else vehicle.SetSuspensionTrim(0f, 1f, 1f, remaining);
            }
            SetState(next);
        }

        void SetState(Form next)
        {
            if (State == next) return;
            State = next;
            FormChanged?.Invoke(this, next);
        }

        void Update()
        {
            if (!ManualTick) Tick(Time.deltaTime);
        }

        /// <summary>Advances the transformation by dt seconds (0 while the game is paused).</summary>
        public void Tick(float dt)
        {
            if (profile == null || dt <= 0f) return;
            if (State == Form.Deploying)
            {
                Deploy01 = Mathf.Min(1f, Deploy01 + dt / Mathf.Max(0.05f, profile.DeploySeconds));
                if (Deploy01 >= 1f) SetState(Form.Assault);
            }
            else if (State == Form.Retracting)
            {
                Deploy01 = Mathf.Max(0f, Deploy01 - dt / Mathf.Max(0.05f, profile.RetractSeconds));
                if (Deploy01 <= 0f) SetState(Form.Normal);
            }
            else return;
            if (turret != null) turret.Pose(Deploy01);
        }

        void OnDestroy()
        {
            if (ownsTurret && turret != null) Kill(turret.gameObject);
            if (ownsProfile && profile != null) Kill(profile);
        }

        static void Kill(UnityEngine.Object o)
        {
            if (Application.isPlaying) Destroy(o);
            else DestroyImmediate(o);
        }
    }
}
