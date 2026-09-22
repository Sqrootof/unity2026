using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

// 从 Content/UI/Fonts 下的源字体自动生成 TMP 字体资产（Dynamic 图集），并设为 TMP 全局默认字体。
// 脚本编译后会自动执行一次；也可手动菜单：Sokoban3D/生成中文字体资产并设为默认。

namespace Sokoban3D.Framework.EditorTools
{
    public static class FontAssetSetup
    {
        const string FontDir = "Assets/_Project/Content/UI/Fonts";
        const string SourceFont = FontDir + "/ChillDuanSans_Black.otf";
        const string AssetPath = FontDir + "/ChillDuanSans SDF.asset";
        const string TmpSettingsPath = "Assets/TextMesh Pro/Resources/TMP Settings.asset";

        const int SamplingPointSize = 90;
        const int AtlasPadding = 9;
        const int AtlasSize = 2048;

        [InitializeOnLoadMethod]
        static void AutoSetup()
        {
            EditorApplication.delayCall += () =>
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) return;

                var fa = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(AssetPath);
                if (fa == null)
                {
                    Setup();   // 资产都没有 → 生成 + 设默认
                    return;
                }

                // 资产在、但 TMP 全局默认字体没指到它（重导 TMP 资源 / 换机器会丢）→ 补设一次
                var settings = AssetDatabase.LoadAssetAtPath<TMP_Settings>(TmpSettingsPath);
                if (settings == null) return;

                var so = new SerializedObject(settings);
                var p = so.FindProperty("m_defaultFontAsset");
                if (p != null && p.objectReferenceValue != fa) SetDefaultFont(fa);
            };
        }

        [MenuItem("Sokoban3D/生成中文字体资产并设为默认")]
        public static void Setup()
        {
            var src = AssetDatabase.LoadAssetAtPath<Font>(SourceFont);
            if (src == null)
            {
                Debug.LogError("[FontAssetSetup] 找不到源字体：" + SourceFont);
                return;
            }

            var fa = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(AssetPath);
            if (fa == null)
            {
                fa = TMP_FontAsset.CreateFontAsset(src, SamplingPointSize, AtlasPadding, GlyphRenderMode.SDFAA,
                                                   AtlasSize, AtlasSize, AtlasPopulationMode.Dynamic, true);
                if (fa == null)
                {
                    Debug.LogError("[FontAssetSetup] TMP 字体资产创建失败");
                    return;
                }

                fa.name = "ChillDuanSans SDF";
                AssetDatabase.CreateAsset(fa, AssetPath);

                if (fa.atlasTexture != null)
                {
                    fa.atlasTexture.name = fa.name + " Atlas";
                    fa.atlasTexture.hideFlags = HideFlags.HideInHierarchy;
                    AssetDatabase.AddObjectToAsset(fa.atlasTexture, fa);
                }
                if (fa.material != null)
                {
                    fa.material.name = fa.name + " Material";
                    fa.material.hideFlags = HideFlags.HideInHierarchy;
                    AssetDatabase.AddObjectToAsset(fa.material, fa);
                }
                EditorUtility.SetDirty(fa);
                AssetDatabase.SaveAssets();
                AssetDatabase.ImportAsset(AssetPath);
            }

            SetDefaultFont(fa);
            Debug.Log("[FontAssetSetup] 完成：已生成并设为 TMP 默认字体 → " + AssetPath);
        }

        static void SetDefaultFont(TMP_FontAsset fa)
        {
            var settings = AssetDatabase.LoadAssetAtPath<TMP_Settings>(TmpSettingsPath);
            if (settings == null)
            {
                Debug.LogWarning("[FontAssetSetup] 找不到 TMP Settings：" + TmpSettingsPath +
                                 "（请手动 Window > TextMeshPro > Import TMP Essential Resources）");
                return;
            }

            var so = new SerializedObject(settings);
            var p = so.FindProperty("m_defaultFontAsset");
            if (p == null)
            {
                Debug.LogWarning("[FontAssetSetup] 未找到 m_defaultFontAsset 字段，请在 TMP Settings 里手动指定默认字体");
                return;
            }

            p.objectReferenceValue = fa;
            so.ApplyModifiedProperties();
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
        }
    }
}
