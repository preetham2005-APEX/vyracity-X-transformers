using UnityEngine;
using UnityEngine.Rendering;
using VeyraCity.AI;
using VeyraCity.World;

namespace VeyraCity.Gameplay
{
    /// <summary>
    /// The assault form's roof turret (placeholder art until the turret model card): a base ring, a yaw head, a pitch
    /// cradle with twin barrels, and a muzzle point for the weapon. Built once from procedural meshes and library
    /// materials, with no colliders: the turret is visual only, so the vehicle's physics never changes shape.
    /// <see cref="Pose"/> places it for a deploy progress and the current aim, allocation-free. CB16: each barrel recoils on
    /// its own shot (<see cref="Kick"/>), the head kicks up a little, and a barrel glows as it heats (an additive sleeve on the
    /// library's FX material, coloured by a property block: no keyword changes), all advanced by <see cref="Animate"/>.
    /// </summary>
    public sealed class CombatTurretRig : MonoBehaviour
    {
        /// <summary>CB16: how far a barrel slides back on its shot (m), how fast, and how fast it returns (s).</summary>
        public const float RecoilMetres = 0.07f, RecoilBackSeconds = 0.03f, RecoilReturnSeconds = 0.09f;
        const float KickDeg = 1.5f, KickSeconds = 0.12f, HeatPerShot = 0.12f, HeatCoolPerSecond = 0.2f, MuzzleZ = 0.92f, TubeStartZ = 0.08f;
        static readonly Color HeatColour = new Color(4f, 1.1f, 0.25f, 1f);   // HDR, additive: at full heat
        static readonly float[] BarrelX = { -0.10f, 0.10f };
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        Transform yaw, pitch, muzzle;
        readonly Transform[] barrels = new Transform[2];
        readonly Renderer[] heatGlow = new Renderer[2];
        readonly float[] recoilAge = { 99f, 99f }, heat = new float[2];
        MaterialPropertyBlock heatBlock;
        Vector3 mountLocal, basePos;
        float rise, foldedPitch, aimYaw, aimPitch, deploy, scale = 1f, kickAge = 99f;
        VehicleBodyLean lean;

        public Transform Yaw => yaw;
        public Transform Pitch => pitch;
        /// <summary>Where shots leave the barrels (forward = firing direction).</summary>
        public Transform Muzzle => muzzle;
        /// <summary>The roof point the turret stands on when deployed (CB 4.3: where the deploy flash plays).</summary>
        public Vector3 MountWorld => transform.parent != null ? transform.parent.TransformPoint(mountLocal) : transform.position;
        /// <summary>CB16: barrel 0 (left) or 1 (right).</summary>
        public Transform Barrel(int i) => barrels[i & 1];
        /// <summary>CB16: where a shot from barrel <paramref name="i"/> leaves: its tip at rest (the shot leaves before the recoil shows).</summary>
        public Vector3 MuzzlePoint(int i) => pitch.TransformPoint(new Vector3(BarrelX[i & 1], 0f, MuzzleZ));
        /// <summary>CB16: how far barrel <paramref name="i"/> is pushed back now, m.</summary>
        public float RecoilNow(int i) => RecoilOffset(recoilAge[i & 1]);
        /// <summary>CB16: barrel <paramref name="i"/>'s heat, 0..1.</summary>
        public float Heat(int i) => heat[i & 1];
        public bool Glowing(int i) => heatGlow[i & 1] != null && heatGlow[i & 1].enabled;

        public static CombatTurretRig Build(Transform vehicle, Vector3 mountLocal, float scale, float rise, float foldedPitchDeg)
        {
            var root = new GameObject("CombatTurret");
            root.transform.SetParent(vehicle, false);
            root.transform.localPosition = mountLocal;
            root.transform.localScale = Vector3.one * scale;
            var rig = root.AddComponent<CombatTurretRig>();
            rig.mountLocal = mountLocal;
            rig.scale = Mathf.Max(0.01f, scale);
            rig.rise = rise;
            rig.foldedPitch = foldedPitchDeg;

            var mats = Materials();
            var mb = new ProcMeshBuilder(2);   // slot 0 dark housing, slot 1 bare metal
            mb.Cylinder(Matrix4x4.identity, 0, new Vector3(0f, 0.05f, 0f), 0.34f, 0.10f, 24);
            Part(root.transform, "Base", mb.ToMesh("CombatTurret_Base"), mats);

            rig.yaw = Pivot("Yaw", root.transform, new Vector3(0f, 0.10f, 0f));
            mb.Clear();
            mb.Box(Matrix4x4.identity, 0, new Vector3(0f, 0.11f, 0.02f), new Vector3(0.46f, 0.22f, 0.58f));
            mb.Box(Matrix4x4.identity, 1, new Vector3(0f, 0.235f, -0.08f), new Vector3(0.30f, 0.03f, 0.30f));
            Part(rig.yaw, "Head", mb.ToMesh("CombatTurret_Head"), mats);

            rig.pitch = Pivot("Pitch", rig.yaw, new Vector3(0f, 0.13f, 0.20f));
            mb.Clear();
            mb.Box(Matrix4x4.identity, 0, new Vector3(0f, 0f, 0.10f), new Vector3(0.34f, 0.16f, 0.30f));
            Part(rig.pitch, "Cradle", mb.ToMesh("CombatTurret_Cradle"), mats);
            // CB16: each barrel on its own transform, so it can recoil alone
            var alongZ = Matrix4x4.Rotate(Quaternion.Euler(90f, 0f, 0f));   // the builder's cylinders run along Y
            mb.Clear();
            mb.Cylinder(alongZ, 1, new Vector3(0f, 0.48f, 0f), 0.045f, 0.80f, 16);   // barrel, z 0.08 .. 0.88
            mb.Cylinder(alongZ, 0, new Vector3(0f, 0.86f, 0f), 0.062f, 0.06f, 16);   // muzzle collar
            var barrelMesh = mb.ToMesh("CombatTurret_Barrel");
            var sleeve = new ProcMeshBuilder(1);
            sleeve.Cylinder(alongZ, 0, new Vector3(0f, 0.69f, 0f), 0.049f, 0.30f, 16);   // heat sleeve over the front of the barrel, z 0.54 .. 0.84
            var sleeveMesh = sleeve.ToMesh("CombatTurret_HeatSleeve");
            Material additive = null;
            if (VeyraMaterialLibrary.Active != null) VeyraMaterialLibrary.Active.TryGet(VeyraMat.FxUnlitAdditive, out additive);
            rig.heatBlock = new MaterialPropertyBlock();
            for (int i = 0; i < 2; i++)
            {
                rig.barrels[i] = Pivot(i == 0 ? "Barrel_L" : "Barrel_R", rig.pitch, new Vector3(BarrelX[i], 0f, 0f));
                Part(rig.barrels[i], "Tube", barrelMesh, mats);
                var glow = new GameObject("Heat");
                glow.transform.SetParent(rig.barrels[i], false);
                glow.AddComponent<MeshFilter>().sharedMesh = sleeveMesh;
                var r = glow.AddComponent<MeshRenderer>();
                r.sharedMaterial = additive;
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                r.enabled = false;   // cold
                rig.heatGlow[i] = r;
            }
            rig.muzzle = Pivot("Muzzle", rig.pitch, new Vector3(0f, 0f, MuzzleZ));

            rig.Pose(0f);
            return rig;
        }

        static Material[] Materials()
        {
            var lib = VeyraMaterialLibrary.Active;
            Material housing = null, metal = null;
            if (lib != null)
            {
                lib.TryGet(VeyraMat.PlasticDark, out housing);
                lib.TryGet(VeyraMat.MetalGalvanized, out metal);
            }
            return new[] { housing, metal };
        }

        static Transform Pivot(string name, Transform parent, Vector3 local)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = local;
            return t;
        }

        static void Part(Transform parent, string name, Mesh mesh, Material[] mats)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterials = mats;
            r.shadowCastingMode = ShadowCastingMode.On;
        }

        /// <summary>C3: the line barrel <paramref name="barrel"/> sweeps and fires along at this yaw and pitch (relative to the car, deployed,
        /// at rest), from where its tube starts on the cradle. The hull check: no part of it may pass through the car's own body.</summary>
        public Ray BarrelRay(float yawDeg, float pitchDeg, int barrel)
        {
            Quaternion y = Quaternion.Euler(0f, yawDeg, 0f), p = Quaternion.Euler(pitchDeg, 0f, 0f);
            Vector3 local = yaw.localPosition + y * (pitch.localPosition + p * new Vector3(BarrelX[barrel & 1], 0f, TubeStartZ));
            return new Ray(transform.TransformPoint(local), transform.TransformDirection(y * p * Vector3.forward));
        }

        /// <summary>Where the barrels point once deployed: yaw and pitch in degrees, relative to the vehicle.</summary>
        public void SetAim(float yawDeg, float pitchDeg)
        {
            aimYaw = yawDeg;
            aimPitch = pitchDeg;
        }

        /// <summary>
        /// Places the turret for a deploy progress (0 = stowed and hidden, 1 = deployed): it rises out of the roof in
        /// the first 60 %, and the barrels unfold from pointing up to the aim in the last 60 %.
        /// </summary>
        public void Pose(float deploy01)
        {
            float t = Mathf.Clamp01(deploy01);
            deploy = t;
            bool show = t > 0.001f;
            if (gameObject.activeSelf != show) gameObject.SetActive(show);
            if (!show) return;
            float up = Smooth(t / 0.6f);
            float unfold = Smooth((t - 0.4f) / 0.6f);
            basePos = mountLocal + Vector3.up * (-rise * (1f - up));
            ApplyLean();
            yaw.localRotation = Quaternion.Euler(0f, aimYaw * unfold, 0f);
            float kick = kickAge < KickSeconds ? KickDeg * (1f - kickAge / KickSeconds) : 0f;   // CB16: the head kicks up on a shot
            pitch.localRotation = Quaternion.Euler(Mathf.Lerp(foldedPitch, aimPitch, unfold) - kick, 0f, 0f);
            for (int i = 0; i < 2; i++)
                if (barrels[i] != null) barrels[i].localPosition = new Vector3(BarrelX[i], 0f, -RecoilOffset(recoilAge[i]) / scale);
        }

        /// <summary>CB16: barrel <paramref name="barrel"/> just fired: it recoils, the head kicks, the barrel heats.</summary>
        public void Kick(int barrel)
        {
            barrel &= 1;
            recoilAge[barrel] = 0f;
            kickAge = 0f;
            heat[barrel] = Mathf.Min(1f, heat[barrel] + HeatPerShot);
        }

        /// <summary>CB16: one frame of recoil, kick and heat (called after the frame's shot, so the recoil shows on the shot's frame).</summary>
        public void Animate(float dt)
        {
            for (int i = 0; i < 2; i++)
            {
                recoilAge[i] += dt;
                heat[i] = Mathf.Max(0f, heat[i] - HeatCoolPerSecond * dt);
            }
            kickAge += dt;
            if (!gameObject.activeSelf) return;
            Pose(deploy);
            for (int i = 0; i < 2; i++)
            {
                var r = heatGlow[i];
                if (r == null) continue;
                float h = heat[i] * heat[i];
                bool on = h > 1e-3f;
                if (r.enabled != on) r.enabled = on;
                if (!on) continue;
                heatBlock.SetColor(BaseColor, HeatColour * h);
                r.SetPropertyBlock(heatBlock);
            }
        }

        /// <summary>CB16: how far a barrel is pushed back <paramref name="t"/> s after its shot, m: back in 0.03 s, home 0.09 s later.</summary>
        public static float RecoilOffset(float t)
        {
            if (t < 0f) return 0f;
            if (t < RecoilBackSeconds) return RecoilMetres * t / RecoilBackSeconds;
            float u = (t - RecoilBackSeconds) / RecoilReturnSeconds;
            return u >= 1f ? 0f : RecoilMetres * (1f - Smooth(u));
        }

        // after the body's lean (VehicleBodyLean runs at execution order -10)
        void LateUpdate() => ApplyLean();

        /// <summary>
        /// CB15: the turret is seated on the roof, so it leans with the body: the body lean's rotation about its pivot (both in the car's
        /// local space), applied to the turret's own pose. Without it the body rolled 4 degrees in a corner and the turret stayed upright,
        /// floating off one side of the roof and sinking into the other.
        /// </summary>
        void ApplyLean()
        {
            if (lean == null && transform.parent != null) lean = transform.parent.GetComponent<VehicleBodyLean>();
            Quaternion q = lean != null ? lean.Lean : Quaternion.identity;
            Vector3 pivot = lean != null ? lean.Pivot : basePos;
            transform.localRotation = q;
            transform.localPosition = pivot + q * (basePos - pivot);
        }

        static float Smooth(float u)
        {
            u = Mathf.Clamp01(u);
            return u * u * (3f - 2f * u);
        }
    }
}
