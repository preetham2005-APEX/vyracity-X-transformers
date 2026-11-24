using UnityEngine;
using VeyraCity.Core;

namespace VeyraCity.World
{
    /// <summary>
    /// P0: tells the vehicle event log where an event happened on the road network: road id, arc length, the grade ahead
    /// and the grade change across it (a crest is a falling grade: Δgrade below <see cref="CrestDgrade"/> over
    /// <see cref="Span"/> m either side). An airborne event at a CREST has a cause in the data; one elsewhere does not.
    /// </summary>
    static class VehicleEventContext
    {
        const float Span = 12f, CrestDgrade = -0.05f, MaxDistance = 30f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register() => VehicleEventLog.Where = Describe;

        static string Describe(Vector3 p)
        {
            if (!WorldData.NearestRoad(p, MaxDistance, out var h)) return "road=none";
            var path = h.RoadPath.Path;
            float y0 = path.PositionAt(h.S - Span).y, y1 = path.PositionAt(h.S).y, y2 = path.PositionAt(h.S + Span).y;
            float grade = (y2 - y1) / Span, dgrade = grade - (y1 - y0) / Span;
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "road={0} s={1:0} off={2:0.0}m grade={3:+0.0;-0.0}% dgrade={4:+0.0;-0.0}%{5}",
                h.RoadPath.Data.id, h.S, h.Distance, grade * 100f, dgrade * 100f, dgrade < CrestDgrade ? " CREST" : "");
        }
    }
}
