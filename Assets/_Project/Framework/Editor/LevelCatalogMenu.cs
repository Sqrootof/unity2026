using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// 关卡现在放在 Assets/_Project/Resources/Levels 下，运行时由 LevelCatalog 动态读取，
// 不再需要"刷新关卡目录"这一步（原来靠扫描 + 写 LevelCatalog 资产，且顺手清空了存档）。

namespace Sokoban3D.Framework.EditorTools
{
    public static class LevelCatalogMenu
    {
        // 已弃用：目录已改为 Resources 动态读取
        // const string LevelsDir = "Assets/_Project/Content/Levels";
        // const string CatalogPath = "Assets/_Project/Content/LevelCatalog.asset";

        [MenuItem("Sokoban3D/清除本地存档")]
        public static void ClearSave()
        {
            SaveSystem.Reset();
            Debug.Log("[Sokoban3D] 本地存档已清除");
        }

        // 已弃用：不再需要手工刷新目录（顺带不再清空存档）
        /*
        [MenuItem("Sokoban3D/刷新关卡目录")]
        public static void RefreshCatalog()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<LevelCatalog>(CatalogPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<LevelCatalog>();
                AssetDatabase.CreateAsset(catalog, CatalogPath);
            }

            var found = new List<TextAsset>();
            foreach (var guid in AssetDatabase.FindAssets("t:TextAsset", new[] { LevelsDir }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.EndsWith(".json")) continue;

                var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(path);
                if (asset != null) found.Add(asset);
            }

            found.Sort((a, b) => string.CompareOrdinal(a.name, b.name));

            catalog.levels.Clear();
            catalog.levels.AddRange(found);

            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            // 关卡有变动 → 进度记录一并清空，避免旧成绩对不上
            SaveSystem.Reset();

            Debug.Log("[Sokoban3D] 关卡目录已刷新，共 " + catalog.levels.Count + " 关（存档已清空）");
        }
        */
    }
}
