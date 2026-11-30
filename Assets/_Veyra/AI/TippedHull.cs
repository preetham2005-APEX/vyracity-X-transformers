using UnityEngine;
using VeyraCity.Core;

namespace VeyraCity.AI
{
    /// <summary>
    /// T1 (session 2B): a traffic or parked car knocked onto its side or roof rests on the road instead of sinking into it. The imported
    /// models only collide with a chassis box from 0.22 m above their ground and a body hull above the wheel zone, so on its roof or side
    /// the lower body and the wheels had nothing under them (up to 0.35 m sunk, CarTipTests). This box around the whole first LOD is built
    /// once with the car, stays disabled while the car is upright (the wheels carry it then) and is enabled while its up axis is below
    /// <see cref="TipUp"/>. No component is added at run time after the car is created.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TippedHull : MonoBehaviour
    {
        /// <summary>The car's up axis below this (world up.y) counts as tipped over.</summary>
        public const float TipUp = 0.5f;
        BoxCollider box;

        public bool Enabled => box != null && box.enabled;

        void Awake() => Build();

        /// <summary>The box around the first LOD's renderers (in the car's space), on a child on the Vehicle layer, disabled.</summary>
        public void Build()
        {
            if (box != null) return;
            var renderers = GetComponentsInChildren<Renderer>(true);
            var lod = GetComponentInChildren<LODGroup>();
            if (lod != null && lod.GetLODs().Length > 0 && lod.GetLODs()[0].renderers.Length > 0) renderers = lod.GetLODs()[0].renderers;
            bool any = false;
            var b = new Bounds();
            foreach (var r in renderers)
            {
                if (r == null || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                var rb = r.localBounds;   // in the renderer's own space
                for (int i = 0; i < 8; i++)
                {
                    var corner = rb.center + Vector3.Scale(rb.extents, new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                    var p = transform.InverseTransformPoint(r.transform.TransformPoint(corner));
                    if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p);
                }
            }
            if (!any) b = new Bounds(new Vector3(0f, 0.75f, 0f), new Vector3(1.8f, 1.5f, 4.4f));
            var go = new GameObject("TippedHull") { layer = VeyraLayers.Vehicle };
            go.transform.SetParent(transform, false);
            box = go.AddComponent<BoxCollider>();
            box.center = b.center;
            box.size = b.size;
            box.enabled = false;
        }

        void FixedUpdate() => Tick();

        /// <summary>Enables the box while the car is tipped over (public so a script-simulated test can drive it).</summary>
        public void Tick()
        {
            if (box == null) Build();
            bool tipped = transform.up.y < TipUp;
            if (box.enabled != tipped) box.enabled = tipped;
        }
    }
}
