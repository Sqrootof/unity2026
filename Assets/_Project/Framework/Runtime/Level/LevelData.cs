using System;
using System.Collections.Generic;
using UnityEngine;

// 关卡数据格式定义（工具与运行时共用的数据契约）。
// 一个关卡 = 四张清单：地形 / 物件 / 标记 / 连线。坐标统一 (x, y, z)，第一章 y 恒为 0。

namespace Sokoban3D.Framework
{
    [Serializable]
    public struct Int3
    {
        public int x;
        public int y;
        public int z;

        public Int3(int x, int y, int z)
        {
            this.x = x;
            this.y = y;
            this.z = z;
        }

        public override string ToString()
        {
            return string.Format("({0}, {1}, {2})", x, y, z);
        }

        public static Int3 operator +(Int3 a, Int3 b)
        {
            return new Int3(a.x + b.x, a.y + b.y, a.z + b.z);
        }

        public static Int3 operator -(Int3 a, Int3 b)
        {
            return new Int3(a.x - b.x, a.y - b.y, a.z - b.z);
        }

        public static bool operator ==(Int3 a, Int3 b)
        {
            return a.x == b.x && a.y == b.y && a.z == b.z;
        }

        public static bool operator !=(Int3 a, Int3 b)
        {
            return !(a == b);
        }

        public override bool Equals(object obj)
        {
            return obj is Int3 && this == (Int3)obj;
        }

        public override int GetHashCode()
        {
            return (x * 73856093) ^ (y * 19349663) ^ (z * 83492791);
        }
    }

    [Serializable]
    public class LevelData
    {
        public string id = "1-1";
        public string name = "";   // 关卡名称（编辑器可改）
        public string hint = "";   // 关卡提示（游玩态显示在左下角，可含 \n 换行）
        public int schemaVersion = 1;
        public Int3 size = new Int3(1, 1, 1);

        // 隐含底面：没有单独写地形的格子，默认按这个高度/材质生成（0 = 虚空）
        public int baseHeight = 0;
        public string baseMaterial = "gray_light";

        public List<TerrainEntry> terrain = new List<TerrainEntry>();
        public List<ObjectEntry> objects = new List<ObjectEntry>();
        public List<MarkerEntry> markers = new List<MarkerEntry>();
        public List<LinkEntry> links = new List<LinkEntry>();
    }

    [Serializable]
    public class TerrainEntry
    {
        // 材质：gray_light 浅灰 | gray_dark 深灰 | black 黑 | "void" 虚空 | 可扩充
        public string type = "gray_light";
        public Int3 pos = new Int3(0, 0, 0);

        // 坡：true 时长这样一根柱子顶部 1 格削成斜面（柱高至少 2），朝向见 dir
        public bool slope;
        public int dir = 0; // 坡朝向：0=+x, 1=+z, 2=-x, 3=-z（非坡恒为 0）
    }

    [Serializable]
    public class ObjectEntry
    {
        // "box" 箱子 | 可扩充（坡是地形变体，见 TerrainEntry.slope）
        public string type = "box";
        public Int3 pos = new Int3(0, 0, 0);
        public int dir = 0;
    }

    [Serializable]
    public class MarkerEntry
    {
        // "spawn" 出生点 | "target" 抵达点 | "button" 按钮（第二章）
        public string type = "target";
        public Int3 pos = new Int3(0, 0, 0);
        public int player = -1;   // 只有 spawn 用：出生点编号 1..N（决定角色颜色 / 初始操控）
        public string color = ""; // 机器颜色（整数），如 "1"；按钮/可解锁墙用；主菜单入口也用（进度色）
        public int height = 1;    // 可解锁墙的高度
    }

    [Serializable]
    public class LinkEntry
    {
        public Int3 source = new Int3(0, 0, 0); // 触发器（如按钮）所在格
        public Int3 target = new Int3(0, 0, 0); // 被控制的目标（如可解锁墙）所在格
        public string action = "unlock";        // "unlock" | "open" | "close"
    }
}
