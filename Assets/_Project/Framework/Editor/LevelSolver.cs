using System.Collections.Generic;
using System.Text;
using UnityEngine;

// 推箱子求解器（BFS）。小关卡可精确判定；超出搜索上限返回 Timeout。
// 机制：箱子/玩家压住解锁按钮 → 同色可解锁墙消失；松开且墙格无人/无箱 → 重新出现。
// 玩家可走到更低邻格并掉下去；箱子被推下高台也会掉。
// 坡：沿坡朝向 + 与坡脚同高 → 上坡（落在坡顶）；其余方向按实心柱（与坡顶等高可踏上）。
//     箱子同规则；不处理多角色关卡。

namespace Sokoban3D.Framework
{
    public enum SolveResult { Solved, Unsolvable, Timeout }

    public static class LevelSolver
    {
        class Node
        {
            public Int3 player;
            public Int3[] boxes;
            public Node parent;
        }

        class LockInfo
        {
            public int x, z, height;
            public string color;
        }

        public static SolveResult Solve(LevelData data, int maxNodes, out int steps, out int pushes)
        {
            steps = 0;
            pushes = 0;
            if (data == null) return SolveResult.Unsolvable;

            int w = Mathf.Max(1, data.size.x);
            int d = Mathf.Max(1, data.size.z);

            // 底层地形高（不含可解锁墙）+ 坡朝向（非坡 = -1）
            var terrainH = new int[w * d];
            var slopeDir = new int[w * d];
            for (int i = 0; i < terrainH.Length; i++)
            {
                terrainH[i] = Mathf.Max(0, data.baseHeight);
                slopeDir[i] = -1;
            }
            foreach (var t in data.terrain)
            {
                if (t.pos.x < 0 || t.pos.x >= w || t.pos.z < 0 || t.pos.z >= d) continue;
                int ti = t.pos.x + t.pos.z * w;
                terrainH[ti] = (t.type == "void") ? 0 : (t.pos.y + 1);
                slopeDir[ti] = t.slope ? Mathf.Clamp(t.dir, 0, 3) : -1;
            }

            var locks = new List<LockInfo>();
            var buttons = new List<KeyValuePair<Int3, string>>();
            Int3 start = default;
            bool hasSpawn = false;
            var targets = new HashSet<Int3>();

            foreach (var m in data.markers)
            {
                if (m.type == "spawn" && !hasSpawn)
                {
                    int sx = Mathf.Clamp(m.pos.x, 0, w - 1);
                    int sz = Mathf.Clamp(m.pos.z, 0, d - 1);
                    start = new Int3(m.pos.x, terrainH[sx + sz * w], m.pos.z);
                    hasSpawn = true;
                }
                else if (m.type == "target") targets.Add(new Int3(m.pos.x, 0, m.pos.z));
                else if (m.type == "button") buttons.Add(new KeyValuePair<Int3, string>(new Int3(m.pos.x, 0, m.pos.z), m.color));
                else if (m.type == "unlock_wall") locks.Add(new LockInfo { x = m.pos.x, z = m.pos.z, height = Mathf.Max(1, m.height), color = m.color });
            }
            if (!hasSpawn || targets.Count == 0) return SolveResult.Unsolvable;

            var boxes = new Int3[data.objects.Count];
            var boxKind = new int[data.objects.Count];   // 坡度箱的攀爬朝向；普通箱 = -1
            for (int i = 0; i < boxes.Length; i++)
            {
                int bx = Mathf.Clamp(data.objects[i].pos.x, 0, w - 1);
                int bz = Mathf.Clamp(data.objects[i].pos.z, 0, d - 1);
                boxes[i] = new Int3(data.objects[i].pos.x, terrainH[bx + bz * w], data.objects[i].pos.z);
                boxKind[i] = (data.objects[i].type == "slope_box") ? Mathf.Clamp(data.objects[i].dir, 0, 3) : -1;
            }

            var visited = new HashSet<string>();
            var queue = new Queue<Node>();
            var root = new Node { player = start, boxes = boxes, parent = null };
            queue.Enqueue(root);
            visited.Add(Key(root, boxKind, w, d));

            Int3[] dirs = { new Int3(1,0,0), new Int3(-1,0,0), new Int3(0,0,1), new Int3(0,0,-1) };

            int nodes = 0;
            var pressed = new HashSet<string>();

            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                if (++nodes > maxNodes) return SolveResult.Timeout;

                if (Solved(cur, targets, terrainH, w, locks, pressed))
                {
                    var n = cur;
                    while (n.parent != null)
                    {
                        steps++;
                        if (BoxAt(n.parent, n.player) >= 0) pushes++;
                        n = n.parent;
                    }
                    return SolveResult.Solved;
                }

                // 当前状态的按钮按压（玩家/箱子与按钮同层同格）
                pressed.Clear();
                for (int i = 0; i < buttons.Count; i++)
                {
                    var bp = buttons[i].Key;
                    int by = terrainH[bp.x + bp.z * w];
                    if (cur.player.x == bp.x && cur.player.z == bp.z && cur.player.y == by) pressed.Add(buttons[i].Value);
                    else
                    {
                        for (int j = 0; j < cur.boxes.Length; j++)
                        {
                            var b = cur.boxes[j];
                            if (b.x == bp.x && b.z == bp.z && b.y == by) { pressed.Add(buttons[i].Value); break; }
                        }
                    }
                }

                for (int i = 0; i < dirs.Length; i++)
                {
                    Int3 flat = cur.player + dirs[i];
                    if (flat.x < 0 || flat.x >= w || flat.z < 0 || flat.z >= d) continue;

                    int floor = FloorEff(flat.x, flat.z, terrainH, w, locks, pressed, cur.player, cur.boxes);
                    int py = cur.player.y;
                    int dirIdx = SlopeDir.Index(dirs[i]);
                    int terrSlope = slopeDir[flat.x + flat.z * w];

                    // 与运行时一致：要看"与自己同层正对着的那个箱子"（堆叠时不是整列最上面那个），
                    // 另外地形坡顶上的箱子算特例（人站坡脚可以推它）
                    int biLv = BoxIndexAtLevel(cur.boxes, flat, py);
                    // "坡顶上站着的箱子"：地形坡看坡顶，坡度箱看它自己的上一层
                    int biOnTop = terrSlope >= 0
                        ? BoxIndexAtLevel(cur.boxes, flat, floor)
                        : (biLv >= 0 && boxKind[biLv] >= 0 ? BoxIndexAtLevel(cur.boxes, flat, cur.boxes[biLv].y + 1) : -1);
                    bool alongTerrain = terrSlope >= 0 && terrSlope == dirIdx && py == floor - 1;
                    bool alongSlopeBox = biLv >= 0 && boxKind[biLv] >= 0 && boxKind[biLv] == dirIdx;

                    int bi = biLv >= 0 ? biLv : (terrSlope >= 0 ? BoxIndexAtLevel(cur.boxes, flat, floor) : -1);
                    // ① 顺着坡、坡顶站着箱子 → 要推的是"坡顶上那个"
                    if (biOnTop >= 0 && (alongTerrain || alongSlopeBox)
                        && !HasBoxAbove(cur.boxes, flat, cur.boxes[biOnTop].y))
                    {
                        bi = biOnTop;
                    }
                    int boxBase = bi >= 0 ? cur.boxes[bi].y : -1;

                    // 顶面 = 地形/墙 与该格箱堆之比高（箱子可叠）
                    int top = floor;
                    int biTop = TopBoxIndexAtXZ(cur.boxes, flat);
                    if (biTop >= 0 && cur.boxes[biTop].y + 1 > top) top = cur.boxes[biTop].y + 1;
                    if (top <= 0) continue;                     // 虚空

                    Node next;
                    if (terrSlope >= 0 && terrSlope == dirIdx && py == floor - 1 && biLv < 0 && biOnTop < 0)
                    {
                        // 地形坡：沿坡脚方向 + 与坡脚同高 + 坡上/坡顶没站箱子 → 上坡到坡顶
                        next = new Node { player = new Int3(flat.x, floor, flat.z), boxes = cur.boxes, parent = cur };
                    }
                    else if (bi >= 0 && HasBoxAbove(cur.boxes, flat, boxBase))
                    {
                        // 要处理的箱子上面压着东西 → 推不动、也上不去
                        continue;
                    }
                    else if (bi >= 0 && boxKind[bi] >= 0 && boxKind[bi] == dirIdx && boxBase == py)
                    {
                        // 坡度箱 + 从坡面侧进入 → 上坡到它自己的顶
                        next = new Node { player = new Int3(flat.x, py + 1, flat.z), boxes = cur.boxes, parent = cur };
                    }
                    else if (top <= py)
                    {
                        // 齐平（含踩箱子顶 / 墙顶 / 坡顶）或更低（掉下去）
                        next = new Node { player = new Int3(flat.x, top, flat.z), boxes = cur.boxes, parent = cur };
                    }
                    else
                    {
                        // 推箱：推的就是上面选定的那个（同层，或地形坡顶的特例）
                        // 同层可推；或"坡顶/坡度箱顶上的箱子"（比玩家高 1 层）顺着坡可推
                        bool canPush = bi >= 0 && (boxBase == py
                            || ((terrSlope >= 0 && terrSlope == dirIdx) || alongSlopeBox) && boxBase == py + 1);
                        if (!canPush) continue;

                        Int3 beyond = flat + dirs[i];
                        if (beyond.x < 0 || beyond.x >= w || beyond.z < 0 || beyond.z >= d) continue;

                        int dfloor = FloorEff(beyond.x, beyond.z, terrainH, w, locks, pressed, cur.player, cur.boxes);
                        if (dfloor <= 0) continue;                             // 虚空
                        // 落点 = 该格已有箱堆之上（箱子可以叠上去）
                        int bi2 = TopBoxIndexAtXZ(cur.boxes, beyond);
                        int dtop = dfloor;
                        if (bi2 >= 0 && cur.boxes[bi2].y + 1 > dtop) dtop = cur.boxes[bi2].y + 1;

                        int boxToY;
                        int sdAhead = slopeDir[beyond.x + beyond.z * w];
                        // 前方是坡度箱、顺着它的坡面推 → 推上它自己的顶（与运行时一致）
                        int sboxIdx = BoxIndexAtLevel(cur.boxes, beyond, boxBase);
                        if (sdAhead < 0 && sboxIdx >= 0 && boxKind[sboxIdx] >= 0
                            && boxKind[sboxIdx] == dirIdx && dtop == cur.boxes[sboxIdx].y + 1)
                        {
                            boxToY = cur.boxes[sboxIdx].y + 1;
                        }
                        else if (sdAhead >= 0)
                        {
                            // 前方是坡：沿坡朝向 + 与坡脚同高 → 推上坡顶；否则按实心柱（与坡顶等高可推上去）
                            if (sdAhead == dirIdx && boxBase == dtop - 1) boxToY = dtop;
                            else if (dtop <= boxBase) boxToY = dtop;
                            else continue;
                        }
                        else
                        {
                            if (dtop > boxBase) continue;                      // 更高推不动（含已有箱堆比它高）
                            boxToY = dtop;
                        }

                        var nb = (Int3[])cur.boxes.Clone();
                        nb[bi] = new Int3(beyond.x, boxToY, beyond.z);

                        // 玩家站进箱子原格；箱子原本比玩家高一层（坡顶 / 坡度箱顶）→ 跟着上到那一层
                        int py2 = cur.player.y;
                        if (cur.boxes[bi].y > py2) py2 = cur.boxes[bi].y;
                        next = new Node { player = new Int3(flat.x, py2, flat.z), boxes = nb, parent = cur };
                    }

                    string k = Key(next, boxKind, w, d);
                    if (visited.Add(k)) queue.Enqueue(next);
                }
            }

            return SolveResult.Unsolvable;
        }

        // 目标格的支撑面（地形 + 现存可解锁墙）。站在墙顶/箱顶不算与墙重叠。
        static int FloorEff(int x, int z, int[] terrainH, int w, List<LockInfo> locks,
                            HashSet<string> pressed, Int3 player, Int3[] boxes)
        {
            int idx = x + z * w;
            int h = terrainH[idx];
            for (int i = 0; i < locks.Count; i++)
            {
                var l = locks[i];
                if (l.x != x || l.z != z) continue;
                if (pressed.Contains(l.color)) continue;

                int wallTop = terrainH[idx] + l.height;
                if (player.x == x && player.z == z && player.y < wallTop) continue;

                bool overlap = false;
                for (int j = 0; j < boxes.Length; j++)
                {
                    var b = boxes[j];
                    if (b.x == x && b.z == z && b.y < wallTop) { overlap = true; break; }
                }
                if (overlap) continue;

                h += l.height;
            }
            return h;
        }

        // 已弃用（改为 TopBoxIndexAtXZ：叠放时要取最上面那个）
        // static int BoxIndexAtXZ(Int3[] boxes, Int3 c)
        // {
        //     for (int i = 0; i < boxes.Length; i++)
        //     {
        //         if (boxes[i].x == c.x && boxes[i].z == c.z) return i;
        //     }
        //     return -1;
        // }

        // 该格 y == 指定高度的箱子（"与自己同层正对着的那个"）；没有则 -1
        static int BoxIndexAtLevel(Int3[] boxes, Int3 c, int y)
        {
            for (int i = 0; i < boxes.Length; i++)
            {
                if (boxes[i].x == c.x && boxes[i].z == c.z && boxes[i].y == y) return i;
            }
            return -1;
        }

        // 该格最上面的箱子（叠了多个时返回最高的）
        static int TopBoxIndexAtXZ(Int3[] boxes, Int3 c)
        {
            int best = -1;
            for (int i = 0; i < boxes.Length; i++)
            {
                if (boxes[i].x != c.x || boxes[i].z != c.z) continue;
                if (best < 0 || boxes[i].y > boxes[best].y) best = i;
            }
            return best;
        }

        // 该格在高度 y 之上还有没有箱子 → 有就推不动
        static bool HasBoxAbove(Int3[] boxes, Int3 c, int y)
        {
            for (int i = 0; i < boxes.Length; i++)
            {
                if (boxes[i].x == c.x && boxes[i].z == c.z && boxes[i].y > y) return true;
            }
            return false;
        }

        static int BoxAt(Node n, Int3 p)
        {
            for (int i = 0; i < n.boxes.Length; i++)
            {
                var b = n.boxes[i];
                if (b.x == p.x && b.z == p.z) return i;
            }
            return -1;
        }

        static bool Solved(Node n, HashSet<Int3> targets, int[] terrainH, int w, List<LockInfo> locks, HashSet<string> pressed)
        {
            // 通关条件：每个抵达点都被"贴着地面"的箱子覆盖（箱子可以多于抵达点）
            // 叠在箱子/角色上面的箱子不算归位
            foreach (var t in targets)
            {
                bool covered = false;
                int ground = FloorEff(t.x, t.z, terrainH, w, locks, pressed, n.player, n.boxes);
                for (int i = 0; i < n.boxes.Length; i++)
                {
                    if (n.boxes[i].x == t.x && n.boxes[i].z == t.z && n.boxes[i].y == ground) { covered = true; break; }
                }
                if (!covered) return false;
            }
            return true;
        }

        // 坡度箱的攀爬朝向（该格没有箱子、或不是坡度箱 → -1）
        static int SlopeBoxDirAt(Int3[] boxes, int[] boxKind, int x, int z)
        {
            for (int i = 0; i < boxes.Length; i++)
            {
                if (boxes[i].x == x && boxes[i].z == z) return boxKind[i];
            }
            return -1;
        }

        static string Key(Node n, int[] boxKind, int w, int d0)
        {
            // 位置 + 箱子种类一起进键：同种箱子可互换，不同种不可（*8 给 kind+1 留位）
            var idx = new int[n.boxes.Length];
            for (int i = 0; i < n.boxes.Length; i++)
            {
                idx[i] = (n.boxes[i].x + n.boxes[i].z * w + n.boxes[i].y * w * d0) * 8 + (boxKind[i] + 1);
            }
            System.Array.Sort(idx);

            var sb = new StringBuilder();
            sb.Append(n.player.x + n.player.z * w + n.player.y * w * d0);
            for (int i = 0; i < idx.Length; i++) { sb.Append('.'); sb.Append(idx[i]); }
            return sb.ToString();
        }
    }
}
