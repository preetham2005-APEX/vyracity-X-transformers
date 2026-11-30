using NUnit.Framework;
using UnityEngine;
using VeyraCity.AI;
using VeyraCity.World;

namespace VeyraCity.Tests
{
    /// <summary>
    /// T4 (BUG-183): on every widened road where <see cref="ParkedCars"/> parks, a parked car stands outside the edge line at every
    /// station, on the real road data with the derived widths: its slot is 0.95 m inside the kerb (a 1.9 m car), and the edge line is the
    /// one RoadRenderBuilder paints (just outside the outer travel lane, 0.15 m wide; 0.35 m inside the kerb where the lane leaves less
    /// than 1 m). The street-life run measures the cars it meets; this covers the whole city.
    /// </summary>
    public class ParkedCarsEdgeLineTests
    {
        [Test]
        public void EveryWidenedParkingStreet_ParksOutsideTheEdgeLine()
        {
            WorldData.EnsureLoaded();
            int roads = 0, stations = 0, inside = 0; float worst = 0f; string worstAt = "";
            foreach (var road in WorldData.Roads)
            {
                // the roads ParkedCars parks on (its class, closed-road, width and room rules)
                if (!ParkedCars.ParkingClasses.Contains(road.Data.cls) || road.Path.Closed || road.Data.width < 7f) continue;
                int lanes = Mathf.Max(1, road.Data.lanes);
                if (road.HalfWidth - 1.9f < lanes * Mathf.Min(3.4f, road.Data.width / (2f * lanes))) continue;
                if (!road.Widened || road.Divided) continue;
                roads++;
                float travel = lanes * road.LaneWidth;
                for (float s = 22f; s < road.Path.Length - 22f; s += 2f)
                {
                    if (road.StructureAt(road.Path.SegmentAt(s)) != StructureKind.None) continue;   // no parking on structures
                    float hw = road.HalfWidthAt(s);
                    float edge = (hw - travel >= 1f ? travel + 0.1f : hw - 0.35f) + 0.075f;
                    float margin = hw - 1.9f - edge;
                    stations++;
                    if (margin < -1e-4f) { inside++; if (margin < worst) { worst = margin; worstAt = $"{road.Data.id} s {s:0}"; } }
                }
            }
            Debug.Log($"[T4] parked cars vs the edge line: {roads} widened parking roads, {stations} stations, {inside} inside the line (worst {worst:0.00} m {worstAt})");
            Assert.Greater(roads, 0, "the derived widths are loaded");
            Assert.AreEqual(0, inside, $"a parked car's inner side crosses the edge line (worst {worst:0.00} m at {worstAt})");
        }
    }
}
