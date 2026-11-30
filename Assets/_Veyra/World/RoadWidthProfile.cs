using System;
using UnityEngine;

namespace VeyraCity.World
{
    /// <summary>
    /// RD3 (BUG-183): the road widths the user approved on 2026-11-30 (RD2), versioned. roads.json stays the design authority;
    /// <c>RoadWidthDeriver</c> (Editor) turns this profile, the road structures and the RD1 corridor audit into
    /// <c>Data/Derived/road_widths.json</c> (per road: the new width and the stretches that keep today's width), which
    /// <see cref="WorldData"/> applies at load. Lives in Resources/World so the player loads it like roads.json.
    /// </summary>
    [CreateAssetMenu(menuName = "Veyra/World/Road Width Profile")]
    public sealed class RoadWidthProfile : ScriptableObject
    {
        [Serializable]
        public struct ClassWidth
        {
            public string Class;
            public float Width;
        }

        [Tooltip("Bump on every change; road_widths.json records the version it was derived from")]
        public int Version = 1;
        [Tooltip("Approved carriageway width per class (m); classes not listed keep roads.json's width")]
        public ClassWidth[] Widths = Array.Empty<ClassWidth>();
        [Tooltip("Districts widened (pilot); empty = the whole city")]
        public string[] Districts = Array.Empty<string>();
        [Tooltip("Smoothstep taper (m) from a kept stretch to the new width, outside the kept stretch")]
        public float TaperM = 20f;
        [Tooltip("A widened stretch shorter than this between kept ones keeps today's width too (m)")]
        public float MinRunM = 60f;
        [Tooltip("Data/Derived/road_widths.json, written by Veyra/World/Derive Road Widths")]
        public TextAsset Derived;

        public const string ResourcePath = "World/RoadWidthProfile";

        public bool TryGetWidth(string cls, out float width)
        {
            foreach (var w in Widths) if (w.Class == cls) { width = w.Width; return true; }
            width = 0f;
            return false;
        }
    }

    /// <summary>JSON shape of Data/Derived/road_widths.json.</summary>
    [Serializable]
    public sealed class RoadWidthsFile
    {
        public int profileVersion;
        public string generated;
        public string[] districts;
        public float taperM;
        public RoadWidthJson[] roads;
    }

    /// <summary>One widened road: its new width and the [s0, s1] pairs (m along WorldData's path) that keep roads.json's width.</summary>
    [Serializable]
    public sealed class RoadWidthJson
    {
        public string id;
        public float width;
        public float[] keep;
    }
}
