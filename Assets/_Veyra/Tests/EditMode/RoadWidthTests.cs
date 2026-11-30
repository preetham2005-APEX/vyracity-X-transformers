using NUnit.Framework;
using UnityEngine;
using VeyraCity.EditorTools;
using VeyraCity.World;

namespace VeyraCity.Tests
{
    /// <summary>RD3: derived road widths (WorldData's taper, the deriver's kept stretches) and the profile asset.</summary>
    public class RoadWidthTests
    {
        static RoadPath Road(float design)
        {
            var json = new RoadJson { id = "T", cls = "CO", width = design, lanes = 1 };
            var path = new PolylinePath(new[] { Vector3.zero, new Vector3(0f, 0f, 400f) }, false);
            return new RoadPath { Data = json, Path = path, DesignWidth = design };
        }

        [Test]
        public void WidthAt_KeptStretchTapersToTheNewWidth()
        {
            var r = Road(11f);
            Assert.IsFalse(r.Widened);
            Assert.AreEqual(11f, r.WidthAt(100f), 1e-5f);
            r.Widen(13.5f, new[] { 200f, 260f }, 20f);
            Assert.IsTrue(r.Widened);
            Assert.AreEqual(13.5f, r.WidthAt(100f), 1e-5f, "far from the kept stretch");
            Assert.AreEqual(11f, r.WidthAt(230f), 1e-5f, "inside it");
            Assert.AreEqual(11f, r.WidthAt(200f), 1e-5f, "at its start");
            Assert.AreEqual(12.25f, r.WidthAt(190f), 1e-4f, "half way down the taper");
            Assert.AreEqual(12.25f, r.WidthAt(270f), 1e-4f, "half way up the taper after it");
            Assert.AreEqual(13.5f, r.WidthAt(280f), 1e-5f, "taper done");
            Assert.AreEqual(r.WidthAt(190f) * 0.5f, r.HalfWidthAt(190f), 1e-6f);
            for (float s = 170f; s < 200f; s += 1f) Assert.LessOrEqual(r.WidthAt(s + 1f), r.WidthAt(s) + 1e-5f, "monotonic into the kept stretch");
            Assert.AreEqual(1.7f, r.LaneOffset(0), 1e-5f, "the lanes stay 3.4 m; the extra width is the kerb lane");
        }

        [Test]
        public void Spans_ShortWidenedRunsAreKeptAndEndsReachTheRoadEnds()
        {
            // 2 m grid, 0..100 m: kept 20-30 and 50-60 (a 18 m widened run between them, shorter than 60 m), widened elsewhere
            var keep = new bool[51];
            for (int k = 10; k <= 15; k++) keep[k] = true;
            for (int k = 25; k <= 30; k++) keep[k] = true;
            var spans = RoadWidthDeriver.Spans(keep, 2f, 100f, 60f, 20f);
            CollectionAssert.AreEqual(new[] { 19f, 61f }, spans, "the short run between is kept: one stretch");
            // a widened end run shorter than the taper is kept up to the road end
            var end = new bool[51];
            for (int k = 5; k <= 50; k++) end[k] = true;
            CollectionAssert.AreEqual(new[] { 0f, 100f }, RoadWidthDeriver.Spans(end, 2f, 100f, 60f, 20f));
            // nothing kept: no spans
            Assert.AreEqual(0, RoadWidthDeriver.Spans(new bool[51], 2f, 100f, 60f, 20f).Length);
        }

        [Test]
        public void Profile_HasTheApprovedWidths()
        {
            var p = Resources.Load<RoadWidthProfile>(RoadWidthProfile.ResourcePath);
            Assert.IsNotNull(p, "Resources/World/RoadWidthProfile");
            foreach (var (cls, w) in new[] { ("HW", 22f), ("AR", 22f), ("CO", 13.5f), ("MT", 9.5f), ("RU", 9f), ("GR", 7f) })
            {
                Assert.IsTrue(p.TryGetWidth(cls, out float got), cls);
                Assert.AreEqual(w, got, 1e-4f, cls);
            }
            foreach (var cls in new[] { "MW", "EX", "SV", "RW" }) Assert.IsFalse(p.TryGetWidth(cls, out _), cls + " keeps its width");
        }
    }
}
