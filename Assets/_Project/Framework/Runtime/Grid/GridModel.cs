using System.Collections.Generic;
using UnityEngine;

// 运行时的网格逻辑模型（柱体模型）。
// 每个 (x,z) 是一根从 y=0 往上堆的实心柱；角色站在柱顶。
// 「地板」= 矮柱，「墙」= 高柱；可解锁墙按"按钮是否被压 + 墙格是否被占"实时显隐。

namespace Sokoban3D.Framework
{
    public class BoxState
    {
        public string type;
        public Int3 pos;
        public int dir = -1;   // 坡度箱的攀爬朝向（0=+X 1=+Z 2=-X 3=-Z）；普通箱 = -1
    }

    public class GridModel
    {
        public readonly Int3 Size;
        public readonly List<BoxState> Boxes = new List<BoxState>();
        public readonly List<MarkerEntry> Markers = new List<MarkerEntry>();

        readonly int _w;
        readonly int _d;
        readonly int[] _height;
        readonly string[] _surface;
        readonly int[] _slopeDir;   // 坡朝向 0=+X 1=+Z 2=-X 3=-Z；非坡 = -1
        readonly bool[] _has;

        // 每列最高的箱子 / 角色（-1 = 无）。只服务于最热的 TopAt；
        // 必须在构造、MoveBox、SetActors 里维护（直接改 Boxes / _actors 的地方也要重建）。
        readonly int[] _colBoxMax;
        readonly int[] _colActorMax;
        readonly int[] _extra;      // 当前存在的可解锁墙叠加高度
        readonly int _baseHeight;
        readonly string _baseMaterial;
        readonly Dictionary<Int3, BoxState> _boxAt = new Dictionary<Int3, BoxState>();

        readonly List<Lock> _locks = new List<Lock>();
        readonly HashSet<Int3> _actors = new HashSet<Int3>();
        readonly HashSet<string> _pressed = new HashSet<string>();

        // 一把可解锁墙
        public class Lock
        {
            public int x;
            public int z;
            public int height;
            public string color;
            public bool present = true;
        }

        public GridModel(LevelData data)
        {
            Size = data.size;
            _w = Mathf.Max(1, Size.x);
            _d = Mathf.Max(1, Size.z);
            _height = new int[_w * _d];
            _surface = new string[_w * _d];
            _slopeDir = new int[_w * _d];
            for (int i = 0; i < _slopeDir.Length; i++) _slopeDir[i] = -1;
            _has = new bool[_w * _d];
            _extra = new int[_w * _d];
            _colBoxMax = new int[_w * _d];
            _colActorMax = new int[_w * _d];
            for (int i = 0; i < _colBoxMax.Length; i++) { _colBoxMax[i] = -1; _colActorMax[i] = -1; }
            _baseHeight = data.baseHeight;
            _baseMaterial = data.baseMaterial;

            foreach (var t in data.terrain)
            {
                if (!InXZ(t.pos.x, t.pos.z)) continue;
                int i = Index(t.pos.x, t.pos.z);
                _has[i] = true;
                _height[i] = (t.type == "void") ? 0 : (t.pos.y + 1);
                _surface[i] = t.type;
                _slopeDir[i] = t.slope ? Mathf.Clamp(t.dir, 0, 3) : -1;
            }

            foreach (var m in data.markers)
            {
                if (m.type != "unlock_wall" || !InXZ(m.pos.x, m.pos.z)) continue;
                _locks.Add(new Lock
                {
                    x = m.pos.x,
                    z = m.pos.z,
                    height = Mathf.Max(1, m.height),
                    color = m.color
                });
            }

            foreach (var o in data.objects)
            {
                // 高度以数据为准（支持叠放）；但至少不低于该格地形，避免旧数据里过期的 y
                var p = new Int3(o.pos.x, Mathf.Max(o.pos.y, TerrainHeightAt(o.pos.x, o.pos.z)), o.pos.z);
                var box = new BoxState
                {
                    type = o.type,
                    pos = p,
                    dir = (o.type == "slope_box") ? Mathf.Clamp(o.dir, 0, 3) : -1
                };
                Boxes.Add(box);
                if (!_boxAt.ContainsKey(p)) _boxAt[p] = box;
            }

            foreach (var m in data.markers)
            {
                Markers.Add(new MarkerEntry
                {
                    type = m.type,
                    // 高度以数据为准（支持"出生点叠在箱子上"）；不低于地形，避免过期 y
                    pos = new Int3(m.pos.x, Mathf.Max(m.pos.y, TerrainHeightAt(m.pos.x, m.pos.z)), m.pos.z),
                    player = m.player,
                    color = m.color,
                    height = m.height
                });
            }

            RebuildBoxColumns();
            RecomputeWalls();
        }

        // 每列最高箱子缓存：全量重建
        void RebuildBoxColumns()
        {
            for (int i = 0; i < _colBoxMax.Length; i++) _colBoxMax[i] = -1;
            for (int i = 0; i < Boxes.Count; i++)
            {
                var b = Boxes[i];
                if (!InXZ(b.pos.x, b.pos.z)) continue;
                int k = Index(b.pos.x, b.pos.z);
                if (b.pos.y > _colBoxMax[k]) _colBoxMax[k] = b.pos.y;
            }
        }

        // 单列最高箱子缓存：重扫该列
        void RefreshBoxColumn(int k)
        {
            int best = -1;
            for (int i = 0; i < Boxes.Count; i++)
            {
                var b = Boxes[i];
                if (!InXZ(b.pos.x, b.pos.z)) continue;
                if (Index(b.pos.x, b.pos.z) != k) continue;
                if (b.pos.y > best) best = b.pos.y;
            }
            _colBoxMax[k] = best;
        }

        // 设置当前所有角色所在格（用于按钮触发与墙格占用判定）
        public void SetActors(IEnumerable<Int3> actors)
        {
            for (int i = 0; i < _colActorMax.Length; i++) _colActorMax[i] = -1;   // 清掉上一批角色
            _actors.Clear();
            if (actors != null)
            {
                foreach (var a in actors)
                {
                    _actors.Add(a);
                    if (!InXZ(a.x, a.z)) continue;
                    int k = Index(a.x, a.z);
                    if (a.y > _colActorMax[k]) _colActorMax[k] = a.y;
                }
            }
            RecomputeWalls();
        }

        // 重算可解锁墙的显隐：被压住的按钮 → 该色墙消失；格被箱/角色占住 → 也不出现
        void RecomputeWalls()
        {
            _pressed.Clear();
            for (int i = 0; i < Markers.Count; i++)
            {
                var m = Markers[i];
                if (m.type != "button") continue;
                int gh = TerrainHeightAt(m.pos.x, m.pos.z);   // 按钮站在地形面上
                if (ActorAtLevel(m.pos.x, m.pos.z, gh) || BoxAtLevel(m.pos.x, m.pos.z, gh)) _pressed.Add(m.color);
            }

            for (int i = 0; i < _extra.Length; i++) _extra[i] = 0;

            for (int i = 0; i < _locks.Count; i++)
            {
                var l = _locks[i];
                bool pressed = _pressed.Contains(l.color);
                int wallTop = TerrainHeightAt(l.x, l.z) + l.height;
                // 角色/箱子与墙的竖直区间重叠 → 墙不出现；站在墙顶（y == wallTop）不算重叠
                bool occupied = ActorBelow(l.x, l.z, wallTop) || BoxBelow(l.x, l.z, wallTop);
                l.present = !pressed && !occupied;
                if (l.present) _extra[Index(l.x, l.z)] += l.height;
            }
        }

        bool ActorAtLevel(int x, int z, int y)
        {
            foreach (var a in _actors)
                if (a.x == x && a.z == z && a.y == y) return true;
            return false;
        }

        bool ActorBelow(int x, int z, int top)
        {
            foreach (var a in _actors)
                if (a.x == x && a.z == z && a.y < top) return true;
            return false;
        }

        bool BoxAtLevel(int x, int z, int y)
        {
            for (int i = 0; i < Boxes.Count; i++)
            {
                var b = Boxes[i].pos;
                if (b.x == x && b.z == z && b.y == y) return true;
            }
            return false;
        }

        bool BoxBelow(int x, int z, int top)
        {
            for (int i = 0; i < Boxes.Count; i++)
            {
                var b = Boxes[i].pos;
                if (b.x == x && b.z == z && b.y < top) return true;
            }
            return false;
        }

        // 已弃用（无调用点，保留备查）
        // bool BoxAtXZ(int x, int z)
        // {
        //     for (int i = 0; i < Boxes.Count; i++)
        //     {
        //         if (Boxes[i].pos.x == x && Boxes[i].pos.z == z) return true;
        //     }
        //     return false;
        // }
        //
        // bool ActorAtXZ(int x, int z)
        // {
        //     foreach (var a in _actors)
        //     {
        //         if (a.x == x && a.z == z) return true;
        //     }
        //     return false;
        // }

        public bool IsWallPresent(int x, int z, string color)
        {
            for (int i = 0; i < _locks.Count; i++)
            {
                var l = _locks[i];
                if (l.x == x && l.z == z && l.color == color) return l.present;
            }
            return false;
        }

        int Index(int x, int z)
        {
            return x + z * _w;
        }

        public bool InXZ(int x, int z)
        {
            return x >= 0 && x < _w && z >= 0 && z < _d;
        }

        // 已弃用（无调用点，保留备查）：判虚空
        // public bool IsVoid(int x, int z)
        // {
        //     return HeightAt(x, z) <= 0;
        // }

        // 不含可解锁墙的底层地形高
        public int TerrainHeightAt(int x, int z)
        {
            if (!InXZ(x, z)) return 0;
            int i = Index(x, z);
            return _has[i] ? _height[i] : _baseHeight;
        }

        public int HeightAt(int x, int z)
        {
            if (!InXZ(x, z)) return 0;
            return TerrainHeightAt(x, z) + _extra[Index(x, z)];
        }

        // 已弃用（无调用点，保留备查）：早期版本用它当"支撑面"，现在统一走 TopAt / SupportBelow
        // public int FloorAt(int x, int z)
        // {
        //     return HeightAt(x, z);
        // }

        // 可站立顶面：地形 + 现存墙，再加上该格往上叠的箱子 / 角色（叠罗汉）。
        // 走每列最高缓存（移动时高频调用）；SupportBelow / HasThingAbove 是冷路径，仍用扫描。
        public int TopAt(int x, int z)
        {
            if (!InXZ(x, z)) return 0;
            int top = HeightAt(x, z);
            int k = Index(x, z);
            if (_colBoxMax[k] + 1 > top) top = _colBoxMax[k] + 1;
            if (_colActorMax[k] + 1 > top) top = _colActorMax[k] + 1;
            return top;
        }

        // 已弃用：改用 SupportBelow(x, z, y)。原来只排除"某个角色"，没排除它头顶那一坨，
        // 导致"从目标格倒推回自己脚下"时被自己头顶的箱子垫高 → 点击寻路误报不可达。
        // public int TopAtExcept(int x, int z, Int3 except) { ... }

        // 该格在高度 y 之上还有没有东西（箱子 / 角色）→ 有就推不动（重量 ≥ 2）
        public bool HasThingAbove(int x, int z, int y)
        {
            for (int i = 0; i < Boxes.Count; i++)
            {
                if (Boxes[i].pos.x == x && Boxes[i].pos.z == z && Boxes[i].pos.y > y) return true;
            }
            foreach (var a in _actors)
            {
                if (a.x == x && a.z == z && a.y > y) return true;
            }
            return false;
        }

        // 高度 y 之下、最高的支撑面。
        // 两处用法：① 箱子/角色下落时落到它上面；② "我脚下还剩什么"——高度 y 及以上的一切
        // 都当作"会跟着我一起移动的整体"整体排除（角色 + 它头顶的箱子/角色）。
        public int SupportBelow(int x, int z, int y)
        {
            if (!InXZ(x, z)) return 0;
            int s = HeightAt(x, z);
            for (int i = 0; i < Boxes.Count; i++)
            {
                var b = Boxes[i];
                if (b.pos.x == x && b.pos.z == z && b.pos.y + 1 <= y && b.pos.y + 1 > s) s = b.pos.y + 1;
            }
            foreach (var a in _actors)
            {
                if (a.x == x && a.z == z && a.y + 1 <= y && a.y + 1 > s) s = a.y + 1;
            }
            return s;
        }

        // 该格 y == 指定高度的箱子（"与自己同层正对着的那个"）；没有则 null。
        // 注意与下面的私有 bool BoxAtLevel 区分：那个只判"有没有"。
        public BoxState BoxStateAtLevel(int x, int z, int y)
        {
            for (int i = 0; i < Boxes.Count; i++)
            {
                var b = Boxes[i];
                if (b.pos.x == x && b.pos.z == z && b.pos.y == y) return b;
            }
            return null;
        }

        // 该格最上面的箱子（叠了多个时返回最高的那个）
        public BoxState BoxStateAtXZ(int x, int z)
        {
            BoxState best = null;
            for (int i = 0; i < Boxes.Count; i++)
            {
                var b = Boxes[i];
                if (b.pos.x != x || b.pos.z != z) continue;
                if (best == null || b.pos.y > best.pos.y) best = b;
            }
            return best;
        }

        // 坡（地形）：返回坡朝向（0=+X 1=+Z 2=-X 3=-Z），非坡返回 -1
        public int SlopeDirAt(int x, int z)
        {
            if (!InXZ(x, z)) return -1;
            return _slopeDir[Index(x, z)];
        }

        // 坡度箱：返回它的攀爬朝向（0..3），该格不是坡度箱则返回 -1
        public int SlopeBoxDirAt(int x, int z)
        {
            for (int i = 0; i < Boxes.Count; i++)
            {
                var b = Boxes[i];
                if (b.pos.x == x && b.pos.z == z) return b.dir;
            }
            return -1;
        }

        // 已弃用（无调用点，保留备查）：以下 6 个是早期"柱体模型"的查询接口，
        // 现在统一由 TopAt / SupportBelow / HasThingAbove / BoxStateAtXZ 提供。
        //
        // public string SurfaceAt(int x, int z)
        // {
        //     if (!InXZ(x, z)) return null;
        //     int i = Index(x, z);
        //     return _has[i] ? _surface[i] : _baseMaterial;
        // }
        //
        // public int WalkLevel(int x, int z)
        // {
        //     return HeightAt(x, z);
        // }
        //
        // public bool IsSolid(Int3 p)
        // {
        //     if (!InXZ(p.x, p.z)) return true;
        //     int h = HeightAt(p.x, p.z);
        //     if (h <= 0) return true;
        //     return p.y >= 0 && p.y < h;
        // }
        //
        // public bool IsStandable(Int3 p)
        // {
        //     if (!InXZ(p.x, p.z)) return false;
        //     return TopAt(p.x, p.z) == p.y;
        // }
        //
        // public bool HasBox(Int3 p)
        // {
        //     return _boxAt.ContainsKey(p);
        // }
        //
        // public BoxState GetBox(Int3 p)
        // {
        //     BoxState b;
        //     return _boxAt.TryGetValue(p, out b) ? b : null;
        // }

        public void MoveBox(BoxState box, Int3 to)
        {
            int oldK = InXZ(box.pos.x, box.pos.z) ? Index(box.pos.x, box.pos.z) : -1;

            _boxAt.Remove(box.pos);
            box.pos = to;
            _boxAt[to] = box;

            // 维护每列最高箱子：旧格可能变矮 → 重扫；新格取 max
            if (oldK >= 0) RefreshBoxColumn(oldK);
            if (InXZ(to.x, to.z))
            {
                int nk = Index(to.x, to.z);
                if (to.y > _colBoxMax[nk]) _colBoxMax[nk] = to.y;
            }
        }

        // 该格是否有一个"贴着地面"的箱子（叠在箱子/角色上面的不算归位）
        public bool HasGroundedBoxAt(int x, int z)
        {
            int ground = HeightAt(x, z);
            for (int i = 0; i < Boxes.Count; i++)
            {
                var b = Boxes[i];
                if (b.pos.x == x && b.pos.z == z && b.pos.y == ground) return true;
            }
            return false;
        }

        public bool IsSolved()
        {
            foreach (var m in Markers)
            {
                if (m.type != "target") continue;
                if (!HasGroundedBoxAt(m.pos.x, m.pos.z)) return false;
            }
            return true;
        }
    }
}
