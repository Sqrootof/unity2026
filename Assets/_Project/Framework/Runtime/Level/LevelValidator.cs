using System.Collections.Generic;
using UnityEngine;

// 关卡结构校验：不依赖编辑器，纯逻辑。编辑器与以后的 CI 都能用。

namespace Sokoban3D.Framework
{
    public enum LevelIssueType { Error, Warning, Info }

    public class LevelIssue
    {
        public LevelIssueType type;
        public string message;
        public bool hasCell;
        public Int3 cell;
    }

    // 分级约定（2026-09 定）：
    //   Error   = 编辑器根本摆不出来的结构性错误（越界 / 重复 / 负高度 / 断档 / 独占冲突…），出现即数据坏了
    //   Warning = 玩法或编号问题（会"玩不了"或"掉材质"），值得修但不阻塞
    //   Info    = 只影响观感 / 通关无关的提示
    public static class LevelValidator
    {
        // 编辑器侧的上限（与调色板 clamp 保持一致）；手改 json 超了在这里拦
        const int MaxBlockHeight = 10;   // 柱高 1~10
        const int MaxBaseHeight = 10;    // 底面高度 0~10
        const int MaxWallHeight = 9;     // 可解锁墙高度 1~9
        const int MaxStackLayers = 9;    // 一格最多叠 9 个可叠加机关

        public static List<LevelIssue> Validate(LevelData data, TileTypeRegistry registry = null)
        {
            var issues = new List<LevelIssue>();
            if (data == null)
            {
                issues.Add(new LevelIssue { type = LevelIssueType.Error, message = "关卡数据为空" });
                return issues;
            }

            int sx = data.size.x;
            int sz = data.size.z;

            if (sx < 1 || sz < 1)
            {
                issues.Add(new LevelIssue { type = LevelIssueType.Error, message = "关卡长 / 宽必须 ≥ 1（当前 " + sx + " × " + sz + "）" });
            }
            if (data.baseHeight < 0 || data.baseHeight > MaxBaseHeight)
            {
                issues.Add(new LevelIssue { type = LevelIssueType.Error, message = "底面高度超出范围 0~" + MaxBaseHeight + "（当前 " + data.baseHeight + "）" });
            }

            bool Known(string id)
            {
                if (registry == null) return true;             // 没传注册表就跳过"未知类型"检查
                return !string.IsNullOrEmpty(id) && registry.Get(id) != null;
            }

            var allTerrain = new HashSet<long>();
            var solidTerrain = new HashSet<long>();

            for (int i = 0; i < data.terrain.Count; i++)
            {
                var t = data.terrain[i];
                if (t.pos.x < 0 || t.pos.x >= sx || t.pos.z < 0 || t.pos.z >= sz)
                {
                    issues.Add(Cell(LevelIssueType.Error, "地形越界", t.pos));
                    continue;
                }

                long k = Key(t.pos.x, t.pos.z);
                if (!allTerrain.Add(k))
                {
                    issues.Add(Cell(LevelIssueType.Error, "同一格有多个地形", t.pos));
                }
                if (t.type != "void") solidTerrain.Add(k);

                // "void" 是显式虚空标记（挖洞用），不是材质 → 不参与"材质是否注册"的检查
                if (t.type != "void")
                {
                    if (string.IsNullOrEmpty(t.type))
                    {
                        issues.Add(Cell(LevelIssueType.Error, "地形缺少材质类型", t.pos));
                    }
                    else if (!Known(t.type))
                    {
                        issues.Add(Cell(LevelIssueType.Warning, "地形材质未在类型注册表里：" + t.type, t.pos));
                    }
                }

                if (t.pos.y < 0)
                {
                    issues.Add(Cell(LevelIssueType.Error, "地形高度为负", t.pos));
                }
                else if (t.pos.y + 1 > MaxBlockHeight)
                {
                    issues.Add(Cell(LevelIssueType.Error, "柱高超出编辑器上限 " + MaxBlockHeight + "（当前 " + (t.pos.y + 1) + "）", t.pos));
                }

                // 坡：朝向 0~3（柱高下限就是通用的 1，不再单独要求 ≥2）
                if (t.slope)
                {
                    if (t.dir < 0 || t.dir > 3)
                    {
                        issues.Add(Cell(LevelIssueType.Error, "坡朝向非法", t.pos));
                    }
                }
            }

            // 关卡名：只影响展示，给个提示（"提示为空"属常规，不报）
            if (string.IsNullOrEmpty(data.name))
            {
                issues.Add(new LevelIssue { type = LevelIssueType.Info, message = "关卡名称为空" });
            }

            CheckMechanisms(data, issues, sx, sz, Known);

            // 出生点
            var spawns = new List<MarkerEntry>();
            for (int i = 0; i < data.markers.Count; i++)
            {
                if (data.markers[i].type == "spawn") spawns.Add(data.markers[i]);
            }

            // 出生点：玩法 / 编号类 → Warning（玩不了或颜色对不上，但不阻塞）
            if (spawns.Count == 0)
            {
                issues.Add(new LevelIssue { type = LevelIssueType.Warning, message = "没有出生点" });
            }
            else
            {
                var seen = new HashSet<int>();
                for (int i = 0; i < spawns.Count; i++)
                {
                    int idx = spawns[i].player;
                    if (idx < 1 || idx > SpawnColors.Count)
                    {
                        issues.Add(Cell(LevelIssueType.Warning,
                            "出生点编号越界（应为 1~" + SpawnColors.Count + "）：" + idx, spawns[i].pos));
                        continue;
                    }
                    if (!seen.Add(idx))
                    {
                        issues.Add(Cell(LevelIssueType.Warning, "出生点编号重复：" + idx, spawns[i].pos));
                    }
                }
            }

            // 箱子 / 抵达点
            int boxes = 0, targets = 0;
            for (int i = 0; i < data.objects.Count; i++)
            {
                // 坡度箱也是箱子（能压抵达点），一起算
                string ot = data.objects[i].type;
                if (ot == "box" || ot == "slope_box") boxes++;
            }
            for (int i = 0; i < data.markers.Count; i++)
            {
                if (data.markers[i].type == "target") targets++;
            }

            // 玩法类 → Warning
            if (boxes < targets)
            {
                issues.Add(new LevelIssue
                {
                    type = LevelIssueType.Warning,
                    message = "箱子数(" + boxes + ") 少于抵达点数(" + targets + ")"
                });
            }
            if (targets == 0)
            {
                issues.Add(new LevelIssue { type = LevelIssueType.Warning, message = "没有抵达点" });
            }

            // 机制颜色配套
            var buttonColors = new HashSet<string>();
            var lockColors = new HashSet<string>();
            for (int i = 0; i < data.markers.Count; i++)
            {
                var m = data.markers[i];
                if (m.type == "button") buttonColors.Add(m.color);
                else if (m.type == "unlock_wall") lockColors.Add(m.color);
            }

            // 颜色配套：基本不影响通关（那面墙就是块普通墙）→ 提示
            foreach (var c in buttonColors)
            {
                if (!lockColors.Contains(c))
                {
                    issues.Add(new LevelIssue { type = LevelIssueType.Info, message = "解锁按钮(颜色" + c + ")没有对应的可解锁墙" });
                }
            }
            foreach (var c in lockColors)
            {
                if (!buttonColors.Contains(c))
                {
                    issues.Add(new LevelIssue { type = LevelIssueType.Info, message = "可解锁墙(颜色" + c + ")没有对应的解锁按钮" });
                }
            }

            return issues;
        }

        // 机关分类（与编辑器的放置规则一一对应）
        //   标记类 = 抵达点 / 按钮：高 0、只贴地、每格限 1 个
        //   独占类 = 可破坏墙：只贴地，且同格不能有任何其它机关
        //   可叠加类 = 出生点 / 箱子 / 坡度箱：从地面高起依次 +1（可叠放）
        static string MechKind(string type)
        {
            if (type == "target" || type == "button") return "marker";
            if (type == "unlock_wall") return "exclusive";
            return "stackable";
        }

        static void CheckMechanisms(LevelData data, List<LevelIssue> issues, int sx, int sz, System.Func<string, bool> known)
        {
            // 每格地面高（显式地形优先，否则隐含底面；虚空 = 0）
            var ground = new Dictionary<long, int>();
            for (int i = 0; i < data.terrain.Count; i++)
            {
                var t = data.terrain[i];
                if (t.pos.x < 0 || t.pos.x >= sx || t.pos.z < 0 || t.pos.z >= sz) continue;
                ground[Key(t.pos.x, t.pos.z)] = (t.type == "void") ? 0 : (t.pos.y + 1);
            }

            int GroundAt(int x, int z)
            {
                int g;
                if (ground.TryGetValue(Key(x, z), out g)) return g;
                return data.baseHeight > 0 ? data.baseHeight : 0;
            }

            // 按格收集
            var slots = new Dictionary<long, List<(int y, string kind, Int3 pos)>>();
            void Push(Int3 p, string kind)
            {
                long k = Key(p.x, p.z);
                List<(int, string, Int3)> l;
                if (!slots.TryGetValue(k, out l)) { l = new List<(int, string, Int3)>(); slots[k] = l; }
                l.Add((p.y, kind, p));
            }

            for (int i = 0; i < data.objects.Count; i++)
            {
                var o = data.objects[i];
                if (o.pos.x < 0 || o.pos.x >= sx || o.pos.z < 0 || o.pos.z >= sz)
                {
                    issues.Add(Cell(LevelIssueType.Error, "机关越界（" + o.type + "）", o.pos));
                    continue;
                }
                if (o.type == "slope_box" && (o.dir < 0 || o.dir > 3))
                {
                    issues.Add(Cell(LevelIssueType.Error, "坡度箱朝向非法", o.pos));
                }
                if (string.IsNullOrEmpty(o.type))
                {
                    issues.Add(Cell(LevelIssueType.Error, "物件缺少类型", o.pos));
                }
                else if (!known(o.type))
                {
                    issues.Add(Cell(LevelIssueType.Warning, "物件类型未在类型注册表里：" + o.type, o.pos));
                }
                if (o.pos.y < 0)
                {
                    issues.Add(Cell(LevelIssueType.Error, "物件高度为负", o.pos));
                }
                Push(o.pos, "stackable");
            }

            for (int i = 0; i < data.markers.Count; i++)
            {
                var m = data.markers[i];
                if (m.pos.x < 0 || m.pos.x >= sx || m.pos.z < 0 || m.pos.z >= sz)
                {
                    issues.Add(Cell(LevelIssueType.Error, "机关越界（" + m.type + "）", m.pos));
                    continue;
                }
                if (string.IsNullOrEmpty(m.type))
                {
                    issues.Add(Cell(LevelIssueType.Error, "机关缺少类型", m.pos));
                }
                else if (!known(m.type))
                {
                    issues.Add(Cell(LevelIssueType.Warning, "机关类型未在类型注册表里：" + m.type, m.pos));
                }
                if (m.pos.y < 0)
                {
                    issues.Add(Cell(LevelIssueType.Error, "机关高度为负", m.pos));
                }
                if (m.type == "unlock_wall" && (m.height < 1 || m.height > MaxWallHeight))
                {
                    issues.Add(Cell(LevelIssueType.Error, "可解锁墙高度超出编辑器范围 1~" + MaxWallHeight + "（当前 " + m.height + "）", m.pos));
                }
                Push(m.pos, MechKind(m.type));
            }

            foreach (var kv in slots)
            {
                var list = kv.Value;
                int x = list[0].pos.x;
                int z = list[0].pos.z;
                int g = GroundAt(x, z);

                if (g <= 0)
                {
                    issues.Add(Cell(LevelIssueType.Error, "机关悬空（该格是虚空，没有支撑）", list[0].pos));
                    continue;
                }

                int exclusive = 0, marker = 0, stackable = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i].kind == "exclusive") exclusive++;
                    else if (list[i].kind == "marker") marker++;
                    else stackable++;
                }

                // 独占类：整格只能有它一个
                if (exclusive > 0 && list.Count > 1)
                {
                    issues.Add(Cell(LevelIssueType.Error, "可破坏墙不能和其它机关同格", list[0].pos));
                    continue;
                }

                // 标记类：每格限 1 个、且必须贴地
                if (marker > 1)
                {
                    issues.Add(Cell(LevelIssueType.Error, "同一格有多个标记，每格限 1 个", list[0].pos));
                }
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i].kind == "marker" && list[i].y != g)
                    {
                        issues.Add(Cell(LevelIssueType.Error, "标记必须贴地", list[i].pos));
                    }
                }

                // 可叠加类：从地面高起依次 +1（不连续/重复说明数据坏了）
                var ys = new List<int>();
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i].kind == "stackable") ys.Add(list[i].y);
                }
                ys.Sort();
                for (int i = 0; i < ys.Count; i++)
                {
                    if (ys[i] != g + i)
                    {
                        issues.Add(Cell(LevelIssueType.Error, "叠放高度不连续", list[0].pos));
                        break;
                    }
                }
                if (ys.Count > MaxStackLayers)
                {
                    issues.Add(Cell(LevelIssueType.Error, "一格最多叠 " + MaxStackLayers + " 个可叠加机关", list[0].pos));
                }
            }
        }

        static long Key(int x, int z)
        {
            return ((long)x << 32) ^ (uint)z;
        }

        static LevelIssue Cell(LevelIssueType type, string msg, Int3 c)
        {
            return new LevelIssue { type = type, message = msg, hasCell = true, cell = c };
        }
    }
}
