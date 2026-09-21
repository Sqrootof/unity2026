using UnityEngine;

// 出生点预设：编号 1..N 对应一套颜色。角色颜色 / 编辑器编号显示都用它。
// 与机制色（MechanismColors）无关，是独立的一套。

namespace Sokoban3D.Framework
{
    public static class SpawnColors
    {
        static readonly Color[] Palette =
        {
            Color.magenta,                     // 0 无效
            new Color(0.95f, 0.95f, 0.95f),    // 1 白
            new Color(0.20f, 0.80f, 0.65f),    // 2 青绿
            new Color(0.95f, 0.25f, 0.20f),    // 3 火红
            new Color(0.80f, 0.70f, 0.25f),    // 4 土黄
            new Color(0.12f, 0.12f, 0.12f),    // 5 黑
        };

        static readonly string[] Names =
        {
            "无", "白", "青绿", "火红", "土黄", "黑",
        };

        public static int Count { get { return Palette.Length - 1; } }

        public static Color Get(int x)
        {
            if (x >= 1 && x < Palette.Length) return Palette[x];
            return Color.magenta;
        }

        public static Color Get(string colorId)
        {
            int x;
            return int.TryParse(colorId, out x) ? Get(x) : Color.magenta;
        }

        public static string Name(int x)
        {
            if (x >= 1 && x < Names.Length) return Names[x];
            return "?";
        }
    }
}
