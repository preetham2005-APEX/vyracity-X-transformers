using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace VeyraCity.EditorTools
{
    /// <summary>
    /// T7 (BUG-184): Settings > Graphics quality picks one of the PC quality levels (GameFlow.QualityTiers), and each level's URP asset holds
    /// the render scale, shadows and anti-aliasing (STP, MSAA off), so nothing writes into a URP asset at runtime. This adds PC_Low: a copy of
    /// PC_Medium at a lower render scale and shadow budget (same cascade count, so no new shader variants), appended as the last quality
    /// level so no other level's index moves. Idempotent.
    /// </summary>
    public static class QualityTiers
    {
        const string Dir = "Assets/_Veyra/Settings/";
        public const string LowAsset = Dir + "VC_URP_PC_Low.asset";

        [MenuItem("Veyra/Quality/Ensure PC_Low tier")]
        public static void Ensure()
        {
            if (AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(LowAsset) == null
                && !AssetDatabase.CopyAsset(Dir + "VC_URP_PC_Medium.asset", LowAsset))
                throw new System.InvalidOperationException($"could not copy VC_URP_PC_Medium to {LowAsset}");
            var low = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(LowAsset);
            var so = new SerializedObject(low);
            so.FindProperty("m_RenderScale").floatValue = 0.67f;
            so.FindProperty("m_ShadowDistance").floatValue = 70f;
            so.FindProperty("m_MainLightShadowmapResolution").intValue = 1024;
            so.FindProperty("m_AdditionalLightsShadowmapResolution").intValue = 1024;
            so.ApplyModifiedPropertiesWithoutUndo();

            var qs = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset")[0]);
            var levels = qs.FindProperty("m_QualitySettings");
            int Find(string n)
            {
                for (int i = 0; i < levels.arraySize; i++)
                    if (levels.GetArrayElementAtIndex(i).FindPropertyRelative("name").stringValue == n) return i;
                return -1;
            }
            int at = Find("PC_Low");
            if (at < 0)
            {
                int med = Find("PC_Medium");
                if (med < 0) throw new System.InvalidOperationException("no PC_Medium quality level");
                levels.InsertArrayElementAtIndex(med);                // a copy of PC_Medium (its platforms, LOD and terrain settings)
                levels.MoveArrayElement(med, levels.arraySize - 1);   // to the end: no level index moves
                at = levels.arraySize - 1;
            }
            var e = levels.GetArrayElementAtIndex(at);
            e.FindPropertyRelative("name").stringValue = "PC_Low";
            e.FindPropertyRelative("customRenderPipeline").objectReferenceValue = low;
            qs.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
            Debug.Log($"[QualityTiers] PC_Low = level {at}: render scale 0.67, shadows 70 m, 1024 shadow maps ({LowAsset})");
        }
    }
}
