using System;
using System.Collections.Generic;
using UnityEngine;

namespace VeyraCity.World
{
    /// <summary>
    /// W3: real light in the tunnels, pooled. The Editor (TunnelBuilder) bakes the fixture positions (every 12 m on both walls, under
    /// the arch) and a pool of point lights (disabled children: no runtime AddComponent). Four times a second, while the camera is in a
    /// tunnel's area, the lights move to the fixtures nearest the camera; elsewhere they are all off. The light strips along the
    /// ceiling are emissive (no light cost): the pool adds the light that falls on the road, the walls and the cars.
    /// </summary>
    public sealed class TunnelLights : MonoBehaviour
    {
        [Tooltip("Fixture positions (world), baked by TunnelBuilder")] public Vector3[] Fixtures = Array.Empty<Vector3>();
        [Tooltip("The pooled lights (children, disabled until used)")] public Light[] Pool = Array.Empty<Light>();
        [Tooltip("Each tunnel's bounds with a margin: the pool works only while the camera is inside one")] public Bounds[] Areas = Array.Empty<Bounds>();
        [Tooltip("Fixtures farther than this from the camera are never lit")] public float Reach = 70f;
        public int ActiveLights { get; private set; }

        float timer;
        readonly List<Vector2> near = new List<Vector2>(128);   // (squared distance, fixture index)

        void OnDisable() => Off(0);

        void Update()
        {
            timer -= Time.deltaTime;
            if (timer > 0f) return;
            timer = 0.25f;
            var cam = Camera.main;
            if (cam == null) { Off(0); return; }
            Vector3 c = cam.transform.position;
            bool inArea = false;
            foreach (var a in Areas) if (a.Contains(c)) { inArea = true; break; }
            if (!inArea) { Off(0); return; }
            near.Clear();
            float r2 = Reach * Reach;
            for (int i = 0; i < Fixtures.Length; i++)
            {
                float d = (Fixtures[i] - c).sqrMagnitude;
                if (d < r2) near.Add(new Vector2(d, i));
            }
            near.Sort((a, b) => a.x.CompareTo(b.x));
            int n = Mathf.Min(near.Count, Pool.Length);
            for (int k = 0; k < n; k++)
            {
                var l = Pool[k];
                if (l == null) continue;
                l.transform.position = Fixtures[(int)near[k].y];
                if (!l.enabled) l.enabled = true;
            }
            Off(n);
        }

        void Off(int from)
        {
            for (int k = from; k < Pool.Length; k++) if (Pool[k] != null && Pool[k].enabled) Pool[k].enabled = false;
            ActiveLights = Mathf.Min(from, Pool.Length);
        }
    }
}
