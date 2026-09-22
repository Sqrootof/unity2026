using System.Collections.Generic;
using UnityEngine;

// 把关卡数据变成场景物体。
// 底面 + 显式地形统一按"逐块"合并成 chunk 网格（保留块间缝隙）；
// 物件/标记数量少，仍用独立物体。

namespace Sokoban3D.Framework
{
    public class LevelBuilder : MonoBehaviour
    {
        public TileTypeRegistry registry;
        public TextAsset levelFile;
        public float cellSize = 1f;
        public int chunkSize = 16;
        public float blockScale = 0.94f;   // 地形 / 墙
        public float objectSize = 0.7f;    // 物件（箱子）：正方体边长；浮在 1×1×1 格正中心
        public float markerScale = 0.87f;  // 出生点 / 抵达点等标记
        public bool flatColors = false;     // 预览用：无光照纯色
        public bool hideSpawnMarker = false; // 主菜单：不画出生点底座（关卡内正常画）

        public GridModel Model { get; private set; }
        public LevelData Data { get; private set; }
        public Transform Root { get; private set; }
        public readonly List<BoxView> BoxViews = new List<BoxView>();

        readonly List<Mesh> _tempMeshes = new List<Mesh>();
        readonly List<LockView> _lockViews = new List<LockView>();
        class LockView { public string color; public int x; public int z; public GameObject go; }
        Dictionary<string, Material> _matCache;
        Dictionary<Color, Material> _colorMats;
        static Mesh _cubeMesh;

        struct Col
        {
            public int x;
            public int z;
            public int top;
            public string type;
            public bool slope;   // 顶部 1 格削成斜面
            public int dir;      // 仅坡用：坡朝向 0=+X 1=+Z 2=-X 3=-Z
        }

        public Vector3 CellToWorld(Int3 p)
        {
            return new Vector3(p.x * cellSize, p.y * cellSize, p.z * cellSize);
        }

        public void Build()
        {
            if (levelFile == null)
            {
// [已注释]                 Debug.LogError("[LevelBuilder] 没有指定关卡文件");
                return;
            }
            BuildFromData(LevelIO.FromJson(levelFile.text));
        }

        public void BuildFromData(LevelData data)
        {
            Clear();

            Data = data;
            Model = new GridModel(data);

            Root = new GameObject("LevelRoot").transform;
            Root.SetParent(transform, false);

            _matCache = new Dictionary<string, Material>();
            _colorMats = new Dictionary<Color, Material>();
            BuildTerrain(data);
            foreach (var m in data.markers)
            {
                if (m.type == "button") SpawnButton(m);
                else if (m.type == "unlock_wall") SpawnLockWall(m);
                // 出生点不再画游玩态标记（角色本身就是标记）；hideSpawnMarker 已弃用
                else if (m.type == "spawn") { }
                // 出生点 / 抵达点：高度取模型实时地形高，避免数据里过期的 y
                else SpawnStatic(m, new Int3(m.pos.x, Model.TerrainHeightAt(m.pos.x, m.pos.z), m.pos.z));
            }
            RefreshLocks(Model);

            for (int i = 0; i < data.objects.Count; i++)
            {
                var o = data.objects[i];
                var def = registry != null ? registry.Get(o.type) : null;
                bool slopeBox = o.type == "slope_box";
                var go = CreateVisual(def, o.type, o.pos, o.dir);

                var view = go.AddComponent<BoxView>();
                // 坡度箱的锚点在箱子底面（楔形网格基准在底面），其余还是"格中心"
                view.Init(Model.Boxes[i], cellSize, PlaceholderLift(def, slopeBox));
                BoxViews.Add(view);
            }
        }

        public void Clear()
        {
            if (Root != null)
            {
                if (Application.isPlaying) Destroy(Root.gameObject);
                else DestroyImmediate(Root.gameObject);
            }

            for (int i = 0; i < _tempMeshes.Count; i++)
            {
                var mesh = _tempMeshes[i];
                if (mesh == null) continue;
                if (Application.isPlaying) Destroy(mesh);
                else DestroyImmediate(mesh);
            }

            _tempMeshes.Clear();
            _lockViews.Clear();
            BoxViews.Clear();
            Model = null;
            Root = null;
        }

        // ---------- 地形：底面 + 显式地形，逐块合并 ----------

        void BuildTerrain(LevelData data)
        {
            int w = data.size.x;
            int d = data.size.z;
            if (w <= 0 || d <= 0) return;

            var explicitSet = new Dictionary<long, TerrainEntry>();
            for (int i = 0; i < data.terrain.Count; i++)
            {
                var t = data.terrain[i];
                if (t.pos.x < 0 || t.pos.x >= w || t.pos.z < 0 || t.pos.z >= d) continue;
                explicitSet[Key(t.pos.x, t.pos.z)] = t;
            }

            int cs2 = Mathf.Max(4, chunkSize);
            int cxs = Mathf.Max(1, (w + cs2 - 1) / cs2);

            var byChunk = new Dictionary<int, List<Col>>();

            for (int x = 0; x < w; x++)
            {
                for (int z = 0; z < d; z++)
                {
                    Col col;
                    TerrainEntry e;
                    if (explicitSet.TryGetValue(Key(x, z), out e))
                    {
                        if (e.type == "void") continue; // 挖空的格子不生成
                        col = new Col { x = x, z = z, top = e.pos.y, type = e.type, slope = e.slope, dir = e.dir };
                    }
                    else
                    {
                        if (data.baseHeight <= 0) continue;
                        col = new Col { x = x, z = z, top = data.baseHeight - 1, type = data.baseMaterial };
                    }

                    int key = (x / cs2) + (z / cs2) * cxs;
                    List<Col> list;
                    if (!byChunk.TryGetValue(key, out list))
                    {
                        list = new List<Col>();
                        byChunk[key] = list;
                    }
                    list.Add(col);
                }
            }

            foreach (var kv in byChunk) BuildChunk(kv.Value);
        }

        void BuildChunk(List<Col> cols)
        {
            var byType = new Dictionary<string, List<Col>>();
            for (int i = 0; i < cols.Count; i++)
            {
                var c = cols[i];
                List<Col> l;
                if (!byType.TryGetValue(c.type, out l))
                {
                    l = new List<Col>();
                    byType[c.type] = l;
                }
                l.Add(c);
            }

            foreach (var tg in byType) BuildTypeMesh(tg.Key, tg.Value);
        }

        void BuildTypeMesh(string typeId, List<Col> cols)
        {
            // 每"层"单独一个立方体（长宽高统一 = cellSize * blockScale）：层与层之间留缝，高度一眼可数。
            var combines = new List<CombineInstance>();

            for (int i = 0; i < cols.Count; i++)
            {
                var c = cols[i];

                if (c.slope)
                {
                    // 坡 = 下方 top 个立方体 + 顶部 1 格楔形
                    for (int k = 0; k < c.top; k++) AddBlockCube(combines, c.x, k, c.z);

                    combines.Add(new CombineInstance
                    {
                        mesh = SlopeMesh(),
                        transform = Matrix4x4.TRS(
                            new Vector3(c.x * cellSize, (c.top + (1f - blockScale) * 0.5f) * cellSize, c.z * cellSize),
                            Quaternion.Euler(0f, SlopeDir.Yaw(c.dir), 0f),
                            new Vector3(cellSize * blockScale, cellSize * blockScale, cellSize * blockScale))
                    });
                    continue;
                }

                int levels = c.top + 1;   // 柱高 = 层数（每层一个立方体）
                for (int k = 0; k < levels; k++) AddBlockCube(combines, c.x, k, c.z);
            }

            var mesh = new Mesh();
            mesh.CombineMeshes(combines.ToArray(), true, true);
            mesh.RecalculateBounds();
            _tempMeshes.Add(mesh);

            var go = new GameObject("TerrainChunk " + typeId);
            go.transform.SetParent(Root, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = MaterialFor(typeId);
            go.AddComponent<MeshCollider>().sharedMesh = mesh;   // 供点击射线判定
        }

        // 加一个"层"立方体（第 level 层，0 起）：长宽高都用 cellSize * blockScale → 立方体 + 层间留缝
        void AddBlockCube(List<CombineInstance> list, int x, int level, int z)
        {
            list.Add(new CombineInstance
            {
                mesh = CubeMesh(),
                transform = Matrix4x4.TRS(
                    new Vector3(x * cellSize, (level + 0.5f) * cellSize, z * cellSize),
                    Quaternion.identity,
                    new Vector3(cellSize * blockScale, cellSize * blockScale, cellSize * blockScale))
            });
        }

        static long Key(int x, int z)
        {
            return ((long)x << 32) ^ (uint)z;
        }

        Material MaterialFor(string typeId)
        {
            Material mat;
            if (_matCache != null && _matCache.TryGetValue(typeId, out mat)) return mat;

            var def = registry != null ? registry.Get(typeId) : null;
            if (!flatColors && def != null && def.surfaceMaterial != null)
            {
                mat = def.surfaceMaterial;
            }
            else
            {
                Shader sh = flatColors ? Shader.Find("Unlit/Color") : Shader.Find("Standard");
                if (sh == null) sh = Shader.Find("Standard");
                if (sh == null) sh = Shader.Find("Diffuse");
                mat = new Material(sh);
                mat.color = def != null ? def.color : Color.magenta;
            }

            if (_matCache != null) _matCache[typeId] = mat;
            return mat;
        }

        // 单位坡块（本地：+X = 上坡前进方向，y 0~1，footprint 1×1 居中）：
        // 底面 100%，顶面沿 +X 只保留 25%（直角梯形棱柱）
        static Mesh _slopeMesh;

        static Mesh SlopeMesh()
        {
            if (_slopeMesh != null) return _slopeMesh;

            const float h = 0.5f;
            const float topBack = 0.25f;   // 顶面靠 +X 的 25% 平顶

            var c = new Vector3[]
            {
                new Vector3(-h, 0f, -h),   // 0
                new Vector3( h, 0f, -h),   // 1
                new Vector3( h, 0f,  h),   // 2
                new Vector3(-h, 0f,  h),   // 3
                new Vector3( h, 1f, -h),   // 4
                new Vector3( h, 1f,  h),   // 5
                new Vector3(topBack, 1f, -h),   // 6
                new Vector3(topBack, 1f,  h)    // 7
            };

            // 每个三角形独立顶点 → 法线按面计算（硬边），否则共享顶点会把法线平均掉、看起来像糊了一层
            var tri = new int[]
            {
                0, 2, 3,   0, 1, 2,     // 底
                4, 6, 7,   4, 7, 5,     // 顶
                0, 7, 6,   0, 3, 7,     // 坡面
                1, 4, 5,   1, 5, 2,     // +X 侧立面
                0, 4, 1,   0, 6, 4,     // -Z 侧梯形
                3, 2, 5,   3, 5, 7      // +Z 侧梯形
            };

            var verts = new Vector3[tri.Length];
            var idx = new int[tri.Length];
            for (int i = 0; i < tri.Length; i++)
            {
                verts[i] = c[tri[i]];
                idx[i] = i;
            }

            var mesh = new Mesh();
            mesh.name = "SlopeWedge";
            mesh.vertices = verts;
            mesh.triangles = idx;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            _slopeMesh = mesh;
            return _slopeMesh;
        }

        static Mesh CubeMesh()
        {
            if (_cubeMesh != null) return _cubeMesh;

            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _cubeMesh = go.GetComponent<MeshFilter>().sharedMesh;
            go.SetActive(false);
            if (Application.isPlaying) Destroy(go);
            else DestroyImmediate(go);
            return _cubeMesh;
        }

        // ---------- 标记 / 物件 ----------

        // 静态标记（出生点 / 抵达点）：
        //   spawn  → 按出生点编号（player）取 SpawnColors 上色
        //   target → 游玩态用"空心方框"；color 非空时取 MechanismColors 上色（主菜单入口按进度变色）
        void SpawnStatic(MarkerEntry m, Int3 pos)
        {
            var def = registry != null ? registry.Get(m.type) : null;

            var go = m.type == "target" ? CreateTargetFrame(def, pos) : CreateVisual(def, m.type, pos);
            if (go == null) return;

            Material mat = null;
            if (m.type == "spawn" && m.player > 0) mat = ColorMat(SpawnColors.Get(m.player));
            else if (!string.IsNullOrEmpty(m.color)) mat = ColorMat(MechanismColors.Get(m.color));
            if (mat == null) return;

            var rends = go.GetComponentsInChildren<Renderer>();
            for (int i = 0; i < rends.Length; i++) rends[i].sharedMaterial = mat;
        }

        // 抵达点（游玩态）：空心方框 —— 4 根细条围一圈、中间挖空；高度与原来的薄板一致
        GameObject CreateTargetFrame(TileTypeDefinition def, Int3 pos)
        {
            float cs = cellSize;
            float outer = cs * markerScale;
            float hh = cs * (def != null ? Mathf.Max(0.05f, def.placeholderHeight) : 0.12f);
            float t = Mathf.Max(0.08f * cs, hh);              // 条宽

            var root = new GameObject("target " + pos);
            root.transform.SetParent(Root, false);
            root.transform.localPosition = CellToWorld(pos) + PlaceholderLift(def);

            float mid = (outer - t) * 0.5f;
            float side = outer - t * 2f;
            AddBar(root.transform, new Vector3(0f, 0f, mid), new Vector3(outer, hh, t));
            AddBar(root.transform, new Vector3(0f, 0f, -mid), new Vector3(outer, hh, t));
            AddBar(root.transform, new Vector3(mid, 0f, 0f), new Vector3(t, hh, side));
            AddBar(root.transform, new Vector3(-mid, 0f, 0f), new Vector3(t, hh, side));
            return root;
        }

        void AddBar(Transform parent, Vector3 localPos, Vector3 size)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "bar";
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = size;

            var r = go.GetComponent<Renderer>();
            if (r != null) r.sharedMaterial = MaterialFor("target");
        }

        GameObject CreateVisual(TileTypeDefinition def, string typeId, Int3 pos, int dir = 0)
        {
            GameObject go;
            bool slopeBox = typeId == "slope_box" && (def == null || def.prefab == null);

            if (def != null && def.prefab != null)
            {
                go = Instantiate(def.prefab, Root);
            }
            else if (slopeBox)
            {
                // 坡度箱 = 普通箱子（0.7 立方、浮在格中心），只是顶面削到 25%；
                // 楔形网格基准在底面，所以锚点抬 box 的"底面"那一档（见 PlaceholderLift 的 slopeBox 分支）
                var mesh = SlopeMesh();
                go = new GameObject("slope_box " + pos);
                go.transform.SetParent(Root, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                go.AddComponent<MeshRenderer>().sharedMaterial = MaterialFor(typeId);
                go.AddComponent<MeshCollider>().sharedMesh = mesh;   // 点击射线
                go.transform.localScale = new Vector3(cellSize * objectSize, cellSize * objectSize, cellSize * objectSize);
                go.transform.localRotation = Quaternion.Euler(0f, SlopeDir.Yaw(dir), 0f);
            }
            else
            {
                go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.transform.SetParent(Root, false);

                bool isMarker = def != null && def.storeKind == "marker";
                if (isMarker)
                {
                    float h = def != null ? Mathf.Max(0.05f, def.placeholderHeight) : 1f;
                    go.transform.localScale = new Vector3(cellSize * markerScale, cellSize * h, cellSize * markerScale);
                }
                else
                {
                    // 物件（箱子）：边长 objectSize 的正方体，浮在 1×1×1 格正中央
                    go.transform.localScale = new Vector3(cellSize * objectSize, cellSize * objectSize, cellSize * objectSize);
                }

                var rend = go.GetComponent<Renderer>();
                if (rend != null) rend.sharedMaterial = MaterialFor(typeId);
                // 保留自带 Collider：点击射线要按可视碰撞体判定
            }

            go.name = typeId + " " + pos;
            go.transform.localPosition = CellToWorld(pos) + PlaceholderLift(def, slopeBox);
            return go;
        }

        // 按钮：球心落在地表高度上，下半埋进方块 → 露出半球（直径 0.35）
        void SpawnButton(MarkerEntry m)
        {
            float y = Model.TerrainHeightAt(m.pos.x, m.pos.z) * cellSize;
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "button " + m.pos;
            go.transform.SetParent(Root, false);
            float d = 0.35f * cellSize;
            go.transform.localScale = new Vector3(d, d, d);
            go.transform.localPosition = new Vector3(m.pos.x * cellSize, y, m.pos.z * cellSize);
            var r = go.GetComponent<Renderer>();
            if (r != null) r.sharedMaterial = ColorMat(MechanismColors.Get(m.color));
        }

        // 可解锁墙：圆柱（直径 0.9，高 = 配置高度），叠在地形之上
        void SpawnLockWall(MarkerEntry m)
        {
            int wallH = Mathf.Max(1, m.height);
            int terrainH = Model.TerrainHeightAt(m.pos.x, m.pos.z);
            if (terrainH < 0) terrainH = 0;

            float h = wallH * cellSize;

            var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = "lock_wall " + m.pos;
            go.transform.SetParent(Root, false);
            go.transform.localScale = new Vector3(0.9f * cellSize, h * 0.5f, 0.9f * cellSize);
            go.transform.localPosition = new Vector3(m.pos.x * cellSize, terrainH * cellSize + h * 0.5f, m.pos.z * cellSize);

            var r = go.GetComponent<Renderer>();
            if (r != null) r.sharedMaterial = ColorMat(MechanismColors.Get(m.color));

            _lockViews.Add(new LockView { color = m.color, x = m.pos.x, z = m.pos.z, go = go });
        }

        // 按模型的可解锁墙状态显隐
        public void RefreshLocks(GridModel model)
        {
            for (int i = 0; i < _lockViews.Count; i++)
            {
                var v = _lockViews[i];
                if (v.go == null) continue;
                bool present = model == null || model.IsWallPresent(v.x, v.z, v.color);
                v.go.SetActive(present);
            }
        }

        // 供外部（如角色）取一个纯色材质，避免用到 Unity 内置默认材质（打包可能被剥离）
        public Material SolidMaterial(Color c)
        {
            return ColorMat(c);
        }

        Material ColorMat(Color c)
        {
            Material mat;
            if (_colorMats != null && _colorMats.TryGetValue(c, out mat)) return mat;

            var sh = Shader.Find("Standard");
            if (sh == null) sh = Shader.Find("Diffuse");
            mat = new Material(sh);
            mat.color = c;
            if (_colorMats != null) _colorMats[c] = mat;
            return mat;
        }

        Vector3 PlaceholderLift(TileTypeDefinition def, bool slopeBox = false)
        {
            if (def != null && def.prefab != null && !slopeBox) return Vector3.zero;

            // 坡度箱：楔形网格基准在底面（不是中心），锚点抬到箱子的底面高度（0.5 格心 - 半个边长）
            if (slopeBox) return new Vector3(0f, cellSize * (0.5f - objectSize * 0.5f), 0f);

            // 物件（箱子）：抬到 1×1×1 格正中心（底距下方棱柱 0.5 - 边长/2）
            if (def != null && def.storeKind != "marker")
                return new Vector3(0f, cellSize * 0.5f, 0f);

            // 标记：薄板按自身高度抬一半
            float h = def != null ? Mathf.Max(0.05f, def.placeholderHeight) : 1f;
            return new Vector3(0f, cellSize * h * 0.5f, 0f);
        }
    }
}
