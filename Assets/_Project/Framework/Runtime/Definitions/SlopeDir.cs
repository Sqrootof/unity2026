using UnityEngine;

// 坡朝向：0=+X 1=+Z 2=-X 3=-Z（与 TerrainEntry.dir 一致）。
// 语义：坡脚在 -dir 侧，坡顶（1/4 平顶）在 +dir 侧；玩家沿 dir 方向、且与坡脚同高时上坡。

namespace Sokoban3D.Framework
{
    public static class SlopeDir
    {
        public static readonly Int3[] Steps =
        {
            new Int3(1, 0, 0),
            new Int3(0, 0, 1),
            new Int3(-1, 0, 0),
            new Int3(0, 0, -1)
        };

        // Int3 方向 → 朝向编号（非四向返回 -1）
        public static int Index(Int3 d)
        {
            for (int i = 0; i < Steps.Length; i++)
            {
                if (Steps[i].x == d.x && Steps[i].z == d.z) return i;
            }
            return -1;
        }

        // 朝向 → 世界 yaw（本地 +X 视为上坡前进方向）
        public static float Yaw(int dir)
        {
            switch (dir)
            {
                case 1: return -90f;   // +Z
                case 2: return 180f;   // -X
                case 3: return 90f;    // -Z
                default: return 0f;    // +X
            }
        }
    }
}
