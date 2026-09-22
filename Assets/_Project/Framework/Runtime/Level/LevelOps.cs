using UnityEngine;

// 关卡数据操作：缩尺寸时清理越界数据、裁切外圈虚空。

namespace Sokoban3D.Framework
{
    public static class LevelOps
    {
        // 删除越界（x>=size.x 或 z>=size.z）的地形/物件/标记
        public static void CropOutOfBounds(LevelData data)
        {
            int nx = data.size.x;
            int nz = data.size.z;

            data.terrain.RemoveAll(t => t.pos.x < 0 || t.pos.x >= nx || t.pos.z < 0 || t.pos.z >= nz);
            data.objects.RemoveAll(o => o.pos.x < 0 || o.pos.x >= nx || o.pos.z < 0 || o.pos.z >= nz);
            data.markers.RemoveAll(m => m.pos.x < 0 || m.pos.x >= nx || m.pos.z < 0 || m.pos.z >= nz);
        }

        // 裁切外圈：任一边整条都是虚空就去掉，并整体平移坐标 / 缩小尺寸。返回是否发生了裁切。
        public static bool TrimOuterVoid(LevelData data)
        {
            bool any = false;

            while (true)
            {
                int sx = data.size.x;
                int sz = data.size.z;
                if (sx <= 1 || sz <= 1) break;

                if (ColumnAllVoid(data, 0)) { RemoveColumn(data, 0); data.size.x--; any = true; continue; }
                if (ColumnAllVoid(data, sx - 1)) { RemoveColumn(data, sx - 1); data.size.x--; any = true; continue; }
                if (RowAllVoid(data, 0)) { RemoveRow(data, 0); data.size.z--; any = true; continue; }
                if (RowAllVoid(data, sz - 1)) { RemoveRow(data, sz - 1); data.size.z--; any = true; continue; }

                break;
            }

            return any;
        }

        // 向外加一列 / 一行：新格子**不写显式地形**，直接用"底面"（由 baseHeight / baseMaterial 决定）。
        // 早期版本给每格塞了一条 `baseMaterial / pos.y = 0` 的显式块，看起来像"高 1 的墙"，已改掉。
        // dir: 0 = +X 边加一列, 1 = +Z 边加一行, 2 = -X 边加一列, 3 = -Z 边加一行
        public static void AddLine(LevelData data, int dir)
        {
            if (dir == 0 || dir == 2)
            {
                if (dir == 2) ShiftX(data);
                data.size.x++;
            }
            else
            {
                if (dir == 3) ShiftZ(data);
                data.size.z++;
            }
        }

        // ---------- 整体变换（都是对称操作，不影响可玩性） ----------
        // 沿 X 轴对称翻转（以 X 轴为镜面）：z → sz-1-z，尺寸不变；朝向里 ±Z 互换
        // 沿 Z 轴对称翻转（以 Z 轴为镜面）：x → sx-1-x，尺寸不变；朝向里 ±X 互换
        // 顺时针 / 逆时针 90°：长宽互换；位置与朝向一起转
        // 朝向映射表 = dirMap[旧朝向] → 新朝向（0=+X 1=+Z 2=-X 3=-Z）

        public static void MirrorXAxis(LevelData data)
        {
            int sz = data.size.z;
            ApplyTransform(data, data.size.x, sz,
                p => new Int3(p.x, p.y, sz - 1 - p.z),
                new[] { 0, 3, 2, 1 });
        }

        public static void MirrorZAxis(LevelData data)
        {
            int sx = data.size.x;
            ApplyTransform(data, sx, data.size.z,
                p => new Int3(sx - 1 - p.x, p.y, p.z),
                new[] { 2, 1, 0, 3 });
        }

        public static void RotateCW(LevelData data)
        {
            int sx = data.size.x;
            int sz = data.size.z;
            ApplyTransform(data, sz, sx,
                p => new Int3(p.z, p.y, sx - 1 - p.x),
                new[] { 3, 0, 1, 2 });
        }

        public static void RotateCCW(LevelData data)
        {
            int sx = data.size.x;
            int sz = data.size.z;
            ApplyTransform(data, sz, sx,
                p => new Int3(sz - 1 - p.z, p.y, p.x),
                new[] { 1, 2, 3, 0 });
        }

        // 统一做：位置映射 + 朝向映射 + 尺寸更新（地形/物件/标记一起搬，斜坡朝向跟着转）
        static void ApplyTransform(LevelData data, int newSx, int newSz, System.Func<Int3, Int3> mapPos, int[] dirMap)
        {
            for (int i = 0; i < data.terrain.Count; i++)
            {
                var t = data.terrain[i];
                t.pos = mapPos(t.pos);
                if (t.slope && t.dir >= 0 && t.dir < 4) t.dir = dirMap[t.dir];
            }
            for (int i = 0; i < data.objects.Count; i++)
            {
                var o = data.objects[i];
                o.pos = mapPos(o.pos);
                if (o.dir >= 0 && o.dir < 4) o.dir = dirMap[o.dir];
            }
            for (int i = 0; i < data.markers.Count; i++)
            {
                var m = data.markers[i];
                m.pos = mapPos(m.pos);   // 标记没有朝向
            }

            data.size = new Int3(newSx, data.size.y, newSz);
            CropOutOfBounds(data);       // 兜底（变换后本不该越界）
        }

        // 删掉指定边的一列 / 一行（dir 同 AddLine）
        public static void RemoveLine(LevelData data, int dir)
        {
            if (dir == 0 || dir == 2)
            {
                if (data.size.x <= 1) return;
                RemoveColumn(data, (dir == 0) ? data.size.x - 1 : 0);
                data.size.x--;
            }
            else
            {
                if (data.size.z <= 1) return;
                RemoveRow(data, (dir == 1) ? data.size.z - 1 : 0);
                data.size.z--;
            }
        }

        static void ShiftX(LevelData data)
        {
            for (int i = 0; i < data.terrain.Count; i++) { var e = data.terrain[i]; var p = e.pos; p.x++; e.pos = p; }
            for (int i = 0; i < data.objects.Count; i++) { var o = data.objects[i]; var p = o.pos; p.x++; o.pos = p; }
            for (int i = 0; i < data.markers.Count; i++) { var m = data.markers[i]; var p = m.pos; p.x++; m.pos = p; }
        }

        static void ShiftZ(LevelData data)
        {
            for (int i = 0; i < data.terrain.Count; i++) { var e = data.terrain[i]; var p = e.pos; p.z++; e.pos = p; }
            for (int i = 0; i < data.objects.Count; i++) { var o = data.objects[i]; var p = o.pos; p.z++; o.pos = p; }
            for (int i = 0; i < data.markers.Count; i++) { var m = data.markers[i]; var p = m.pos; p.z++; m.pos = p; }
        }

        static bool IsVoidCell(LevelData data, int x, int z)
        {
            for (int i = 0; i < data.terrain.Count; i++)
            {
                var t = data.terrain[i];
                if (t.pos.x == x && t.pos.z == z) return t.type == "void";
            }
            return data.baseHeight <= 0;
        }

        static bool ColumnAllVoid(LevelData data, int x)
        {
            for (int z = 0; z < data.size.z; z++)
            {
                if (!IsVoidCell(data, x, z)) return false;
            }
            return true;
        }

        static bool RowAllVoid(LevelData data, int z)
        {
            for (int x = 0; x < data.size.x; x++)
            {
                if (!IsVoidCell(data, x, z)) return false;
            }
            return true;
        }

        static void RemoveColumn(LevelData data, int x)
        {
            data.terrain.RemoveAll(t => t.pos.x == x);
            data.objects.RemoveAll(o => o.pos.x == x);
            data.markers.RemoveAll(m => m.pos.x == x);

            for (int i = 0; i < data.terrain.Count; i++)
            {
                var e = data.terrain[i];
                if (e.pos.x > x) { var p = e.pos; p.x--; e.pos = p; }
            }
            for (int i = 0; i < data.objects.Count; i++)
            {
                var o = data.objects[i];
                if (o.pos.x > x) { var p = o.pos; p.x--; o.pos = p; }
            }
            for (int i = 0; i < data.markers.Count; i++)
            {
                var m = data.markers[i];
                if (m.pos.x > x) { var p = m.pos; p.x--; m.pos = p; }
            }
        }

        static void RemoveRow(LevelData data, int z)
        {
            data.terrain.RemoveAll(t => t.pos.z == z);
            data.objects.RemoveAll(o => o.pos.z == z);
            data.markers.RemoveAll(m => m.pos.z == z);

            for (int i = 0; i < data.terrain.Count; i++)
            {
                var e = data.terrain[i];
                if (e.pos.z > z) { var p = e.pos; p.z--; e.pos = p; }
            }
            for (int i = 0; i < data.objects.Count; i++)
            {
                var o = data.objects[i];
                if (o.pos.z > z) { var p = o.pos; p.z--; o.pos = p; }
            }
            for (int i = 0; i < data.markers.Count; i++)
            {
                var m = data.markers[i];
                if (m.pos.z > z) { var p = m.pos; p.z--; m.pos = p; }
            }
        }
    }
}
