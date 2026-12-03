using System;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using VeyraCity.Gameplay;

namespace VeyraCity.Tests
{
    /// <summary>
    /// T7 (BUG-184): every level behind Settings > Graphics quality exists, has its own URP asset with MSAA off (MSAA switches TAA and STP
    /// off) and STP upscaling, and the render scale rises from Low to Ultra.
    /// </summary>
    public class QualityTierTests
    {
        const int Stp = 4;   // UpscalingFilterSelection.STP (the test assembly has no URP reference)

        [Test]
        public void GraphicsQualityTiers_AreStpLevelsWithoutMsaa()
        {
            float lastScale = 0f;
            var seen = new System.Collections.Generic.HashSet<UnityEngine.Rendering.RenderPipelineAsset>();
            foreach (var tier in GameFlow.QualityTiers)
            {
                int level = Array.IndexOf(QualitySettings.names, tier);
                Assert.GreaterOrEqual(level, 0, $"quality level {tier} is missing (Veyra/Quality/Ensure PC_Low tier)");
                var asset = QualitySettings.GetRenderPipelineAssetAt(level);
                Assert.IsNotNull(asset, $"{tier} has no URP asset");
                Assert.IsTrue(seen.Add(asset), $"{tier} shares its URP asset with another tier");
                var so = new SerializedObject(asset);
                Assert.AreEqual(1, so.FindProperty("m_MSAA").intValue, $"{tier}: MSAA must be off");
                Assert.AreEqual(Stp, so.FindProperty("m_UpscalingFilter").intValue, $"{tier}: STP upscaling");
                float scale = so.FindProperty("m_RenderScale").floatValue;
                Assert.GreaterOrEqual(scale, lastScale, $"{tier}: render scale {scale} below the tier under it");
                lastScale = scale;
            }
            foreach (var off in CarReflectionProbe.OffOnLevels)
                Assert.Contains(off, QualitySettings.names, $"CarReflectionProbe.OffOnLevels names {off}, which is not a quality level");
        }
    }
}
