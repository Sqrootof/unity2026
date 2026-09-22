using System.Collections.Generic;
using TMPro;
using UnityEngine;

// 关卡总控：搭关卡、生成玩家、处理输入与规则、判胜、撤销、重置。

namespace Sokoban3D.Framework
{
    public class LevelManager : MonoBehaviour
    {
        public LevelBuilder builder;
        public float moveDuration = 0.12f;
        public float pushDuration = 0.24f;
        public float fallDuration = 0.18f;   // 从高柱走到更低的柱顶（掉落）
        public float holdDelay = 0.28f;   // 按住多久才开始连续移动（低于此值单击只走一格）
        public Transform cameraTransform;
        public CameraController cameraController;
        public LevelCatalog catalog;
        public bool buildMenuOnStart = true;   // 启动先进主菜单（菜单本身也是一个推箱子场景）
        public GridModel Model { get; private set; }
        public int Steps { get; private set; }
        // 只用"步数"一个指标（只有 WASD 四个操作）→ 推数相关逻辑全部注释
        // public int Pushes { get; private set; }
        public bool IsSolved { get { return _solved; } }
        public int LevelIndex { get { return _levelIndex; } }
        public bool IsMenu { get; private set; }
        public int MenuLevelCount { get; private set; }
        public Int3 PlayerCell { get { return _playerCell; } }
        public bool CanUndo { get { return _history.Count > 0; } }
        public string CurrentLevelTitle { get { return builder != null && builder.Data != null ? builder.Data.name : ""; } }

        public int TargetTotal
        {
            get
            {
                if (Model == null) return 0;
                int n = 0;
                for (int i = 0; i < Model.Markers.Count; i++)
                {
                    if (Model.Markers[i].type == "target") n++;
                }
                return n;
            }
        }

        public int TargetsDone
        {
            get
            {
                if (Model == null) return 0;
                int n = 0;
                for (int i = 0; i < Model.Markers.Count; i++)
                {
                    var m = Model.Markers[i];
                    if (m.type == "target" && Model.HasGroundedBoxAt(m.pos.x, m.pos.z)) n++;
                }
                return n;
            }
        }

        public bool IsOrthographic { get { return cameraController != null && cameraController.orthographic; } }

        // ---- 评分逻辑已注释：求解只在编辑器里用，运行时不再算最优步数 ----
        // int _optSteps = -1;
        // public bool HasOptimal { get { return _optSteps >= 0; } }
        // public int OptimalSteps { get { return _optSteps; } }

        public void ToggleProjection()
        {
            if (cameraController != null) cameraController.ToggleProjection();
        }

        public void ResetCameraView()
        {
            if (cameraController != null) cameraController.ResetView();
        }

        // 顺时针 / 逆时针 90°（+1 / -1）
        public void RotateCameraStep(int dir)
        {
            if (cameraController != null) cameraController.RotateStep(dir);
        }

        // ---------- 窗口模式 ----------
        // 只动"全屏模式"这一项：全屏窗口 ⇄ 窗口化。分辨率交给外部（Player Settings / 玩家）控制，这里不碰。
        // 已弃用（按你的要求全部作废）：
        // const int WindowedW = 1600;
        // const int WindowedH = 900;
        // ... 切窗口化时设 1600x900、切全屏时设显示器原生分辨率、以及最小尺寸限制 ...

        public bool IsFullscreenWindow { get { return Screen.fullScreenMode != FullScreenMode.Windowed; } }

        public void ToggleWindowMode()
        {
            if (IsFullscreenWindow)
            {
                // 切回窗口化：还原"上次切全屏之前"的窗口尺寸；没记过就用 1600x900 兜底
                int w = SaveSystem.WindowedW > 0 ? SaveSystem.WindowedW : 1600;
                int h = SaveSystem.WindowedH > 0 ? SaveSystem.WindowedH : 900;
                Screen.SetResolution(w, h, FullScreenMode.Windowed);
            }
            else
            {
                // 切全屏窗口：① 先记住当前窗口尺寸（写本地存档）② 再用显示器数据适配
                if (SaveSystem.RememberWindowedSize(Screen.width, Screen.height)) SaveSystem.Save();
                Screen.SetResolution(Display.main.systemWidth, Display.main.systemHeight, FullScreenMode.FullScreenWindow);
            }
        }

        // 已弃用：原先想在"窗口化"时强制最小尺寸 480x270。
        // 实测 Unity 的窗口没有 min size 机制（每帧 SetResolution 夹尺寸不起作用），全部注释掉。
        // int _lastClampW, _lastClampH;
        //
        // void ClampWindowedSize()
        // {
        //     if (Screen.fullScreenMode != FullScreenMode.Windowed) return;
        //     if (Screen.width >= MinWinW && Screen.height >= MinWinH) return;
        //
        //     int w = Mathf.Max(MinWinW, Screen.width);
        //     int h = Mathf.Max(MinWinH, Screen.height);
        //     if (w == _lastClampW && h == _lastClampH) return;
        //
        //     _lastClampW = w;
        //     _lastClampH = h;
        //     Screen.SetResolution(w, h, FullScreenMode.Windowed);
        // }

        // 通关时算一次最优步数——已注释（求解只保留在编辑器）
        // void ComputeOptimal()
        // {
        //     if (_optSteps >= 0 || IsMenu || builder == null || builder.Data == null) return;
        //     int s;
        //     var r = LevelSolver.Solve(builder.Data, 2000000, out s, out _);
        //     if (r == SolveResult.Solved) _optSteps = s;
        // }

        public void QuitGame()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
        public bool HasNextLevel { get { return catalog != null && _levelIndex + 1 < catalog.Count; } }
        public string CurrentLevelName { get { return builder != null && builder.levelFile != null ? builder.levelFile.name : "?"; } }
        public float CellSize { get { return builder != null ? builder.cellSize : 1f; } }

        public Vector3 CellToWorld(Int3 p)
        {
            return builder != null ? builder.CellToWorld(p) : Vector3.zero;
        }

        // 每一步的状态快照，用于逐步撤销（多角色：所有角色位置）
        class Snapshot
        {
            public readonly List<Int3> players = new List<Int3>();
            public int active;       // 撤销要连"当前操控的是哪个角色"一起还原
            public bool solved;
            public int steps;
            // public int pushes;   // 推数已弃用
            public readonly List<Int3> boxes = new List<Int3>();
        }

        // 一个角色（来自某个出生点编号）
        class Character
        {
            public int index;      // 出生点编号 1..N
            public Int3 cell;      // 脚下格
            public GridMover mover;
            public GameObject mark;     // 脚下"当前操控"底座（薄扁方块）
            public Transform tr;
        }

        readonly List<BoxView> _boxViews = new List<BoxView>();
        readonly List<Snapshot> _history = new List<Snapshot>();
        readonly HashSet<Int3> _reachVisited = new HashSet<Int3>();
        readonly Queue<Int3> _reachQueue = new Queue<Int3>();
        readonly List<Int3> _reachResult = new List<Int3>();
        static readonly Int3[] Dirs = { new Int3(1, 0, 0), new Int3(-1, 0, 0), new Int3(0, 0, 1), new Int3(0, 0, -1) };

        readonly List<Character> _chars = new List<Character>();
        int _active;   // _chars 里的下标

        Character Act { get { return (_active >= 0 && _active < _chars.Count) ? _chars[_active] : null; } }

        // 以下三个继续沿用旧名，指"当前操控角色"，把改动面压到最小
        Int3 _playerCell
        {
            get { return Act != null ? Act.cell : default(Int3); }
            set { if (Act != null) Act.cell = value; }
        }
        GridMover _playerMover { get { return Act != null ? Act.mover : null; } }
        Transform _playerTransform { get { return Act != null ? Act.tr : null; } }

        int _levelIndex;
        Int3 _heldDir;
        float _holdTime;
        bool _holding;
        bool _busy;
        bool _solved;

        readonly List<Int3> _path = new List<Int3>();
        readonly Dictionary<Int3, Int3> _pathPrev = new Dictionary<Int3, Int3>();
        readonly Queue<Int3> _pathQueue = new Queue<Int3>();
        int _pathIndex;
        bool _autoWalking;
        Int3 _walkGoal;
        readonly HashSet<int> _wasOnTarget = new HashSet<int>();
        readonly List<Int3> _actorBuf = new List<Int3>();

        // 主菜单双击进入：第一次点的是入口 → 记下关卡序号，短时间内再点一下直接进入
        int _pendingMenuLevel = -1;
        float _pendingMenuTime;
        const float DoubleClickTime = 0.3f;
        // 点击反馈标记（× 不可达 / ◎ 可达）：出现后 1s 上浮 1 格并渐隐
        class FloatMark
        {
            public TextMeshPro text;
            public Vector3 basePos;
            public float start;
        }
        FloatMark _failMark;
        FloatMark _okMark;
        const float ClickFailDuration = 1f;   // 出现后 1s
        const float ClickFailRise = 2f;       // 上浮 2 格（仍在 1s 内走完）

        void Start()
        {
            SaveSystem.Load();   // 开游戏读一次存档（进内存缓存）

            // 关卡改为从 Resources/Levels 动态读取，目录资产只是壳；没有就现造一个，保证后续调用不为空
            if (catalog == null) catalog = ScriptableObject.CreateInstance<LevelCatalog>();

            if (GetComponent<LevelHud>() == null) gameObject.AddComponent<LevelHud>();
            if (GetComponent<ReachHighlighter>() == null) gameObject.AddComponent<ReachHighlighter>();
            if (GetComponent<Sfx>() == null) gameObject.AddComponent<Sfx>();         // 音效接口（场景里已有则用它的）
            if (GetComponent<HintView>() == null) gameObject.AddComponent<HintView>(); // 关卡提示（世界空间文字）
            if (builder == null) builder = GetComponent<LevelBuilder>();
            if (cameraController == null && Camera.main != null) cameraController = Camera.main.GetComponent<CameraController>();
            if (cameraController != null) cameraTransform = cameraController.transform;
            else if (cameraTransform == null && Camera.main != null) cameraTransform = Camera.main.transform;

            // 有目录 → 先进主菜单；否则退回直接加载第一关
            if (buildMenuOnStart && catalog != null && catalog.Count > 0)
            {
                BuildMenu();
                return;
            }

            if (catalog != null && catalog.Count > 0)
            {
                _levelIndex = 0;
                ApplyLevelFile();
            }

            Build();
            LogLevel();
        }

        void ApplyLevelFile()
        {
            var asset = catalog.Get(_levelIndex);
            if (asset != null && builder != null) builder.levelFile = asset;
        }

        void LogLevel()
        {
            string name = builder != null && builder.levelFile != null ? builder.levelFile.name : "?";
// [已注释]             Debug.Log("[LevelManager] 关卡 " + (_levelIndex + 1) + "/" + (catalog != null ? catalog.Count : 1) + " : " + name);
        }

        public void LoadLevel(int index)
        {
            if (catalog == null || catalog.Count == 0) return;
            Sfx.Play(SfxId.EnterLevel);
            _levelIndex = Mathf.Clamp(index, 0, catalog.Count - 1);
            ApplyLevelFile();
            Build();
            LogLevel();
        }

        // 主菜单场景：宽 = 关卡数 + 1，z=2。
        // 最左列(x=0)只有出生点；从第 1 列起，上排(z=1)从左到右是第 1 关 ~ 第 n 关的入口。
        public void BuildMenu() { BuildMenu(-1); }

        // focusLevelIndex >= 0 → 出生在该关入口的下方一格（从关卡返回时用）；否则出生在最左列
        public void BuildMenu(int focusLevelIndex)
        {
            if (builder == null) builder = GetComponent<LevelBuilder>();
            if (builder == null || catalog == null || catalog.Count == 0) return;

            int n = catalog.Count;
            var data = new LevelData();
            data.id = "menu";
            data.name = "主菜单";
            // 最左列(出生) + 各关入口列 + 最右空列 → 两端对称留白
            data.size = new Int3(n + 2, 3, 2);
            data.baseHeight = 1;
            data.baseMaterial = "gray_dark";   // 主菜单底面用深灰

            int spawnCol = 0;
            if (focusLevelIndex >= 0 && focusLevelIndex < n) spawnCol = focusLevelIndex + 1;   // 该关入口列
            data.markers.Add(new MarkerEntry { type = "spawn", pos = new Int3(spawnCol, 1, 0), player = 1 });

            for (int i = 0; i < n; i++)
            {
                // 入口在第 i+1 列（最左列留给出生点）；按存档上色：默认绿 / 已通关橙
                // （原来的"完美=黄"依赖评分，已注释）
                var asset = catalog.Get(i);
                string id = asset != null ? asset.name : "";
                string color = "";
                if (SaveSystem.IsCleared(id)) color = "2";

                data.markers.Add(new MarkerEntry { type = "target", pos = new Int3(i + 1, 1, 1), color = color });
            }

            MenuLevelCount = n;
            IsMenu = true;          // 先置位：SpawnPlayer 要据此决定加不加光标检测盒
            builder.hideSpawnMarker = true;   // 主菜单不画出生点底座
            BuildFromData(data);

// [已注释]             Debug.Log("[LevelManager] 主菜单：共 " + n + " 个入口，走到上排入口格按 F 进入对应关卡");
        }

        // 从关卡返回主菜单：出生在刚玩那关入口的下方一格
        public void ReturnToMenu()
        {
            BuildMenu(_levelIndex);
        }

        public void NextLevel()
        {
            if (HasNextLevel) LoadLevel(_levelIndex + 1);
// [已注释]             else Debug.Log("[LevelManager] 已是最后一关");
        }

        // 不推箱子的前提下，当前角色能走到的所有格子（含起点）
        public List<Int3> ComputeReachable()
        {
            _reachResult.Clear();
            if (Model == null) return _reachResult;

            _reachVisited.Clear();
            _reachQueue.Clear();
            _reachQueue.Enqueue(_playerCell);
            _reachVisited.Add(_playerCell);

            while (_reachQueue.Count > 0)
            {
                var c = _reachQueue.Dequeue();
                _reachResult.Add(c);

                for (int i = 0; i < Dirs.Length; i++)
                {
                    Int3 n;
                    if (!TryNeighbor(c, Dirs[i], out n)) continue;
                    if (_reachVisited.Contains(n)) continue;
                    _reachVisited.Add(n);
                    _reachQueue.Enqueue(n);
                }
            }
            return _reachResult;
        }

        public void Build()
        {
            if (builder == null)
            {
// [已注释]                 Debug.LogError("[LevelManager] 没有 LevelBuilder");
                return;
            }

            IsMenu = false;
            builder.hideSpawnMarker = false;   // 关卡内正常画出生点底座
            builder.Build();
            PostBuild();
        }

        // 用现成的数据搭一关（主菜单也走这里）
        public void BuildFromData(LevelData data)
        {
            if (builder == null || data == null)
            {
// [已注释]                 Debug.LogError("[LevelManager] 没有 LevelBuilder 或数据为空");
                return;
            }

            builder.BuildFromData(data);
            PostBuild();
        }

        void PostBuild()
        {
            Model = builder.Model;
            if (Model == null) return;

            _boxViews.Clear();
            _boxViews.AddRange(builder.BoxViews);
            foreach (var bv in _boxViews)
            {
                var m = bv.GetComponent<GridMover>();
                if (m != null) m.duration = moveDuration;
            }

            _history.Clear();
            Steps = 0;
            // Pushes = 0;
            // _optSteps = -1;
            // _optPushes = -1;
            _pendingMenuLevel = -1;
            _wasOnTarget.Clear();
            _autoWalking = false;
            _path.Clear();
            _pathIndex = 0;
            if (_failMark != null) _failMark.text.gameObject.SetActive(false);
            if (_okMark != null) _okMark.text.gameObject.SetActive(false);
            SpawnPlayer();
            _busy = false;
            _solved = false;
            RefreshWalls();
            RefreshBoxHints();
        }

        public void ResetLevel()
        {
            Sfx.Play(SfxId.Reset);
            Build();
// [已注释]             Debug.Log("[LevelManager] 重置");
        }

        // 每个出生点生成一个角色，按编号升序；默认操控编号最小的
        void SpawnPlayer()
        {
            _chars.Clear();

            var spawns = new List<MarkerEntry>();
            for (int i = 0; i < Model.Markers.Count; i++)
            {
                if (Model.Markers[i].type == "spawn") spawns.Add(Model.Markers[i]);
            }
            spawns.Sort((a, b) => a.player.CompareTo(b.player));

            float s = builder.cellSize;

            for (int i = 0; i < spawns.Count; i++)
            {
                int idx = spawns[i].player > 0 ? spawns[i].player : 1;

                var go = new GameObject("Player" + idx);          // 根：位置 = 脚下 + 0.5，scale = 1
                go.transform.SetParent(builder.Root, false);

                var visual = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                visual.name = "Visual";
                visual.transform.SetParent(go.transform, false);
                visual.transform.localScale = new Vector3(s * 0.8f, s * 0.5f, s * 0.8f);

                var vc = visual.GetComponent<Collider>();
                if (vc != null) Destroy(vc);

                // 显式给材质：CreatePrimitive 用的是 Unity 内置默认材质，打包可能被剥离（材质丢失）
                var rend = visual.GetComponent<Renderer>();
                if (rend != null) rend.sharedMaterial = builder.SolidMaterial(SpawnColors.Get(idx));

                // 光标检测盒：高 1 格（点击角色 = 切换操控）——只在关卡内加；
                // 主菜单里不加，点角色那格会直接命中地板（= 点脚下）
                if (!IsMenu)
                {
                    var box = go.AddComponent<BoxCollider>();
                    box.size = new Vector3(s * 0.8f, s * 0.5f, s * 0.8f);   // 高 0.5 格，从地面往上
                    box.center = new Vector3(0f, -s * 0.25f, 0f);           // 根在格中心(+0.5)，下移 0.25 → 覆盖 0~0.5

                    var pv = go.AddComponent<PlayerView>();
                    pv.index = idx;
                }

                // 脚下底座：和原来的出生点底座一样（薄扁方块、同角色颜色），只有"当前操控"那个显示。
                // 挂在角色根节点下 → 移动时跟着插值走；去掉 Collider，避免抢角色的点击判定。
                var markGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                markGo.name = "FootBase";
                var markCol = markGo.GetComponent<Collider>();
                if (markCol != null) Destroy(markCol);
                markGo.transform.SetParent(go.transform, false);

                // 注意：角色根节点在"格中心"（脚下 + 0.5 格），所以贴地要减掉半格再加自身半厚
                float mh = s * 0.10f;                                   // 厚度 0.1 格
                markGo.transform.localScale = new Vector3(s * 0.80f, mh, s * 0.80f);   // 边长 0.8 格
                markGo.transform.localPosition = new Vector3(0f, -s * 0.5f + mh * 0.5f, 0f);

                var markRend = markGo.GetComponent<Renderer>();
                if (markRend != null) markRend.sharedMaterial = builder.SolidMaterial(SpawnColors.Get(idx));

                var mover = go.AddComponent<GridMover>();
                mover.duration = moveDuration;

                var ch = new Character { index = idx, cell = spawns[i].pos, mover = mover, tr = go.transform, mark = markGo };
                mover.SnapTo(PlayerWorld(ch.cell));
                _chars.Add(ch);
            }

            _active = 0;
            RefreshActiveMark();
            if (cameraController != null && _playerTransform != null) cameraController.target = _playerTransform;
        }

        // 只显示"当前操控角色"脚下的底座
        void RefreshActiveMark()
        {
            for (int i = 0; i < _chars.Count; i++)
            {
                if (_chars[i].mark != null) _chars[i].mark.SetActive(i == _active);
            }
        }

        public int CharacterCount { get { return _chars.Count; } }
        public int ActiveIndex { get { return Act != null ? Act.index : 0; } }
        public bool IsMultiCharacter { get { return _chars.Count > 1; } }

        // 切换是否被允许：移动中 / 自动行走中 / 旋转视角中一律禁止（与 WASD 的保护一致）
        bool CanSwitch()
        {
            if (_busy) return false;
            if (_autoWalking) return false;
            if (cameraController != null && cameraController.IsRotating) return false;
            return true;
        }

        // Tab：切到"下一个更大的编号"，最大之后回到最小
        public bool SwitchToNextCharacter()
        {
            if (!IsMultiCharacter || !CanSwitch()) return false;

            int cur = ActiveIndex;
            int best = -1;
            for (int i = 0; i < _chars.Count; i++)
            {
                if (_chars[i].index > cur && (best < 0 || _chars[i].index < _chars[best].index)) best = i;
            }
            if (best < 0)
            {
                for (int i = 0; i < _chars.Count; i++)
                {
                    if (best < 0 || _chars[i].index < _chars[best].index) best = i;
                }
            }

            if (best < 0 || best == _active) return false;
            SetActive(best);
            return true;
        }

        // 点角色：切到该编号（点当前操控的无效）
        public bool SwitchToIndex(int index)
        {
            if (!CanSwitch()) return false;
            for (int i = 0; i < _chars.Count; i++)
            {
                if (_chars[i].index == index)
                {
                    if (i == _active) return false;
                    SetActive(i);
                    return true;
                }
            }
            return false;
        }

        void SetActive(int i)
        {
            // 切人算一次"完整操作"但不加步数 → 也压进撤销栈（快照里含 _active，撤销能切回去）
            _history.Add(Capture());

            _active = Mathf.Clamp(i, 0, _chars.Count - 1);
            _autoWalking = false;      // 切人时取消自动行走
            _holding = false;
            Sfx.Play(SfxId.Switch);
            if (cameraController != null && _playerTransform != null) cameraController.target = _playerTransform;
        }

        // 该格是否被"其他角色"占着（角色是实体，彼此阻挡）
        bool OtherCharAt(Int3 cell)
        {
            for (int i = 0; i < _chars.Count; i++)
            {
                if (i == _active) continue;
                if (_chars[i].cell.x == cell.x && _chars[i].cell.z == cell.z) return true;
            }
            return false;
        }

        Vector3 PlayerWorld(Int3 p)
        {
            return builder.CellToWorld(p) + new Vector3(0f, builder.cellSize * 0.5f, 0f);
        }

        void Update()
        {
            // 与是否在移动无关，必须每帧跑（否则移动时图标上浮会卡住）
            UpdateMark(_failMark);
            UpdateMark(_okMark);

            // 操控角色可能因为撤销 / 进关 / 重置而变（所有切换路径都过这里，免得漏）
            RefreshActiveMark();

            // ClampWindowedSize();   // 已弃用：窗口没有 min size 机制，实测无效

            // 主菜单双击进入：必须在 _busy 之前判（自动行走时 _busy 常为 true，鼠标按下会被吞掉）
            if (IsMenu && Input.GetMouseButtonDown(0) && TryDoubleClickEnter()) return;

            if (Input.GetKeyDown(KeyCode.Tab))
            {
                ToggleProjection();   // Tab = 切投影（透视 / 正交）
                return;
            }

            if (!IsMenu && Input.GetKeyDown(KeyCode.F))
            {
                SwitchToNextCharacter();   // F = 切换操控角色（主菜单里 F 是进入关卡）
                return;
            }

            if (_busy)
            {
                bool moving = _playerMover != null && _playerMover.IsMoving;
                if (moving || !BoxesIdle()) return;
                _busy = false;
            }

            if (IsMenu)
            {
                UpdateMenu();
                return;
            }

            if (Input.GetKeyDown(KeyCode.LeftBracket))
            {
                LoadLevel(_levelIndex - 1);
                return;
            }

            if (Input.GetKeyDown(KeyCode.RightBracket))
            {
                LoadLevel(_levelIndex + 1);
                return;
            }

            if (Input.GetKeyDown(KeyCode.P))
            {
                ResetLevel();
                return;
            }

            if (Input.GetKeyDown(KeyCode.R))
            {
                Undo();
                return;
            }

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                ReturnToMenu();   // 回主菜单（落回本关入口下方那格）
                return;
            }

            if (_solved)
            {
                if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Space))
                {
                    NextLevel();
                }
                return;
            }

            HandleMoveInput();
        }

        // 主菜单：走到上排入口格，按 F 进入对应关卡（上排第 i 格 = 第 i 关）
        void UpdateMenu()
        {
            if (Input.GetKeyDown(KeyCode.F) && TryEnterMenuLevel(_playerCell)) return;
            HandleMoveInput();
        }

        // 主菜单双击进入：第一次点的是入口，短时间内再点一下就进关（不看第二击落点）
        bool TryDoubleClickEnter()
        {
            if (_pendingMenuLevel < 0) return false;
            if (Time.time - _pendingMenuTime > DoubleClickTime)
            {
                _pendingMenuLevel = -1;
                return false;
            }

            int lv = _pendingMenuLevel;
            _pendingMenuLevel = -1;
            LoadLevel(lv);
            return true;
        }

        // 主菜单里：cell 是入口格就进入对应关卡，返回是否进入了
        bool TryEnterMenuLevel(Int3 cell)
        {
            if (!IsMenu || cell.z != 1) return false;

            int idx = cell.x - 1;   // 入口从第 1 列开始（x=0 是出生列）
            if (catalog == null || idx < 0 || idx >= catalog.Count) return false;

            LoadLevel(idx);
            return true;
        }

        // 移动输入（新方向立即走一格；同向按住超过 holdDelay 才连续步进；含点击寻路）
        void HandleMoveInput()
        {
            Int3 dir = ReadDirection();
            bool hasDir = !(dir.x == 0 && dir.y == 0 && dir.z == 0);

            if (!hasDir)
            {
                _holding = false;
                _holdTime = 0f;

                if (_autoWalking)
                {
                    StepAutoWalk();
                    return;
                }

                if (Input.GetMouseButtonDown(0)) TryClickMove();
                return;
            }

            _autoWalking = false;

            if (!_holding || dir.x != _heldDir.x || dir.y != _heldDir.y || dir.z != _heldDir.z)
            {
                _holding = true;
                _heldDir = dir;
                _holdTime = 0f;
                TryStep(dir);
                return;
            }

            _holdTime += Time.deltaTime;
            if (_holdTime >= holdDelay) TryStep(dir);
        }

        Int3 ReadDirection()
        {
            if (cameraController != null && cameraController.IsRotating) return new Int3(0, 0, 0);

            float h = 0f, v = 0f;
            if (Input.GetKey(KeyCode.W)) v += 1f;
            if (Input.GetKey(KeyCode.S)) v -= 1f;
            if (Input.GetKey(KeyCode.D)) h += 1f;
            if (Input.GetKey(KeyCode.A)) h -= 1f;
            if (h == 0f && v == 0f) return new Int3(0, 0, 0);

            Transform cam = cameraTransform != null ? cameraTransform : transform;
            Int3 fwd = SnapCardinal(cam.forward);
            Int3 right = SnapCardinal(cam.right);

            if (Mathf.Abs(v) >= Mathf.Abs(h) && v != 0f) return v > 0f ? fwd : new Int3(0, 0, 0) - fwd;
            return h > 0f ? right : new Int3(0, 0, 0) - right;
        }

        static Int3 SnapCardinal(Vector3 v)
        {
            if (Mathf.Abs(v.x) >= Mathf.Abs(v.z))
                return new Int3(v.x >= 0f ? 1 : -1, 0, 0);
            return new Int3(0, 0, v.z >= 0f ? 1 : -1);
        }

        // 点击地面自动走过去（不推箱；不可达则不动作）
        void TryClickMove()
        {
            var cam = cameraTransform != null ? cameraTransform.GetComponent<Camera>() : Camera.main;
            if (cam == null) return;

            // 用可视碰撞体判定点了哪个格子（地形块 / 箱子 / 可解锁墙都有 Collider）
            Ray ray = cam.ScreenPointToRay(Input.mousePosition);
            RaycastHit hit;
            if (!Physics.Raycast(ray, out hit, 1000f)) return;

            // 点到角色 → 切换操控（点当前操控的无效），不执行寻路
            var pv = hit.collider.GetComponentInParent<PlayerView>();
            if (pv != null)
            {
                if (pv.index != ActiveIndex) SwitchToIndex(pv.index);
                return;
            }

            Int3 cell = WorldToCell(hit.point);
            if (!Model.InXZ(cell.x, cell.z) || Model.TopAt(cell.x, cell.z) <= 0) return;

            if (cell.x == _playerCell.x && cell.z == _playerCell.z)
            {
                // 点自己所在格：主菜单里若站在入口格 → 进入该关（鼠标交互）
                TryEnterMenuLevel(_playerCell);
                return;
            }

            // 点到"上下左右 1 格"的格子：调键盘同一条路（上坡 / 推箱 / 走 / 掉），不自己另写一套
            {
                int dx = cell.x - _playerCell.x;
                int dz = cell.z - _playerCell.z;
                if (Mathf.Abs(dx) + Mathf.Abs(dz) == 1)
                {
                    _autoWalking = false;
                    if (TryStep(new Int3(dx, 0, dz))) return;
                    // 没动作 → 继续往下走寻路（不可达会给 × 反馈）
                }
            }

            // 不可达（例如只能掉下去、回不来）→ 红 ×；可达 → 白 ◎
            if (!BuildPath(_playerCell, cell))
            {
                Sfx.Play(SfxId.ClickFail);
                _failMark = EnsureMark(_failMark, "ClickFail");
                ShowMark(_failMark, cell, "×", new Color(0.95f, 0.25f, 0.25f));
                return;
            }

            Sfx.Play(SfxId.ClickOk);
            _okMark = EnsureMark(_okMark, "ClickOk");
            ShowMark(_okMark, cell, "◎", Color.white);

            // 主菜单：目标格是关卡入口 → 记下，短时间内再点一下就直接进关
            _pendingMenuLevel = -1;
            if (IsMenu && cell.z == 1 && cell.x >= 1 && cell.x <= MenuLevelCount)
            {
                _pendingMenuLevel = cell.x - 1;
                _pendingMenuTime = Time.time;
            }

            _walkGoal = cell;
            _pathIndex = 0;
            _autoWalking = true;
            StepAutoWalk();
        }

        void ShowMark(FloatMark m, Int3 cell, string glyph, Color color)
        {
            if (m == null) return;

            float cs = builder.cellSize;
            int top = Model.TopAt(cell.x, cell.z);
            m.basePos = new Vector3(cell.x * cs, top * cs + 0.03f, cell.z * cs);
            m.start = Time.time;
            m.text.transform.position = m.basePos;
            m.text.text = glyph;
            m.text.color = color;
            m.text.gameObject.SetActive(true);
        }

        void UpdateMark(FloatMark m)
        {
            if (m == null || !m.text.gameObject.activeSelf) return;

            float k = (Time.time - m.start) / ClickFailDuration;
            if (k >= 1f)
            {
                m.text.gameObject.SetActive(false);
                return;
            }

            m.text.transform.position = m.basePos + Vector3.up * (k * ClickFailRise);
            var c = m.text.color;
            c.a = 1f - k;
            m.text.color = c;
        }

        FloatMark EnsureMark(FloatMark m, string name)
        {
            if (m != null) return m;
            if (TMP_Settings.defaultFontAsset == null)
            {
// [已注释]                 Debug.LogWarning("[LevelManager] 未导入 TMP Essential Resources，无法显示点击标记");
                return null;
            }

            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);

            var t = go.AddComponent<TextMeshPro>();
            t.font = TMP_Settings.defaultFontAsset;
            t.fontSize = 8f;
            t.alignment = TextAlignmentOptions.Center;
            t.rectTransform.sizeDelta = new Vector2(1f, 1f);
            go.SetActive(false);
            return new FloatMark { text = t };
        }

        Int3 WorldToCell(Vector3 world)
        {
            Vector3 lp = builder.transform.InverseTransformPoint(world);
            float cs = builder.cellSize;
            int x = Mathf.RoundToInt(lp.x / cs);
            int z = Mathf.RoundToInt(lp.z / cs);
            return new Int3(x, Model.TopAt(x, z), z);
        }

        // BFS 最短路径，路径不含起点
        bool BuildPath(Int3 start, Int3 goal)
        {
            _path.Clear();
            if (start == goal) return false;

            _pathPrev.Clear();
            _pathQueue.Clear();
            _pathQueue.Enqueue(start);
            _pathPrev[start] = start;

            bool found = false;
            while (_pathQueue.Count > 0)
            {
                var c = _pathQueue.Dequeue();
                if (c == goal) { found = true; break; }

                for (int i = 0; i < Dirs.Length; i++)
                {
                    Int3 n;
                    if (!TryStepBack(c, Dirs[i], out n)) continue;
                    if (_pathPrev.ContainsKey(n)) continue;
                    _pathPrev[n] = c;
                    _pathQueue.Enqueue(n);
                }
            }

            if (!found) return false;

            var cur = goal;
            while (cur != start)
            {
                _path.Add(cur);
                cur = _pathPrev[cur];
            }
            _path.Reverse();
            return _path.Count > 0;
        }

        void StepAutoWalk()
        {
            if (!_autoWalking) return;
            if (_pathIndex >= _path.Count)
            {
                _autoWalking = false;
                return;
            }

            // 本帧最多：走一步，或重算一次再走一步
            for (int guard = 0; guard < 2; guard++)
            {
                if (_pathIndex >= _path.Count)
                {
                    _autoWalking = false;
                    return;
                }

                Int3 next = _path[_pathIndex];

                // 路径是提前算的，但可解锁墙会随玩家位置显隐 → 每步重新校验
                Int3 delta = next - _playerCell;
                Int3 dir = new Int3(
                    delta.x > 0 ? 1 : (delta.x < 0 ? -1 : 0),
                    0,
                    delta.z > 0 ? 1 : (delta.z < 0 ? -1 : 0));
                Int3 check;
                if ((dir.x == 0 && dir.z == 0) || !TryNeighbor(_playerCell, dir, out check) || check != next)
                {
                    // 原路径断了：按当前状态重算一次；还通就继续，彻底不通才停
                    if (!BuildPath(_playerCell, _walkGoal) || _path.Count == 0)
                    {
                        _autoWalking = false;
                        return;
                    }
                    _pathIndex = 0;
                    continue;
                }

                _pathIndex++;
                _history.Add(Capture());
                _playerMover.duration = next.y < _playerCell.y ? fallDuration : moveDuration;
                ApplyPlayerStep(next);
                return;
            }

            _autoWalking = false;
        }

        // 朝 dir 走一步：上坡 → 推箱 → 走 / 踩上 / 掉。
        // WASD 与"鼠标点击相邻格"都只调这一个函数，保证两种输入行为完全一致。
        // 返回是否发生了动作。
        bool TryStep(Int3 dir)
        {
            Int3 flat = _playerCell + dir;                 // 同层邻格（y 不变）
            if (!Model.InXZ(flat.x, flat.z)) return false;

            int py = _playerCell.y;
            int colTop = Model.TopAt(flat.x, flat.z);      // 整列顶（含箱子 / 墙 / 叠上去的箱子与角色）
            if (colTop <= 0) return false;                 // 虚空

            int dirIdx = SlopeDir.Index(dir);
            int groundTop = Model.HeightAt(flat.x, flat.z);        // 地形 + 墙（不含箱子/角色）
            int terrSlopeDir = Model.SlopeDirAt(flat.x, flat.z);   // 地形坡朝向
            BoxState boxAtMyLevel = Model.BoxStateAtLevel(flat.x, flat.z, py);   // 同层正对着的那个箱子

            // "坡顶上站着的箱子"：地形坡看它的坡顶，坡度箱看它自己的上一层
            BoxState boxOnTop = null;
            if (terrSlopeDir >= 0) boxOnTop = Model.BoxStateAtLevel(flat.x, flat.z, groundTop);
            else if (boxAtMyLevel != null && boxAtMyLevel.dir >= 0) boxOnTop = Model.BoxStateAtLevel(flat.x, flat.z, boxAtMyLevel.pos.y + 1);

            // "顺着坡进入"：地形坡的坡脚侧，或坡度箱的坡面侧
            bool alongTerrainSlope = terrSlopeDir >= 0 && terrSlopeDir == dirIdx && py == groundTop - 1;
            bool alongSlopeBox = boxAtMyLevel != null && boxAtMyLevel.dir >= 0 && boxAtMyLevel.dir == dirIdx;

            // ① 坡顶/坡度箱顶上站着箱子 + 顺着坡进入 → 继续把那个箱子往前推（推的是坡上那个，不是坡本身）
            if (boxOnTop != null && (alongTerrainSlope || alongSlopeBox)
                && !Model.HasThingAbove(flat.x, flat.z, boxOnTop.pos.y))
            {
                if (TryPushBoxAt(flat, dir, boxOnTop)) return true;
            }

            // ② 地形坡：坡脚 + 坡上没站箱子 → 上坡（落到坡顶）
            if (alongTerrainSlope && boxAtMyLevel == null && boxOnTop == null)
            {
                ClimbTo(flat, groundTop);
                return true;
            }

            // ③ 同层正对着的箱子：上面压着东西 → 不动；是坡度箱且坡面侧 → 上坡；否则推
            if (boxAtMyLevel != null)
            {
                if (Model.HasThingAbove(flat.x, flat.z, boxAtMyLevel.pos.y)) return false;
                if (boxAtMyLevel.dir >= 0 && boxAtMyLevel.dir == dirIdx)
                {
                    ClimbTo(flat, py + 1);
                    return true;
                }
                if (TryPushBoxAt(flat, dir, boxAtMyLevel)) return true;
            }

            // 别的角色挡路；只有"落到他头顶"才允许（叠罗汉）
            if (OtherCharAt(flat) && colTop > py) return false;

            // 更高（推不动 / 墙 / 叠得太高）→ 不动
            if (colTop > py) return false;

            // 齐平（含踩上箱子顶 / 墙顶 / 叠层的顶）或更低（掉下去）
            _history.Add(Capture());
            _playerMover.duration = colTop < py ? fallDuration : moveDuration;
            Sfx.Play(colTop < py ? SfxId.Fall : SfxId.Move);
            ApplyPlayerStep(new Int3(flat.x, colTop, flat.z));
            return true;
        }

        // 上坡（地形坡 / 坡度箱）：站到顶面
        void ClimbTo(Int3 flat, int top)
        {
            _history.Add(Capture());
            _playerMover.duration = moveDuration;
            Sfx.Play(SfxId.Move);
            ApplyPlayerStep(new Int3(flat.x, top, flat.z));
        }

        // 把 flat 处指定的箱子朝 dir 推一格；成功返回 true。
        // 注意：box 必须是"与玩家同层正对着的那个"（堆叠时不能拿整列最上面那个），由 TryStep 选好传进来。
        // 坡与普通箱子同规则：箱子也能上坡（沿坡朝向推 + 箱子与坡脚同高 → 上到坡顶），也照常掉落
        bool TryPushBoxAt(Int3 flat, Int3 dir, BoxState box)
        {
            if (box == null) return false;

            // 箱子上面还压着东西（箱子 / 角色）→ 重量 ≥ 2，推不动（TryStep 已判过，这里兜底）
            if (Model.HasThingAbove(flat.x, flat.z, box.pos.y)) return false;

            int slopeHere = Model.SlopeDirAt(flat.x, flat.z);
            bool boxOnSlope = slopeHere >= 0;

            // 常规：箱子底面与脚下齐平；
            // 特例：箱子站在"地形坡顶"或"坡度箱顶"（比玩家高 1 层），玩家在坡脚/坡面侧、顺着坡推
            if (box.pos.y != _playerCell.y)
            {
                bool viaTerrain = boxOnSlope && slopeHere == SlopeDir.Index(dir) && box.pos.y == _playerCell.y + 1;
                var below = Model.BoxStateAtLevel(flat.x, flat.z, _playerCell.y);
                bool viaSlopeBox = below != null && below.dir >= 0 && below.dir == SlopeDir.Index(dir)
                                   && box.pos.y == _playerCell.y + 1;
                if (!viaTerrain && !viaSlopeBox) return false;
            }

            Int3 beyond = flat + dir;
            if (!Model.InXZ(beyond.x, beyond.z)) return false;

            // 落点 = 该格"已有东西之上"（箱子叠箱子 / 落到角色头顶）；不能比箱子现在更高
            int boxToY;
            int slopeAhead = Model.SlopeDirAt(beyond.x, beyond.z);
            if (slopeAhead >= 0)
            {
                // 前方是坡：沿坡朝向 + 箱子与坡脚同高 → 推上坡顶（上坡）；
                // 其余情况按实心柱：箱子与坡顶等高 → 一样能推上去，更高则推不动
                int slopeTop = Model.TopAt(beyond.x, beyond.z);
                if (slopeAhead == SlopeDir.Index(dir) && box.pos.y == slopeTop - 1) boxToY = slopeTop;
                else if (slopeTop <= box.pos.y) boxToY = slopeTop;
                else return false;
            }
            else
            {
                int bTop = Model.TopAt(beyond.x, beyond.z);                        // 含该格已有的箱子/角色
                // 前方是**坡度箱**、且顺着它的坡面推（箱子与它同层、方向一致、它上面没压东西）
                // → 推上它自己的顶（和地形坡同理）
                var sbox = Model.BoxStateAtLevel(beyond.x, beyond.z, box.pos.y);
                if (sbox != null && sbox.dir >= 0 && sbox.dir == SlopeDir.Index(dir) && bTop == sbox.pos.y + 1)
                {
                    boxToY = sbox.pos.y + 1;
                }
                else
                {
                    boxToY = bTop;
                    if (boxToY <= 0) return false;                                 // 虚空
                    if (boxToY > box.pos.y) return false;                          // 更高推不动 / 撞墙
                }
            }

            // 落点确实被同高度箱子占着 → 推不动
            var occupant = Model.BoxStateAtXZ(beyond.x, beyond.z);
            if (occupant != null && occupant.pos.y == boxToY) return false;

            Int3 boxTo = new Int3(beyond.x, boxToY, beyond.z);
            int boxOldY = box.pos.y;               // 必须在 MoveBox 之前记下（下面"角色跟不跟着上"要用原高度）
            _history.Add(Capture());

            bool fell = boxTo.y < box.pos.y;
            _playerMover.duration = pushDuration;
            var bv = BoxViewOf(box);
            if (bv != null)
            {
                var bm = bv.GetComponent<GridMover>();
                if (bm != null) bm.duration = fell ? fallDuration : pushDuration;
            }
            Model.MoveBox(box, boxTo);
            if (bv != null) bv.Refresh();

            Sfx.Play(fell ? SfxId.Fall : SfxId.Push);

            // 玩家站进箱子原格；若箱子原本比玩家高一层（坡顶 / 坡度箱顶上的箱子）→ 玩家跟着上到那一层。
            // 注意用 boxOldY：箱子可能被推到更低处，box.pos.y 已经不是"它原来站的那层"了。
            Int3 playerTo = flat;
            if (boxOldY > _playerCell.y) playerTo = new Int3(flat.x, boxOldY, flat.z);
            ApplyPlayerStep(playerTo);
            return true;
        }

        // 从 from 朝 dir 走一步的落点（不含推箱）：顶面 <= 脚下即可（齐平走上去 / 更低掉下去）。
        // 供连续移动 / Shift 可达 / 点击寻路共用。
        bool TryNeighbor(Int3 from, Int3 dir, out Int3 next)
        {
            next = from;
            Int3 flat = from + dir;
            if (!Model.InXZ(flat.x, flat.z)) return false;

            // 目标格就是"当前操控角色脚下"时，只算它下面的支撑（角色 + 头顶那一坨是整体，会跟着走），
            // 否则从目标格倒推回自己脚下会被自己垫高 → TryStepBack 误判回不去 → 点击寻路报"不可达"
            int top = (flat.x == _playerCell.x && flat.z == _playerCell.z)
                ? Model.SupportBelow(flat.x, flat.z, _playerCell.y)
                : Model.TopAt(flat.x, flat.z);
            if (top <= 0) return false;                    // 虚空

            // 坡：沿坡脚方向 + 与坡脚同高 → 上坡（落到坡顶）
            // 其余情况（其它三面 / 高度不对 / 坡上有箱）走下面的常规规则按"实心柱"处理
            int dirIdx = SlopeDir.Index(dir);
            int groundTop = Model.HeightAt(flat.x, flat.z);
            int terrSlopeDir = Model.SlopeDirAt(flat.x, flat.z);
            var boxHere = Model.BoxStateAtLevel(flat.x, flat.z, from.y);   // 与玩家同层正对着的箱子

            // 地形坡：沿坡脚方向 + 与坡脚同高 + 坡上没站箱子（坡顶也不能有箱子）→ 上坡到坡顶
            if (terrSlopeDir >= 0 && terrSlopeDir == dirIdx && from.y == groundTop - 1 && boxHere == null
                && Model.BoxStateAtLevel(flat.x, flat.z, groundTop) == null)
            {
                next = new Int3(flat.x, groundTop, flat.z);
                return true;
            }

            // 坡度箱：与玩家同层、从坡面那一侧进入、且它上面没压东西 → 上坡到它自己的顶
            if (boxHere != null && boxHere.dir >= 0 && boxHere.dir == dirIdx
                && !Model.HasThingAbove(flat.x, flat.z, boxHere.pos.y))
            {
                next = new Int3(flat.x, from.y + 1, flat.z);
                return true;
            }

            // top 里已经含了该格的角色，所以"落到 top"就是落到他头顶（叠罗汉）；更高则去不了
            if (top > from.y) return false;

            next = new Int3(flat.x, top, flat.z);
            return true;
        }

        // 仅"可原路返回"的一步：走过去后，反向也能立刻走回来。
        // 下落这种单向移动不算（掉下去爬不回来）。用于点击自动寻路。
        bool TryStepBack(Int3 from, Int3 dir, out Int3 next)
        {
            next = from;
            if (!TryNeighbor(from, dir, out next)) return false;
            Int3 back;
            if (!TryNeighbor(next, new Int3(-dir.x, -dir.y, -dir.z), out back)) return false;
            return back == from;
        }

        void ApplyPlayerStep(Int3 to)
        {
            Int3 from = _playerCell;
            Int3 delta = new Int3(to.x - from.x, to.y - from.y, to.z - from.z);

            _playerCell = to;
            _playerMover.MoveTo(PlayerWorld(_playerCell));
            _busy = true;
            Steps++;

            // 头顶上叠着的箱子 / 角色随他一起走（"随最下面那个角色一同移动"）
            if (delta.x != 0 || delta.y != 0 || delta.z != 0) CarryStack(from, delta);

            if (IsButtonCell(_playerCell)) Sfx.Play(SfxId.Button);

            if (Model.IsSolved())
            {
                _solved = true;
                // ComputeOptimal();   // 评分逻辑已注释
                // 只在记录真正变好时写盘（通关后 R 再一步通关不会反复写）
                if (SaveSystem.RecordClear(CurrentLevelName, Steps)) SaveSystem.Save();

                Sfx.Play(SfxId.Win);
// [已注释]                 Debug.Log("[LevelManager] 通关！");
            }

            RefreshWalls();
            SettlePlayer();
            RefreshBoxHints();
        }

        // 把 from 这一格里"站在玩家上方"的箱子 / 角色一起挪 delta（叠罗汉跟着走）
        void CarryStack(Int3 from, Int3 delta)
        {
            for (int i = 0; i < Model.Boxes.Count; i++)
            {
                var b = Model.Boxes[i];
                if (b.pos.x != from.x || b.pos.z != from.z || b.pos.y <= from.y) continue;
                Model.MoveBox(b, new Int3(b.pos.x + delta.x, b.pos.y + delta.y, b.pos.z + delta.z));
                var bv = BoxViewOf(b);
                if (bv != null) bv.Refresh();
            }

            for (int i = 0; i < _chars.Count; i++)
            {
                var c = _chars[i];
                if (c.cell.x != from.x || c.cell.z != from.z || c.cell.y <= from.y) continue;
                c.cell = new Int3(c.cell.x + delta.x, c.cell.y + delta.y, c.cell.z + delta.z);
                if (c.mover != null) c.mover.MoveTo(PlayerWorld(c.cell));
            }
        }

        // 脚下的支撑没了（如可解锁墙消失）→ 掉到当前顶面
        void SettlePlayer()
        {
            if (Model == null) return;
            // 只算"脚下"的支撑：自己 + 头顶那一坨都当作会跟着走的整体排除
            int top = Model.SupportBelow(_playerCell.x, _playerCell.z, _playerCell.y);
            if (top <= 0 || top >= _playerCell.y) return;

            _playerCell = new Int3(_playerCell.x, top, _playerCell.z);
            _playerMover.duration = fallDuration;
            _playerMover.MoveTo(PlayerWorld(_playerCell));
            _busy = true;

            _actorBuf.Clear();
            for (int i = 0; i < _chars.Count; i++) _actorBuf.Add(_chars[i].cell);
            Model.SetActors(_actorBuf);
            if (builder != null) builder.RefreshLocks(Model);

            // 角色刚落了一层 → 站在它头上（以及因此失去支撑）的箱子要再结算一次，
            // 否则它们会停在旧高度浮空。顺序必须是"先箱子、后角色、再箱子"。
            SettleBoxes();
        }

        BoxView BoxViewOf(BoxState s)
        {
            for (int i = 0; i < _boxViews.Count; i++)
            {
                if (_boxViews[i].State == s) return _boxViews[i];
            }
            return null;
        }

        public void Undo()
        {
            if (_history.Count == 0) return;

            Sfx.Play(SfxId.Undo);
            _autoWalking = false;
            var s = _history[_history.Count - 1];
            _history.RemoveAt(_history.Count - 1);

            for (int i = 0; i < _chars.Count && i < s.players.Count; i++)
            {
                _chars[i].cell = s.players[i];
                _chars[i].mover.SnapTo(PlayerWorld(_chars[i].cell));
            }

            for (int i = 0; i < _boxViews.Count; i++)
            {
                Model.MoveBox(_boxViews[i].State, s.boxes[i]);
                _boxViews[i].Snap();
            }

            // 连"当前操控的是哪个角色"一起还原（切人不算动作，所以只在撤销时跟着回到当时那个）
            if (s.active >= 0 && s.active < _chars.Count) _active = s.active;

            _solved = s.solved;
            Steps = s.steps;   // 步数只按快照还原，不额外加减
            // Pushes = s.pushes;
            _busy = false;

            // 还原 _active 之后必须把相机重新指到它，否则镜头和当前操控角色会不是同一个
            if (cameraController != null && _playerTransform != null) cameraController.target = _playerTransform;

            RefreshWalls();
            RefreshBoxHints();
        }

        Snapshot Capture()
        {
            var s = new Snapshot();
            for (int i = 0; i < _chars.Count; i++) s.players.Add(_chars[i].cell);
            s.active = _active;
            s.solved = _solved;
            s.steps = Steps;
            // s.pushes = Pushes;
            for (int i = 0; i < _boxViews.Count; i++) s.boxes.Add(_boxViews[i].State.pos);
            return s;
        }

        // 用当前角色位置重算可解锁墙的显隐（箱子位置模型内部已知）
        void RefreshWalls()
        {
            if (Model == null) return;

            int before = CountPresentWalls();

            _actorBuf.Clear();
            for (int i = 0; i < _chars.Count; i++) _actorBuf.Add(_chars[i].cell);
            Model.SetActors(_actorBuf);

            // 箱子与角色互相可能踩着对方，交替结算到稳定：
            // 只结算"当前操控角色"是不够的 —— 墙消失时站在上面的其他角色也要落下来。
            for (int pass = 0; pass < 3; pass++)
            {
                SettleBoxes();
                if (!SettleCharacters()) break;

                // 角色落到新高度 → 重算占用（可能又影响墙的显隐）→ 下一轮再结算箱子
                _actorBuf.Clear();
                for (int i = 0; i < _chars.Count; i++) _actorBuf.Add(_chars[i].cell);
                Model.SetActors(_actorBuf);
            }

            if (builder != null) builder.RefreshLocks(Model);

            if (CountPresentWalls() < before) Sfx.Play(SfxId.Unlock);
        }

        int CountPresentWalls()
        {
            int n = 0;
            for (int i = 0; i < Model.Markers.Count; i++)
            {
                var m = Model.Markers[i];
                if (m.type == "unlock_wall" && Model.IsWallPresent(m.pos.x, m.pos.z, m.color)) n++;
            }
            return n;
        }

        // 所有角色一起结算下落（不只当前操控的那个）。返回是否有人动过。
        // 支撑面 = 地形/墙 + 该格下方最高支撑面（可能是箱子 / 其他角色的头顶）。
        bool SettleCharacters()
        {
            if (Model == null) return false;

            bool moved = false;
            for (int i = 0; i < _chars.Count; i++)
            {
                var c = _chars[i];
                int top = Model.SupportBelow(c.cell.x, c.cell.z, c.cell.y);
                if (top <= 0 || top >= c.cell.y) continue;

                c.cell = new Int3(c.cell.x, top, c.cell.z);
                if (c.mover != null)
                {
                    c.mover.duration = fallDuration;
                    c.mover.MoveTo(PlayerWorld(c.cell));
                }
                if (i == _active) _busy = true;   // 当前操控角色下落时锁一下输入，免得打断动画
                moved = true;
            }
            return moved;
        }

        // 箱子脚下的支撑没了（如可解锁墙消失）→ 掉到下方最高支撑面（可能是地形/箱子/角色头顶）
        void SettleBoxes()
        {
            // 从低到高结算，避免下面的箱子还没落下就把上面的接住
            for (int pass = 0; pass < 4; pass++)
            {
                bool moved = false;
                for (int i = 0; i < _boxViews.Count; i++)
                {
                    var b = _boxViews[i].State;
                    int f = Model.SupportBelow(b.pos.x, b.pos.z, b.pos.y);
                    if (f <= 0 || f >= b.pos.y) continue;

                    Model.MoveBox(b, new Int3(b.pos.x, f, b.pos.z));
                    var bm = _boxViews[i].GetComponent<GridMover>();
                    if (bm != null) bm.duration = fallDuration;
                    _boxViews[i].Refresh();
                    moved = true;
                }
                if (!moved) break;
            }
        }

        // 箱子在抵达点 → 变浅水蜜桃红（并播"抵达"音效）
        void RefreshBoxHints()
        {
            if (Model == null) return;

            for (int i = 0; i < _boxViews.Count; i++)
            {
                var st = _boxViews[i].State;
                // 只有"贴着地面"的箱子才算归位：叠在箱子/角色上面的不算
                bool on = Model.HasGroundedBoxAt(st.pos.x, st.pos.z) && IsTargetCell(st.pos);
                if (on && !_wasOnTarget.Contains(i)) Sfx.Play(SfxId.Target);
                _boxViews[i].SetOnTarget(on);
            }

            _wasOnTarget.Clear();
            for (int i = 0; i < _boxViews.Count; i++)
            {
                var st = _boxViews[i].State;
                if (Model.HasGroundedBoxAt(st.pos.x, st.pos.z) && IsTargetCell(st.pos)) _wasOnTarget.Add(i);
            }
        }

        bool IsButtonCell(Int3 c)
        {
            for (int i = 0; i < Model.Markers.Count; i++)
            {
                var m = Model.Markers[i];
                if (m.type == "button" && m.pos.x == c.x && m.pos.z == c.z) return true;
            }
            return false;
        }

        bool IsTargetCell(Int3 c)
        {
            for (int i = 0; i < Model.Markers.Count; i++)
            {
                var m = Model.Markers[i];
                if (m.type == "target" && m.pos == c) return true;
            }
            return false;
        }

        bool BoxesIdle()
        {
            for (int i = 0; i < _boxViews.Count; i++)
            {
                var m = _boxViews[i].GetComponent<GridMover>();
                if (m != null && m.IsMoving) return false;
            }
            return true;
        }
    }
}
