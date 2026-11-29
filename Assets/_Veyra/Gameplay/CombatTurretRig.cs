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
    /// <see cref="Pose"/> places it for a deploy progress and the current aim, allocation-free.
    /// </summary>
    public sealed class CombatTurretRig : MonoBehaviour
    {
        Transform yaw, pitch, muzzle;
        Vector3 mountLocal, basePos;
        float rise, foldedPitch, aimYaw, aimPitch;
        VehicleBodyLean lean;

        public Transform Yaw => yaw;
        public Transform Pitch => pitch;
        /// <summary>Where shots leave the barrels (forward = firing direction).</summary>
        public Transform Muzzle => muzzle;
        /// <summary>The roof point the turret stands on when deployed (CB 4.3: where the deploy flash plays).</summary>
        public Vector3 MountWorld => transform.parent != null ? transform.parent.TransformPoint(mountLocal) : transform.position;

        public static CombatTurretRig Build(Transform vehicle, Vector3 mountLocal, float scale, float rise, float foldedPitchDeg)
        {
            var root = new GameObject("CombatTurret");
            root.transform.SetParent(vehicle, false);
            root.transform.localPosition = mountLocal;
            root.transform.localScale = Vector3.one * scale;
            var rig = root.AddComponent<CombatTurretRig>();
            rig.mountLocal = mountLocal;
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
            var alongZ = Matrix4x4.Rotate(Quaternion.Euler(90f, 0f, 0f));   // the builder's cylinders run along Y
            mb.Box(Matrix4x4.identity, 0, new Vector3(0f, 0f, 0.10f), new Vector3(0.34f, 0.16f, 0.30f));
            for (int s = -1; s <= 1; s += 2)
            {
                mb.Cylinder(alongZ, 1, new Vector3(0.10f * s, 0.48f, 0f), 0.045f, 0.80f, 16);   // barrel, z 0.08 .. 0.88
                mb.Cylinder(alongZ, 0, new Vector3(0.10f * s, 0.86f, 0f), 0.062f, 0.06f, 16);   // muzzle collar
            }
            Part(rig.pitch, "Barrels", mb.ToMesh("CombatTurret_Barrels"), mats);
            rig.muzzle = Pivot("Muzzle", rig.pitch, new Vector3(0f, 0f, 0.92f));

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
            bool show = t > 0.001f;
            if (gameObject.activeSelf != show) gameObject.SetActive(show);
            if (!show) return;
            float up = Smooth(t / 0.6f);
            float unfold = Smooth((t - 0.4f) / 0.6f);
            basePos = mountLocal + Vector3.up * (-rise * (1f - up));
            ApplyLean();
            yaw.localRotation = Quaternion.Euler(0f, aimYaw * unfold, 0f);
            pitch.localRotation = Quaternion.Euler(Mathf.Lerp(foldedPitch, aimPitch, unfold), 0f, 0f);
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
