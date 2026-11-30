using NUnit.Framework;
using UnityEngine;
using VeyraCity.EditorTools;

namespace VeyraCity.Tests
{
    /// <summary>
    /// T3 (BUG-187, BUG-052, BUG-190): a junction blend leaves the box at the stronger road's height and slope and reaches the road's own
    /// profile flat, changing its grade by at most 1.2 % per 4 m and keeping it within the class limit (+0.5 %, the validator's
    /// tolerance) wherever the room allows: no crest, no sag, no step.
    /// </summary>
    public class JunctionBlendTests
    {
        /// <param name="gradeAllowance">grade allowed over the limit: 0.5 % (the validator's tolerance), more where the geometry forces
        /// it (a flat box under a road that already climbs at the limit must exceed it to catch up)</param>
        static DriveSurface.BlendShape Check(float O, float m, float own, float limit, float room = 400f, float gradeAllowance = 0.005f)
        {
            var b = DriveSurface.PlanBlend(O, m, own, limit, room);
            Assert.IsFalse(float.IsNaN(b.P), "a planned blend, not the cubic fallback");
            Assert.Greater(b.L, 0f);
            Assert.LessOrEqual(b.L, room + 1e-3f, "fits its room");
            Assert.AreEqual(O, DriveSurface.BlendOffset(b, 0f), 1e-4f, "starts at the box's offset");
            Assert.AreEqual(0f, DriveSurface.BlendOffset(b, b.L - 1e-4f), 2e-3f, "ends on the road's own profile");
            const float h = 0.01f;
            Assert.AreEqual(m, (DriveSurface.BlendOffset(b, h) - DriveSurface.BlendOffset(b, 0f)) / h, 0.01f, "leaves with the box's slope");
            Assert.AreEqual(0f, (DriveSurface.BlendOffset(b, b.L - 1e-4f) - DriveSurface.BlendOffset(b, b.L - h)) / h, 0.01f, "arrives flat");
            float worstGrade = 0f, worstChange = 0f, prevSlope = float.NaN;
            for (float d = 0f; d + 2f <= b.L; d += 2f)
            {
                float slope = (DriveSurface.BlendOffset(b, d + 2f) - DriveSurface.BlendOffset(b, d)) / 2f;
                worstGrade = Mathf.Max(worstGrade, Mathf.Abs(own + slope));
                if (!float.IsNaN(prevSlope)) worstChange = Mathf.Max(worstChange, Mathf.Abs(slope - prevSlope) / 2f);
                prevSlope = slope;
            }
            Debug.Log($"[T3] blend O {O} m, slope {m}, own grade {own}: hold {b.P:P1}, {b.L:0} m long, steepest {worstGrade:P1}, grade change {worstChange * 400f:0.00} % per 4 m");
            Assert.LessOrEqual(worstGrade, limit + gradeAllowance + 1e-4f, "class grade limit");
            Assert.LessOrEqual(worstChange, DriveSurface.MaxGradeChange * 1.05f, "1.2 % per 4 m");
            return b;
        }

        [Test] public void Blend_1mOntoAStrongerRoad_WithinTheLimits() => Check(1f, 0f, 0f, 0.08f);
        [Test] public void Blend_LeavingABoxThatClimbs9Percent_WithinTheLimits() => Check(0.4f, 0.09f, 0f, 0.09f);
        [Test] public void Blend_AwayFromABoxThatIsFlat_OnA10PercentApproach() => Check(-0.6f, -0.105f, 0.105f, 0.125f);   // A1's crest onto R1 (BUG-187)
        [Test] public void Blend_TheSideStreetUpToAnEasedApproach_4_3m() => Check(4.3f, 0f, 0f, 0.10f);   // BUG-190, D1-Y3200-0 (CO)

        /// <summary>H2 (BUG-052): the flat C1 box under a highway that climbs at its 9 % limit. Catching up needs more than 9 % somewhere;
        /// the planned blend holds just over it (a cubic reached 13 %).</summary>
        [Test]
        public void Blend_AFlatBoxUnderARoadClimbingAtItsLimit_StaysWithin1PercentOfIt()
        {
            var b = Check(-1.26f, -0.09f, 0.09f, 0.09f, 400f, 0.01f);
            Assert.Greater(b.L, 100f, "a long, shallow catch-up rather than a short steep one");
        }

        /// <summary>A room too short for the grade-change rule (4.3 m in 64 m) falls back to the shortest smooth cubic, capped at the room.</summary>
        [Test]
        public void Blend_TooShortARoom_FallsBackToTheCubicWithinIt()
        {
            var b = DriveSurface.PlanBlend(4.3f, 0f, 0f, 0.10f, 64f);
            Assert.IsTrue(float.IsNaN(b.P), "the cubic fallback");
            Assert.AreEqual(64f, b.L, 1e-3f);
            Assert.AreEqual(4.3f, DriveSurface.BlendOffset(b, 0f), 1e-4f);
            Assert.AreEqual(0f, DriveSurface.BlendOffset(b, 64f), 1e-4f);
        }

        [Test]
        public void Blend_NothingToRecover_HasNoLength() => Assert.AreEqual(0f, DriveSurface.PlanBlend(0f, 0f, 0.05f, 0.08f, 400f).L);
    }
}
