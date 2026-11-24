using System.Runtime.CompilerServices;
using UnityEngine;
using VeyraCity.VehiclePhysics;
using VeyraCity.World;

namespace VeyraCity.Racing
{
    /// <summary>
    /// Where and how a car is put back on the road (P4): one helper for the stuck recovery, the reset key, race respawns and race
    /// grids, so a placed car stands at its suspension's rest height on the ground (no guessed +0.4 / +0.5 m drop) with zero
    /// velocity, in the right-hand lane of the nearest at-grade road, facing along it.
    /// </summary>
    public static class VehiclePlacement
    {
        /// <summary>Clearance above the exact rest height, m: the wheels never start inside the road.</summary>
        public const float Margin = 0.02f;

        /// <summary>The origin position of <paramref name="car"/> standing on the ground at <paramref name="ground"/> (x, z; y is the fallback when no collider is found).</summary>
        public static Vector3 StandingOn(VehicleController car, Vector3 ground)
        {
            float y = WorldData.GroundHeight(ground + Vector3.up * 3f, ground.y);
            return new Vector3(ground.x, y + car.RestHeight + Margin, ground.z);
        }

        /// <summary>Puts the car on the ground at <paramref name="ground"/> facing <paramref name="rotation"/>, at rest. The caller of this method is what the event log records as the teleport's cause.</summary>
        public static void Place(VehicleController car, Vector3 ground, Quaternion rotation, [CallerMemberName] string caller = "", [CallerFilePath] string callerFile = "")
        {
            car.ResetTo(StandingOn(car, ground), rotation, caller, callerFile);
            Physics.SyncTransforms();
        }

        /// <summary>
        /// The nearest at-grade road to <paramref name="from"/> (never a bridge, tunnel or elevated section), the point of lane 0 of the
        /// direction the car is facing, and the road's heading there.
        /// </summary>
        public static bool TryNearestLane(VehicleController car, Vector3 from, float search, out Vector3 ground, out Quaternion rotation, out string roadId, out float s)
        {
            ground = from; rotation = car.transform.rotation; roadId = null; s = 0f;
            if (!WorldData.NearestRoad(from, search, out var hit)) return false;
            var road = WorldData.Roads[hit.Road];
            int seg = AtGradeSegment(road, hit.Segment);
            if (seg < 0) return false;
            var pts = road.Path.Points;
            int next = Mathf.Min(seg + 1, pts.Length - 1), prev = Mathf.Max(0, next - 1);
            var tangent = pts[next] - pts[prev];
            tangent.y = 0f;
            if (tangent.sqrMagnitude < 1e-4f) tangent = Vector3.forward;
            tangent.Normalize();
            if (Vector3.Dot(tangent, car.transform.forward) < 0f) tangent = -tangent;   // keep the car's rough heading
            var right = new Vector3(tangent.z, 0f, -tangent.x);
            ground = pts[seg] + right * road.LaneOffset(0);
            rotation = Quaternion.LookRotation(tangent, Vector3.up);
            roadId = road.Data.id;
            s = road.Path.S[seg];
            return true;
        }

        /// <summary>The nearest point index (searching both ways from <paramref name="from"/>) that is not a bridge, tunnel or elevated section, or -1 when the whole road is a structure.</summary>
        static int AtGradeSegment(RoadPath road, int from)
        {
            int n = road.Path.Points.Length;
            for (int k = 0; k < n; k++)
            {
                int a = from - k, b = from + k;
                if (a >= 0 && a < n && road.StructureAt(a) == StructureKind.None) return a;
                if (b >= 0 && b < n && road.StructureAt(b) == StructureKind.None) return b;
            }
            return -1;
        }
    }
}
