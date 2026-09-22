using System.Collections.Generic;
using UnityEngine;

// 关卡目录：运行时把 Resources/Levels 下的关卡 json 全读出来，按文件名排序。
// 不再需要编辑器菜单手工维护引用列表（Resources 里的资产会被打进包）。
//
// 已弃用：旧的 `public List<TextAsset> levels` 字段（由"Sokoban3D/刷新关卡目录"扫描生成）。
// 保留字段本身是为了不破坏已有场景里对该资产的引用；运行时一律走 Resources。

namespace Sokoban3D.Framework
{
    [CreateAssetMenu(menuName = "Sokoban3D/Level Catalog", fileName = "LevelCatalog")]
    public class LevelCatalog : ScriptableObject
    {
        // public List<TextAsset> levels = new List<TextAsset>();   // 已弃用，见文件头说明

        const string ResourcesDir = "Levels";

        static List<TextAsset> _levels;

        // 运行时从 Resources 读取（只在第一次访问时加载）
        public static List<TextAsset> Levels
        {
            get
            {
                if (_levels == null)
                {
                    var found = Resources.LoadAll<TextAsset>(ResourcesDir);
                    _levels = new List<TextAsset>();
                    foreach (var a in found)
                    {
                        if (a != null) _levels.Add(a);
                    }
                    _levels.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
                }
                return _levels;
            }
        }

        public int Count { get { return Levels.Count; } }

        public TextAsset Get(int index)
        {
            var list = Levels;
            if (index < 0 || index >= list.Count) return null;
            return list[index];
        }
    }
}
