using System.Collections.Generic;
using UnityEngine;
using VeyraCity.Core;

namespace VeyraCity.AI
{
    /// <summary>
    /// T1 (BUG-191): the height a kinematic traffic car stands at: the world surface under its lane point. The probe's window is set by
    /// the road (the reference height: lane polyline or junction curve) and the last height found, never by the car's own drift; the car's
    /// own road's drive surface (DS_&lt;road&gt;_*) wins over anything else in the window, then the hit nearest the expected height, so an
    /// overpass deck above or a road below is never taken. The car follows its surface's height exactly from step to step (a grade moves
    /// it a few centimetres); a bigger change between two steps is another surface, which it approaches at <see cref="MaxRate"/> m/s, so
    /// nothing pops. Its height is absolute: the road data's own steps (a polyline jumping 2.4 m at a bridge abutment, A1 s 1634, where
    /// the drive surface is smooth) never move it; the reference only places the window. It snaps after <see cref="Reset"/>. It
    /// replaces ProbeGround, which added 70 % of the whole surface offset again every 0.3 s, so far cars climbed into the air (or
    /// sank) until its ray lost the road.
    /// </summary>
    public sealed class GroundFollower
    {
        /// <summary>Window above / below the expected height (m), and above it while the follower has no height yet (a spawn on an eased ramp).</summary>
        public const float Above = 3f, Below = 4f, AboveAtStart = 10f;
        /// <summary>Fastest change (m/s) of the offset from the reference height.</summary>
        public const float MaxRate = 2f;
        /// <summary>Largest change (m) of the surface under the car between two steps still taken as the same surface.</summary>
        public const float MaxStep = 0.25f;
        /// <summary>The car's origin (its wheels' ground) stands this far above the surface, as the old placement did.</summary>
        public const float Lift = 0.02f;

        static readonly RaycastHit[] hits = new RaycastHit[12];
        static readonly Dictionary<Collider, string> roadOf = new Dictionary<Collider, string>();
        float height, lastTarget, lastReference;
        bool valid;

        /// <summary>Height of the car's surface above the reference (m).</summary>
        public float Offset => height - lastReference;
        public bool Valid => valid;
        /// <summary>The collider the last probe stood the car on (QA: -veyraTrafficHeightTest); null when it found none.</summary>
        public Collider Last { get; private set; }
        /// <summary>The next probe snaps to the surface (a new lane, a car taken back from physics).</summary>
        public void Reset() => valid = false;

        /// <summary>
        /// Origin height for a car standing at <paramref name="at"/> (x, z) on a road whose reference height there is
        /// <paramref name="referenceY"/>; <paramref name="roadId"/> / <paramref name="otherRoadId"/> name the drive surfaces it may stand on.
        /// </summary>
        public float Height(Vector3 at, float referenceY, float dt, string roadId, string otherRoadId = null, int mask = VeyraLayers.WorldMask)
        {
            float expected = valid ? height : referenceY;
            float top = Mathf.Max(expected, referenceY) + (valid ? Above : AboveAtStart), bottom = Mathf.Min(expected, referenceY) - Below;
            int n = Physics.RaycastNonAlloc(new Vector3(at.x, top, at.z), Vector3.down, hits, top - bottom, mask, QueryTriggerInteraction.Ignore);
            float bestOwn = float.MaxValue, bestAny = float.MaxValue, own = float.NaN, any = float.NaN;
            Collider ownC = null, anyC = null;
            for (int i = 0; i < n; i++)
            {
                float y = hits[i].point.y, d = Mathf.Abs(y - expected);
                if (d < bestAny) { bestAny = d; any = y; anyC = hits[i].collider; }
                string r = RoadOf(hits[i].collider);
                if (r != null && d < bestOwn && (r == roadId || r == otherRoadId)) { bestOwn = d; own = y; ownC = hits[i].collider; }
            }
            float target = !float.IsNaN(own) ? own : any;
            Last = !float.IsNaN(own) ? ownC : anyC;
            if (!float.IsNaN(target))
            {
                if (!valid) height = target;
                else
                {
                    float step = target - lastTarget;
                    if (Mathf.Abs(step) <= MaxStep) height += step;   // the same surface: follow it exactly
                    height = Mathf.MoveTowards(height, target, MaxRate * Mathf.Max(0f, dt));
                }
                lastTarget = target;
                valid = true;
            }
            else if (valid) height += referenceY - lastReference;   // nothing under the car (between two surfaces): keep to the road's line
            else height = referenceY;                               // nothing found yet: the road's line
            lastReference = referenceY;
            return height + Lift;
        }

        /// <summary>The road id of a drive-surface collider ("DS_&lt;road&gt;_&lt;chunk&gt;"), else null; cached per collider (names allocate).</summary>
        static string RoadOf(Collider c)
        {
            if (roadOf.TryGetValue(c, out var id)) return id;
            string n = c.name;
            int us = n.LastIndexOf('_');
            id = n.StartsWith("DS_") && us > 3 ? n.Substring(3, us - 3) : null;
            if (roadOf.Count > 20000) roadOf.Clear();   // streamed cells bring new instances: keep the cache bounded
            roadOf[c] = id;
            return id;
        }
    }
}
