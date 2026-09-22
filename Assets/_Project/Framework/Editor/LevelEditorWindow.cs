using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

// 关卡编辑器 v1：调色板 + 网格绘制 + 放置/擦除 + JSON 存取。
// 打开：菜单 Sokoban3D / 关卡编辑器

namespace Sokoban3D.Framework.EditorTools
{
    public class LevelEditorWindow : EditorWindow
    {
        [SerializeField] TileTypeRegistry _registry;
        [SerializeField] float _cellSize = 1f;
        [SerializeField] string _category = "terrain";
        [SerializeField] ToolMode _mode = ToolMode.Paint;
        [SerializeField] int _blockHeight = 1;
        [SerializeField] string _blockMaterialId = "gray_light";
        [SerializeField] int _blockSlopeDir = 0;   // 坡朝向 0=+X 1=+Z 2=-X 3=-Z（与 TerrainEntry.dir 一致）
        [SerializeField] int _drawRadius = 48;
        [SerializeField] TerrainBrush _terrainBrush = TerrainBrush.Base;   // 默认：地形 / 底面
        [SerializeField] float _lineWidth = 2f;
        [SerializeField] int _mechColor = 1;
        [SerializeField] int _mechPlayer = 1;   // 出生点编号 1..SpawnColors.Count
        [SerializeField] int _mechHeight = 1;
        [SerializeField] int _mechDir = 0;      // 坡度箱坡面朝向 0=+X 1=+Z 2=-X 3=-Z

        public enum TerrainBrush { Base, Block, Slope }

        public const int MaxSize = 100;

        // 静态会话：关窗重开后未保存内容仍可恢复
        static LevelAsset s_asset;
        static string s_path;
        static bool s_dirty;
        static bool s_reopen;

        // 换关卡延后到下一帧 OnGUI 开头原子执行（先结束文本编辑，再换数据）
        static string s_pendingOpen;
        static bool s_pendingCreate;
        static bool s_pendingClose;    // 关闭当前关卡 → 回到关卡列表
        static int s_pendingLen, s_pendingWid;
        static bool s_hasSaved;
        static string s_saved;
        static readonly List<LevelData> s_undo = new List<LevelData>();
        static readonly List<LevelData> s_redo = new List<LevelData>();

        bool CanUndo { get { return s_undo.Count > 0; } }
        bool CanRedo { get { return s_redo.Count > 0; } }

        LevelAsset _asset { get { return s_asset; } set { s_asset = value; } }
        string _path { get { return s_path; } set { s_path = value; } }
        bool _dirty { get { return s_dirty; } set { s_dirty = value; } }

        readonly Dictionary<long, TerrainEntry> _cellIndex = new Dictionary<long, TerrainEntry>();
        readonly List<LevelIssue> _issues = new List<LevelIssue>();
        bool _solveTested;
        string _solveText;
        Vector2 _levelScroll;
        Vector2 _scroll;
        Vector2 _issueScroll;
        GUIStyle _errStyle, _warnStyle, _infoStyle;

        // Rect 已弃用（放置/擦除自带"拖动 = 矩形"）；保留枚举值以免旧序列化数据错位
        public enum ToolMode { Paint, Erase, Rect, Pick }

        TileTypeDefinition _brush;
        Int3 _rectStart;
        Int3 _rectEnd;
        bool _rectActive;

        [MenuItem("Sokoban3D/关卡编辑器")]
        public static void Open()
        {
            var w = GetWindow<LevelEditorWindow>("关卡编辑器");
            w.minSize = new Vector2(200f, 200f);
            w.Show();
        }

        void OnEnable()
        {
            SceneView.duringSceneGui += OnSceneGui;
        }

        void OnDisable()
        {
            SceneView.duringSceneGui -= OnSceneGui;
        }

        void OnDestroy()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            if (!_dirty) return;

            int r = EditorUtility.DisplayDialogComplex("未保存的改动",
                "关卡有未保存的改动，是否保存？", "保存", "不保存", "取消");
            if (r == 0) SaveLevel();
            else if (r == 2)
            {
                s_reopen = true;
                EditorApplication.delayCall += ReopenIfNeeded;
            }
        }

        static void ReopenIfNeeded()
        {
            if (!s_reopen) return;
            s_reopen = false;
            GetWindow<LevelEditorWindow>("关卡编辑器").Show();
        }

        void OnGUI()
        {
            // 换关卡：先失焦结束编辑（丢弃未提交输入）→ 切数据 → **立刻结束本帧**。
            // 结束本帧是为了绝不在"旧布局"上画新内容（那会报 control N's position in a group）。
            // 先失焦是因为 Delayed 输入框的"正在编辑文本"存在 Unity 共享 TextEditor 里，不清掉会串关。
            // 换关卡：只在 Layout 事件里做（Layout 就是重建布局表的那一趟，换完数据紧接着画的还是同一趟）
            if (Event.current != null && Event.current.type == EventType.Layout
                && (!string.IsNullOrEmpty(s_pendingOpen) || s_pendingCreate || s_pendingClose))
            {
                EndEditing();                              // ① 失焦：丢弃未提交输入

                if (s_pendingClose)                         // ② 切数据
                {
                    s_pendingClose = false;
                    ApplyCloseLevel();
                }
                else if (s_pendingCreate)
                {
                    s_pendingCreate = false;
                    ApplyCreateLevel(s_pendingLen, s_pendingWid);
                }
                else
                {
                    string p = s_pendingOpen;
                    s_pendingOpen = null;
                    if (!string.IsNullOrEmpty(p)) ApplyOpenLevelPath(p);
                }
            }

            // 校验结果只在 Layout 事件里重算：它决定"画几行控件"，
            // 若在两次 pass 之间（例如场景视图 OnSceneGui）被改，控件数就会对不上而报错。
            if (Event.current != null && Event.current.type == EventType.Layout) RefreshIssues();

            HandleSaveShortcut();
            EnsureRegistry();
            DrawToolbar();

            DrawRegistryField();
            DrawViewControls();

            if (_asset == null)
            {
                // 未选关卡：列表自己带滚动条并占满剩余高度（原来还有个固定高度和一条提示，都去掉了）
                DrawLevelList();
            }
            else
            {
                // 用 try/finally 包住：Delayed 输入框提交时会抛 ExitGUI 中断本帧，
                // 若此时滚动组没闭合，下一次 repaint 就会报 "control N's position in a group ..."。
                _scroll = EditorGUILayout.BeginScrollView(_scroll, false, false);
                try
                {
                    // 属性编辑：从属于"当前关卡"，换关卡时整块重建
                    DrawLevelProperties();

                    // 笔刷工具区：与关卡无关，换关卡保持原样
                    DrawBrushTools();
                }
                finally
                {
                    EditorGUILayout.EndScrollView();
                }
            }
        }

        static readonly string LevelsDir = "Assets/_Project/Resources/Levels";   // 放在 Resources 下，运行时动态读取

        void DrawToolbar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);

            // 用 DropdownButton + menu.DropDown(按钮矩形)：菜单会落在按钮正下方（和 Unity 工具栏一致）
            Rect rFile = GUILayoutUtility.GetRect(60f, EditorStyles.toolbarButton.fixedHeight);
            if (EditorGUI.DropdownButton(rFile, new GUIContent("文件 ▾"), FocusType.Keyboard, EditorStyles.toolbarButton))
                ShowFileMenu(rFile);

            Rect rEdit = GUILayoutUtility.GetRect(60f, EditorStyles.toolbarButton.fixedHeight);
            if (EditorGUI.DropdownButton(rEdit, new GUIContent("编辑 ▾"), FocusType.Keyboard, EditorStyles.toolbarButton))
                ShowEditMenu(rEdit);

            GUILayout.FlexibleSpace();
            if (_asset == null)
            {
                EditorGUILayout.LabelField("(未选取关卡)", EditorStyles.miniLabel);
            }
            else
            {
                string name = string.IsNullOrEmpty(_path) ? "(未保存)" : System.IO.Path.GetFileNameWithoutExtension(_path);
                EditorGUILayout.LabelField(name + (_dirty ? " *" : ""), EditorStyles.miniLabel);
            }
            EditorGUILayout.EndHorizontal();
        }

        // 结束当前输入框的编辑。用于"马上要抢走焦点"的操作（打开菜单 / 切关卡）：
        // Delayed 输入框在失焦时会抛 ExitGUI 中断本帧，若发生在 Layout 就会留下残布局 → repaint 报错。
        static void EndEditing()
        {
            GUIUtility.keyboardControl = 0;
            EditorGUIUtility.editingTextField = false;
        }

        // 一行"自画标签 + 无标签 DelayedIntField"。
        // Unity 的"拖标签左右滑动改数值"绑在输入框的 label 上，自己画标签就不会被误拖，
        // 数值只能靠输入或按上下方向键改。
        static int DelayedIntRow(string label, int value, float labelW = 96f)
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(label, GUILayout.Width(labelW));
            int v = EditorGUILayout.DelayedIntField(value);   // 无标签 → 撑满剩余宽度
            EditorGUILayout.EndHorizontal();
            return v;
        }

        // 同上，文本版（与"长/宽"那种输入框同宽）
        static string DelayedTextRow(string label, string value, float labelW = 96f)
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(label, GUILayout.Width(labelW));
            string v = EditorGUILayout.DelayedTextField(value);
            EditorGUILayout.EndHorizontal();
            return v;
        }

        void ShowFileMenu(Rect btn)
        {
            EndEditing();

            var menu = new GenericMenu();

            if (EditorApplication.isPlaying)
            {
                // 试玩中：不允许新建/打开关卡
                menu.AddDisabledItem(new GUIContent("新建...（试玩中）"));
                menu.AddDisabledItem(new GUIContent("打开（试玩中）"));
            }
            else
            {
                menu.AddItem(new GUIContent("新建..."), false, NewLevelDialog);

                var paths = LevelPaths();
                if (paths.Count == 0)
                {
                    menu.AddDisabledItem(new GUIContent("打开/(没有关卡)"));
                }
                else
                {
                    foreach (var p in paths)
                    {
                        string path = p;
                        string label = System.IO.Path.GetFileNameWithoutExtension(p);
                        menu.AddItem(new GUIContent("打开/" + label), _path == path, () =>
                        {
                            if (ConfirmDiscard()) OpenLevelPath(path);
                        });
                    }
                }
            }

            if (_asset == null)
            {
                menu.AddDisabledItem(new GUIContent("保存"));
                menu.AddDisabledItem(new GUIContent("另存..."));
                menu.AddDisabledItem(new GUIContent("关闭"));
            }
            else
            {
                menu.AddItem(new GUIContent("保存"), false, () => SaveLevel());
                menu.AddItem(new GUIContent("另存..."), false, () => SaveLevelAs());
                menu.AddSeparator("");
                menu.AddItem(new GUIContent("关闭"), false, () =>
                {
                    if (ConfirmDiscard()) CloseLevel();
                });

                // ---- 删除本关卡（二次确认；删完回关卡列表）----
                if (string.IsNullOrEmpty(_path))
                {
                    menu.AddDisabledItem(new GUIContent("删除本关卡"));   // 新建还没保存的，磁盘上没有文件
                }
                else
                {
                    string delPath = _path;
                    string delLabel = System.IO.Path.GetFileNameWithoutExtension(delPath);
                    menu.AddItem(new GUIContent("删除本关卡"), false, () =>
                    {
                        bool ok = EditorUtility.DisplayDialog(
                            "删除本关卡",
                            "确定删除关卡「" + delLabel + "」吗？\n\n文件：" + delPath + "\n\n此操作不可恢复。",
                            "删除", "取消");
                        if (!ok) return;

                        EndEditing();   // 抢焦点前先结束编辑，避免 Layout 被 ExitGUI 打断

                        if (!AssetDatabase.DeleteAsset(delPath))
                        {
                            Debug.LogError("[关卡编辑器] 删除失败：" + delPath);
                            return;
                        }

                        AssetDatabase.Refresh();
                        Debug.Log("[关卡编辑器] 已删除关卡：" + delLabel);
                        CloseLevel();   // 回到关卡列表（列表来自 AssetDatabase，会自动少掉这一关）
                    });
                }
            }

            // 直接传按钮矩形：菜单会落在按钮正下方（与 Unity 工具栏一致）
            menu.DropDown(btn);
        }

        void ShowEditMenu(Rect btn)
        {
            EndEditing();

            var menu = new GenericMenu();

            if (_asset == null || !CanUndo)
            {
                menu.AddDisabledItem(new GUIContent("撤销"));
            }
            else
            {
                menu.AddItem(new GUIContent("撤销"), false, DoUndo);
            }

            if (_asset == null || !CanRedo)
            {
                menu.AddDisabledItem(new GUIContent("重做"));
            }
            else
            {
                menu.AddItem(new GUIContent("重做"), false, DoRedo);
            }
            menu.AddSeparator("");

            if (_asset == null)
            {
                menu.AddDisabledItem(new GUIContent("校验"));
                menu.AddDisabledItem(new GUIContent("裁切外围虚空格"));
            }
            else
            {
                menu.AddItem(new GUIContent("校验"), false, () =>
                {
                    RefreshIssues();
                    Debug.Log("[关卡编辑器] 校验：共 " + _issues.Count + " 条");
                });
                menu.AddItem(new GUIContent("裁切外围虚空格"), false, TrimOuterVoid);

                // 顺序：加一列/行（+X +Z -X -Z）→ 删一列/行（+X +Z -X -Z）→ 对称与旋转
                menu.AddSeparator("");
                menu.AddItem(new GUIContent("在 +X 边加一列"), false, () => Edit(() => LevelOps.AddLine(_asset.data, 0)));
                menu.AddItem(new GUIContent("在 +Z 边加一行"), false, () => Edit(() => LevelOps.AddLine(_asset.data, 1)));
                menu.AddItem(new GUIContent("在 -X 边加一列"), false, () => Edit(() => LevelOps.AddLine(_asset.data, 2)));
                menu.AddItem(new GUIContent("在 -Z 边加一行"), false, () => Edit(() => LevelOps.AddLine(_asset.data, 3)));

                menu.AddSeparator("");
                menu.AddItem(new GUIContent("在 +X 边删一列"), false, () => Edit(() => LevelOps.RemoveLine(_asset.data, 0)));
                menu.AddItem(new GUIContent("在 +Z 边删一行"), false, () => Edit(() => LevelOps.RemoveLine(_asset.data, 1)));
                menu.AddItem(new GUIContent("在 -X 边删一列"), false, () => Edit(() => LevelOps.RemoveLine(_asset.data, 2)));
                menu.AddItem(new GUIContent("在 -Z 边删一行"), false, () => Edit(() => LevelOps.RemoveLine(_asset.data, 3)));

                menu.AddSeparator("");
                menu.AddItem(new GUIContent("沿 Z 轴对称翻转"), false, () => Edit(() => LevelOps.MirrorZAxis(_asset.data)));
                menu.AddItem(new GUIContent("沿 X 轴对称翻转"), false, () => Edit(() => LevelOps.MirrorXAxis(_asset.data)));
                menu.AddItem(new GUIContent("逆时针转 90°"), false, () => Edit(() => LevelOps.RotateCCW(_asset.data)));
                menu.AddItem(new GUIContent("顺时针转 90°"), false, () => Edit(() => LevelOps.RotateCW(_asset.data)));
            }

            // 直接传按钮矩形：菜单落在按钮正下方
            menu.DropDown(btn);
        }

        void DoUndo()
        {
            if (_asset == null || s_undo.Count == 0) return;

            s_redo.Add(Clone(_asset.data));
            _asset.data = s_undo[s_undo.Count - 1];
            s_undo.RemoveAt(s_undo.Count - 1);

            UpdateDirty();
            _solveTested = false;
            SceneView.RepaintAll();
        }

        void DoRedo()
        {
            if (_asset == null || s_redo.Count == 0) return;

            s_undo.Add(Clone(_asset.data));
            _asset.data = s_redo[s_redo.Count - 1];
            s_redo.RemoveAt(s_redo.Count - 1);

            UpdateDirty();
            _solveTested = false;
            SceneView.RepaintAll();
        }

        // 修改关卡数据统一走这里：无实际变化则不记录撤销、不置脏。
        // 每次改完都跑一次 ResyncHeights：可叠加机关自动"落地 + 顺位压实"（浮空 / 断档直接掉到地面）。
        void Edit(System.Action mutate)
        {
            if (_asset == null) return;

            var before = Clone(_asset.data);
            mutate();
            ResyncHeights(_asset.data);   // 结算：贴地 + 压实叠放（幂等，无变化时不会误记撤销）

            string afterJson = LevelIO.ToJson(_asset.data, false);
            if (afterJson == LevelIO.ToJson(before, false)) return;

            s_undo.Add(before);
            s_redo.Clear();
            UpdateDirty(afterJson);
            _solveTested = false;
            SceneView.RepaintAll();
        }

        void UpdateDirty()
        {
            if (_asset == null) { _dirty = false; return; }
            UpdateDirty(LevelIO.ToJson(_asset.data, false));
        }

        void UpdateDirty(string currentJson)
        {
            _dirty = !s_hasSaved || currentJson != s_saved;
        }

        static LevelData Clone(LevelData d)
        {
            return LevelIO.FromJson(LevelIO.ToJson(d, false));
        }

        void TrimOuterVoid()
        {
            if (_asset == null) return;

            bool changed = false;
            Edit(() => { changed = LevelOps.TrimOuterVoid(_asset.data); });

            Debug.Log(changed
                ? "[关卡编辑器] 已裁切外围虚空，尺寸变为 " + _asset.data.size.x + " x " + _asset.data.size.z
                : "[关卡编辑器] 没有可裁切的外围虚空");
        }

        List<string> LevelPaths()
        {
            var list = new List<string>();
            foreach (var g in AssetDatabase.FindAssets("t:TextAsset", new[] { LevelsDir }))
            {
                var p = AssetDatabase.GUIDToAssetPath(g);
                if (p.EndsWith(".json")) list.Add(p);
            }
            list.Sort(string.CompareOrdinal);
            return list;
        }

        void DrawLevelList()
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("关卡列表（" + LevelsDir + "）", EditorStyles.miniLabel);

            var paths = LevelPaths();
            // 占满窗口剩余高度（关卡多了直接在里面滚）
            _levelScroll = EditorGUILayout.BeginScrollView(_levelScroll, GUILayout.ExpandHeight(true));

            foreach (var p in paths)
            {
                bool current = _path == p;
                string label = System.IO.Path.GetFileNameWithoutExtension(p);
                if (GUILayout.Toggle(current, current ? label + "  ●" : label, "Button"))
                {
                    if (!current && !EditorApplication.isPlaying && ConfirmDiscard())
                    {
                        EndEditing();   // 抢焦点前先结束编辑，避免 Layout 被 ExitGUI 打断
                        OpenLevelPath(p);
                    }
                }
            }

            EditorGUILayout.EndScrollView();
        }

        bool ConfirmDiscard()
        {
            if (!_dirty) return true;

            int r = EditorUtility.DisplayDialogComplex("未保存的改动",
                "当前关卡有未保存的改动，是否保存？", "保存", "不保存", "取消");
            if (r == 0) return SaveLevel();
            if (r == 1) return true;
            return false;
        }

        // ---------- 校验 ----------

        void RefreshIssues()
        {
            _issues.Clear();
            if (_asset != null) _issues.AddRange(LevelValidator.Validate(_asset.data, _registry));
        }

        int CountErrors()
        {
            // 不改 _issues（避免在两次 pass 之间改变控件数量）
            var list = LevelValidator.Validate(_asset.data, _registry);
            int n = 0;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].type == LevelIssueType.Error) n++;
            }
            return n;
        }

        bool _styleBuilt;
        bool _styleProSkin;

        GUIStyle IssueStyle(LevelIssueType t)
        {
            // 缓存的 GUIStyle 会留着"旧皮肤"的 hover/focused 文字色（浅色皮肤下就是黑，看起来像整体变黑）
            // → 皮肤变了就重建，并且 hover/active/focused 也设成同色。
            if (!_styleBuilt || _styleProSkin != EditorGUIUtility.isProSkin)
            {
                _styleBuilt = true;
                _styleProSkin = EditorGUIUtility.isProSkin;

                _errStyle = MakeIssueStyle(new Color(1f, 0.42f, 0.42f));
                _warnStyle = MakeIssueStyle(new Color(1f, 0.80f, 0.30f));
                _infoStyle = MakeIssueStyle(new Color(0.70f, 0.80f, 1f));
            }

            if (t == LevelIssueType.Error) return _errStyle;
            if (t == LevelIssueType.Warning) return _warnStyle;
            return _infoStyle;
        }

        static GUIStyle MakeIssueStyle(Color c)
        {
            var s = new GUIStyle(EditorStyles.label);
            s.normal.textColor = c;
            s.hover.textColor = c;
            s.active.textColor = c;
            s.focused.textColor = c;
            s.onNormal.textColor = c;
            return s;
        }

        void DrawIssues()
        {
            // _issues 已在 OnGUI 的 Layout 事件里算好；这里只画，保证两次 pass 行数一致
            int errs = 0, warns = 0;
            for (int i = 0; i < _issues.Count; i++)
            {
                if (_issues[i].type == LevelIssueType.Error) errs++;
                else if (_issues[i].type == LevelIssueType.Warning) warns++;
            }

            EditorGUILayout.Space();
            string summary = (errs == 0 && warns == 0) ? "通过 ✓" : ("错误 " + errs + " / 警告 " + warns);
            EditorGUILayout.LabelField("校验：" + summary, EditorStyles.boldLabel);

            if (_issues.Count > 0)
            {
                float h = Mathf.Min(140f, 20f * _issues.Count + 6f);
                _issueScroll = EditorGUILayout.BeginScrollView(_issueScroll, GUILayout.Height(h));

                for (int i = 0; i < _issues.Count; i++)
                {
                    var it = _issues[i];
                    var style = IssueStyle(it.type);
                    string text = (it.type == LevelIssueType.Error ? "✗ " : it.type == LevelIssueType.Warning ? "! " : "i ") + it.message;

                    if (it.hasCell)
                    {
                        if (GUILayout.Button(text + "   " + it.cell, style)) FrameCell(it.cell);
                    }
                    else
                    {
                        GUILayout.Label(text, style);
                    }
                }

                EditorGUILayout.EndScrollView();
            }

            if (errs == 0)
            {
                EditorGUILayout.Space();
                if (GUILayout.Button("检测是否有解")) RunSolver();
                if (_solveTested) EditorGUILayout.LabelField(_solveText);
            }
        }

        void RunSolver()
        {
            _solveTested = true;

            // 多出生点（多角色）关卡：求解器暂不支持
            int spawns = 0;
            for (int i = 0; i < _asset.data.markers.Count; i++)
            {
                if (_asset.data.markers[i].type == "spawn") spawns++;
            }
            if (spawns > 1)
            {
                _solveText = "多角色关卡暂不支持检测";
                return;
            }

            var r = LevelSolver.Solve(_asset.data, 300000, out int steps, out _);

            if (r == SolveResult.Solved) _solveText = "有解：最少 " + steps + " 步";
            else if (r == SolveResult.Unsolvable) _solveText = "无解（已穷尽搜索）";
            else _solveText = "未知（搜索量超限，可能仍可解）";
        }

        void FrameCell(Int3 cell)
        {
            var sv = SceneView.lastActiveSceneView;
            if (sv == null) return;
            Vector3 p = new Vector3(cell.x * _cellSize, cell.y * _cellSize, cell.z * _cellSize);
            sv.LookAt(p, sv.rotation, 6f);
            sv.Repaint();
        }

        void DrawIssueMarkers(float cs)
        {
            for (int i = 0; i < _issues.Count; i++)
            {
                var it = _issues[i];
                if (!it.hasCell) continue;
                if (it.type == LevelIssueType.Info) continue;   // 提示不画框，免得和警告混在一起
                Handles.color = it.type == LevelIssueType.Error
                    ? new Color(1f, 0.20f, 0.20f, 1f)
                    : new Color(1f, 0.80f, 0.20f, 1f);
                WireBox(new Vector3(it.cell.x * cs, it.cell.y * cs + cs * 0.5f, it.cell.z * cs),
                        new Vector3(cs * 1.02f, cs * 1.02f, cs * 1.02f));
            }
        }

        void DrawRegistryField()
        {
            EditorGUILayout.Space();
            _registry = (TileTypeRegistry)EditorGUILayout.ObjectField("类型注册表", _registry, typeof(TileTypeRegistry), false);
        }

        // 没指定注册表时自动找项目里唯一的 TileTypeRegistry
        void EnsureRegistry()
        {
            if (_registry != null) return;
            var guids = AssetDatabase.FindAssets("t:TileTypeRegistry");
            if (guids.Length == 0) return;
            var path = AssetDatabase.GUIDToAssetPath(guids[0]);
            _registry = AssetDatabase.LoadAssetAtPath<TileTypeRegistry>(path);
        }

        void PlayView()
        {
            var sv = SceneView.lastActiveSceneView;
            if (sv == null) return;

            sv.orthographic = false;
            sv.LookAt(LevelCenter(), Quaternion.Euler(55f, 0f, 0f), 4f);
            sv.Repaint();
        }

        void TopView()
        {
            var sv = SceneView.lastActiveSceneView;
            if (sv == null) return;

            sv.orthographic = true;
            sv.LookAt(LevelCenter(), Quaternion.Euler(90f, 0f, 0f), 5f);
            sv.Repaint();
        }

        void DrawViewControls()
        {
            EditorGUILayout.Space();
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("游玩视角")) PlayView();
            if (GUILayout.Button("俯视视角")) TopView();
            EditorGUILayout.EndHorizontal();
        }

        Vector3 LevelCenter()
        {
            if (_asset == null) return Vector3.zero;
            float cx = (_asset.data.size.x - 1) * 0.5f * _cellSize;
            float cz = (_asset.data.size.z - 1) * 0.5f * _cellSize;
            return new Vector3(cx, 0f, cz);
        }

        void DrawToolModes()
        {
            EditorGUILayout.Space();

            // 「矩形」工具已删：放置 / 擦除现在都支持"按下拖动 = 矩形"（单点 = 1×1），
            // 矩形工具变成纯重复项，容易让人犹豫。旧的序列化值 Rect 会落到"放置"。
            var modes = new[] { ToolMode.Paint, ToolMode.Erase, ToolMode.Pick };
            int cur = 0;
            for (int i = 0; i < modes.Length; i++)
            {
                if (modes[i] == _mode) cur = i;
            }
            _mode = modes[GUILayout.Toolbar(cur, new[] { "放置", "擦除", "吸管" })];
        }

        // ======================= 属性编辑（随关卡"打掉重做"） =======================
        // 模型：这一块从属于"当前关卡"，等价于 Inspector 从 A 对象切到 B 对象——
        // 换关卡后这里整块按新数据重建：既不留上一关的编辑态，也不留它的 UI 状态。
        static bool s_propFresh;   // 换关卡后第一次绘制属性面板时置位

        void DrawLevelProperties()
        {
            if (s_propFresh)
            {
                // "重建"：丢掉上一关残留的输入/焦点状态
                s_propFresh = false;
                EndEditing();
            }

            EditorGUILayout.Space();

            // 关卡 ID：可改，改了等于重命名文件（会先弹确认）。与 长/宽 同款"标签+输入框"一行。
            string newId = DelayedTextRow("关卡 ID", _asset.data.id);
            if (newId != _asset.data.id) RenameLevel(newId);

            // 关卡名称：同款一行
            string nm = DelayedTextRow("关卡名称", _asset.data.name);
            if (nm != _asset.data.name) Edit(() => _asset.data.name = nm);

            // 关卡提示：保留整行大输入框
            EditorGUILayout.LabelField("关卡提示");
            string hint = EditorGUILayout.DelayedTextField(_asset.data.hint);
            if (hint != _asset.data.hint) Edit(() => _asset.data.hint = hint);

            // 注意：不要把标签交给 DelayedIntField —— Unity 的"拖标签改数值"就在标签上，
            // 所以这里自己画标签、输入框用无标签版（避免误拖改数值）。
            int sx = Mathf.Clamp(DelayedIntRow("长 (X)", _asset.data.size.x), 1, MaxSize);
            int sz = Mathf.Clamp(DelayedIntRow("宽 (Z)", _asset.data.size.z), 1, MaxSize);
            if (sx != _asset.data.size.x || sz != _asset.data.size.z)
            {
                Edit(() =>
                {
                    _asset.data.size = new Int3(sx, _asset.data.size.y, sz);
                    LevelOps.CropOutOfBounds(_asset.data);
                });
            }

            if (sx * sz > 10000)
            {
                EditorGUILayout.HelpBox("尺寸较大：编辑器只绘制视点附近的格子（半径 " + _drawRadius + "）。", MessageType.Info);
            }

            EditorGUILayout.LabelField("地形 / 机关",
                _asset.data.terrain.Count + " / " + (_asset.data.objects.Count + _asset.data.markers.Count));

            int bh = Mathf.Clamp(DelayedIntRow("底面高度", _asset.data.baseHeight), 0, 10);
            if (bh != _asset.data.baseHeight)
            {
                Edit(() =>
                {
                    _asset.data.baseHeight = bh;
                    if (bh == 0) DropUnsupportedMechanisms();
                    ResyncHeights(_asset.data);
                });
            }

            if (_registry != null)
            {
                var ids = new List<string>();
                var names = new List<string>();
                foreach (var t in _registry.types)
                {
                    if (t != null && t.category == "terrain") { ids.Add(t.id); names.Add(t.displayName); }
                }
                if (ids.Count > 0)
                {
                    int idx = Mathf.Max(0, ids.IndexOf(_asset.data.baseMaterial));
                    int newIdx = EditorGUILayout.Popup("底面材质", idx, names.ToArray());
                    if (newIdx != idx)
                    {
                        string mid = ids[newIdx];
                        Edit(() => { _asset.data.baseMaterial = mid; });
                    }
                }
            }
        }

        // ======================= 笔刷工具区（跨关卡保留） =======================
        void DrawBrushTools()
        {
            DrawPalette();
            DrawIssues();
        }

        // 底面高度变 0（无底面）时，失去支撑的机关一并删除
        void DropUnsupportedMechanisms()
        {
            var data = _asset.data;
            for (int i = data.objects.Count - 1; i >= 0; i--)
            {
                if (WalkLevelAt(data, data.objects[i].pos.x, data.objects[i].pos.z) <= 0) data.objects.RemoveAt(i);
            }
            for (int i = data.markers.Count - 1; i >= 0; i--)
            {
                if (WalkLevelAt(data, data.markers[i].pos.x, data.markers[i].pos.z) <= 0) data.markers.RemoveAt(i);
            }
        }

        // 固定顺序：出生点 / 箱子 / 抵达点 / 可解锁墙 / 解锁按钮
        static int MechanismOrder(string id)
        {
            switch (id)
            {
                case "spawn": return 0;
                case "box": return 1;
                case "target": return 2;
                case "unlock_wall": return 3;
                case "button": return 4;
                default: return 100;
            }
        }

        List<TileTypeDefinition> SortedMechanismTypes()
        {
            var list = new List<TileTypeDefinition>();
            foreach (var t in _registry.types)
            {
                if (t != null && t.category == "mechanism") list.Add(t);
            }
            list.Sort((a, b) =>
            {
                int pa = MechanismOrder(a.id);
                int pb = MechanismOrder(b.id);
                if (pa != pb) return pa.CompareTo(pb);
                return a.sortOrder.CompareTo(b.sortOrder);
            });
            return list;
        }

        List<TileTypeDefinition> SortedTerrainTypes()
        {
            var list = new List<TileTypeDefinition>();
            foreach (var t in _registry.types)
            {
                if (t != null && t.category == "terrain") list.Add(t);
            }
            list.Sort((a, b) =>
            {
                int pa = TerrainOrder(a.id);
                int pb = TerrainOrder(b.id);
                if (pa != pb) return pa.CompareTo(pb);
                return a.sortOrder.CompareTo(b.sortOrder);
            });
            return list;
        }

        // 固定顺序：浅灰、深灰、黑；其余排后面
        static int TerrainOrder(string id)
        {
            switch (id)
            {
                case "gray_light": return 0;
                case "gray_dark": return 1;
                case "black": return 2;
                default: return 100;
            }
        }

        static string CategoryLabel(string id)
        {
            switch (id)
            {
                case "terrain": return "地形(Terrain)";
                case "mechanism": return "机关(Mechanism)";
                case "object": return "物件(Object)";
                case "marker": return "标记(Marker)";
                default: return id;
            }
        }

        void DrawPalette()
        {
            if (_registry == null || _registry.types.Count == 0)
            {
                EditorGUILayout.HelpBox("请指定类型注册表（TileRegistry）", MessageType.Warning);
                return;
            }

            DrawToolModes();

            var cats = new List<string>();
            foreach (var t in _registry.types)
            {
                if (t != null && !cats.Contains(t.category)) cats.Add(t.category);
            }
            if (cats.Count == 0) return;

            var labels = new List<string>();
            foreach (var c in cats) labels.Add(CategoryLabel(c));

            int ci = Mathf.Max(0, cats.IndexOf(_category));
            ci = GUILayout.Toolbar(ci, labels.ToArray());
            _category = cats[ci];

            EditorGUILayout.Space();

            if (_category == "terrain")
            {
                // 地形笔刷：底面 / 块 / 坡（一行一个）
                if (GUILayout.Toggle(_terrainBrush == TerrainBrush.Base, "  底面(Base)", "Button"))
                {
                    _terrainBrush = TerrainBrush.Base;
                }
                if (GUILayout.Toggle(_terrainBrush == TerrainBrush.Block, "  块(Block)", "Button"))
                {
                    _terrainBrush = TerrainBrush.Block;
                }
                if (GUILayout.Toggle(_terrainBrush == TerrainBrush.Slope, "  坡(Slope)", "Button"))
                {
                    _terrainBrush = TerrainBrush.Slope;
                }

                // 块 / 坡：共用 材质 + 柱高；坡多一个朝向
                if (_terrainBrush != TerrainBrush.Base)
                {
                    bool slope = _terrainBrush == TerrainBrush.Slope;

                    EditorGUILayout.LabelField("材质", EditorStyles.miniLabel);
                    foreach (var t in SortedTerrainTypes())
                    {
                        var rect = GUILayoutUtility.GetRect(0f, 24f, GUILayout.ExpandWidth(true));
                        if (GUI.Toggle(rect, _blockMaterialId == t.id, "     " + t.displayName, "Button"))
                        {
                            _blockMaterialId = t.id;
                        }
                        EditorGUI.DrawRect(new Rect(rect.x + 6f, rect.y + 5f, 22f, rect.height - 10f), t.color);
                    }

                    int minH = 1;   // 坡也允许柱高 1（= 只有坡、没有下方立柱）
                    _blockHeight = Mathf.Clamp(DelayedIntRow("柱高", _blockHeight), minH, 10);

                    if (slope)
                    {
                        EditorGUILayout.LabelField("坡朝向（上坡前进方向）", EditorStyles.miniLabel);
                        string[] dirNames = { "  坡朝 +X", "  坡朝 +Z", "  坡朝 -X", "  坡朝 -Z" };
                        for (int d = 0; d < dirNames.Length; d++)
                        {
                            if (GUILayout.Toggle(_blockSlopeDir == d, dirNames[d], "Button")) _blockSlopeDir = d;
                        }
                    }
                }
            }
            else
            {
                foreach (var t in SortedMechanismTypes())
                {
                    if (GUILayout.Toggle(_brush == t, "  " + t.displayName, "Button"))
                    {
                        _brush = t;
                    }
                }

                if (_brush != null && _brush.id == "unlock_wall")
                {
                    _mechHeight = Mathf.Clamp(DelayedIntRow("墙高度", _mechHeight), 1, 9);   // 可解锁墙 1~9
                }

                if (_brush != null && (_brush.id == "button" || _brush.id == "unlock_wall"))
                {
                    var names = new string[MechanismColors.Count];
                    for (int k = 1; k <= MechanismColors.Count; k++) names[k - 1] = "颜色" + k;
                    _mechColor = Mathf.Clamp(EditorGUILayout.Popup("颜色", _mechColor - 1, names) + 1, 1, MechanismColors.Count);
                }

                if (_brush != null && _brush.id == "spawn")
                {
                    var names = new string[SpawnColors.Count];
                    for (int k = 1; k <= SpawnColors.Count; k++) names[k - 1] = "颜色" + k;
                    _mechPlayer = Mathf.Clamp(EditorGUILayout.Popup("出生点编号", _mechPlayer - 1, names) + 1, 1, SpawnColors.Count);
                }

                if (_brush != null && _brush.id == "slope_box")
                {
                    EditorGUILayout.LabelField("坡面朝向（从这一侧可爬上箱顶）", EditorStyles.miniLabel);
                    string[] dirNames = { "  坡朝 +X", "  坡朝 +Z", "  坡朝 -X", "  坡朝 -Z" };
                    for (int d = 0; d < dirNames.Length; d++)
                    {
                        if (GUILayout.Toggle(_mechDir == d, dirNames[d], "Button")) _mechDir = d;
                    }
                }
            }
        }

        // ---------- 场景交互 ----------

        void OnSceneGui(SceneView sv)
        {
            if (_asset == null) return;

            // 试玩中不画编辑器那套（网格/地形/机关/悬停框），否则会和运行时搭出来的关卡叠在一起
            if (EditorApplication.isPlaying) return;

            HandleSaveShortcut();

            sv.wantsMouseMove = true;

            var data = _asset.data;
            float cs = _cellSize;

            DrawGrid(data, cs);
            DrawBase(data, cs, sv.pivot);
            DrawPlaced(data, cs, sv.pivot);
            // 注意：这里不能再 RefreshIssues()（会改 _issues 的条数，属于"两次 pass 之间改布局"）
            DrawIssueMarkers(cs);
            HandleMouse(sv, data, cs);

            if (Event.current.type == EventType.MouseMove) sv.Repaint();
        }

        void DrawGrid(LevelData data, float cs)
        {
            float gy = Mathf.Max(1, data.baseHeight) * cs; // 底面（柱高 1 或隐含底面）
            float x0 = -0.5f * cs;
            float z0 = -0.5f * cs;
            float x1 = (data.size.x - 0.5f) * cs;
            float z1 = (data.size.z - 0.5f) * cs;

            Handles.color = new Color(1f, 1f, 1f, 0.18f);
            for (int x = 0; x <= data.size.x; x++)
            {
                float lx = (x - 0.5f) * cs;
                Handles.DrawLine(new Vector3(lx, gy, z0), new Vector3(lx, gy, z1));
            }
            for (int z = 0; z <= data.size.z; z++)
            {
                float lz = (z - 0.5f) * cs;
                Handles.DrawLine(new Vector3(x0, gy, lz), new Vector3(x1, gy, lz));
            }
        }

        // 隐含底面：视点附近逐格绘制，和显式块用同样的线框风格；被挖空的格子画红框
        void DrawBase(LevelData data, float cs, Vector3 pivot)
        {
            bool hasBase = data.baseHeight > 0;
            float total = data.baseHeight * cs;
            Color c = ColorOf(data.baseMaterial);
            c.a = 1f;

            _cellIndex.Clear();
            for (int i = 0; i < data.terrain.Count; i++)
            {
                var t = data.terrain[i];
                _cellIndex[Key(t.pos.x, t.pos.z)] = t;
            }

            int r = Mathf.Max(2, _drawRadius);
            int cx = Mathf.RoundToInt(pivot.x / cs);
            int cz = Mathf.RoundToInt(pivot.z / cs);

            Handles.color = c;
            for (int x = cx - r; x <= cx + r; x++)
            {
                if (x < 0 || x >= data.size.x) continue;
                for (int z = cz - r; z <= cz + r; z++)
                {
                    if (z < 0 || z >= data.size.z) continue;

                    TerrainEntry e;
                    if (_cellIndex.TryGetValue(Key(x, z), out e))
                    {
                        if (e.type == "void") DrawVoidTile(x, z, cs); // 真虚空：红叉
                        continue; // 显式地形由 DrawPlaced 画
                    }

                    Handles.color = c;
                    if (hasBase)
                    {
                        WireBox(new Vector3(x * cs, total * 0.5f, z * cs),
                                new Vector3(cs * 0.9f, total, cs * 0.9f));
                        BaseCross(x, z, cs);
                    }
                    else
                    {
                        // 假虚空：底面高度=0 的裸格，本质仍是底面 → 底面颜色的叉
                        BaseCross(x, z, cs);
                    }
                }
            }
        }

        // 底面格：只在底部画一个叉，和显式块区分
        void BaseCross(int x, int z, float cs)
        {
            float x0 = (x - 0.45f) * cs, x1 = (x + 0.45f) * cs;
            float z0 = (z - 0.45f) * cs, z1 = (z + 0.45f) * cs;
            Handles.DrawAAPolyLine(_lineWidth, new Vector3(x0, 0f, z0), new Vector3(x1, 0f, z1));
            Handles.DrawAAPolyLine(_lineWidth, new Vector3(x0, 0f, z1), new Vector3(x1, 0f, z0));
        }

        // 虚空：0 高度处的红色方框 + 叉
        void DrawVoidTile(int x, int z, float cs)
        {
            Handles.color = new Color(1f, 0.25f, 0.25f, 1f);
            float x0 = (x - 0.5f) * cs, x1 = (x + 0.5f) * cs;
            float z0 = (z - 0.5f) * cs, z1 = (z + 0.5f) * cs;
            Handles.DrawAAPolyLine(_lineWidth,
                new Vector3(x0, 0f, z0), new Vector3(x1, 0f, z0), new Vector3(x1, 0f, z1),
                new Vector3(x0, 0f, z1), new Vector3(x0, 0f, z0));
            Handles.DrawAAPolyLine(_lineWidth, new Vector3(x0, 0f, z0), new Vector3(x1, 0f, z1));
            Handles.DrawAAPolyLine(_lineWidth, new Vector3(x0, 0f, z1), new Vector3(x1, 0f, z0));
        }

        static long Key(int x, int z)
        {
            return ((long)x << 32) ^ (uint)z;
        }

        void DrawPlaced(LevelData data, float cs, Vector3 pivot)
        {
            float r = Mathf.Max(4, _drawRadius) * cs;
            float r2 = r * r;

            foreach (var t in data.terrain)
            {
                if (t.type == "void") continue;
                if (!Near(t.pos, pivot, cs, r2)) continue;
                if (t.slope) WireSlope(t.pos, t.dir, ColorOf(t.type), cs);
                else DrawColumn(t.pos, ColorOf(t.type), cs);
            }
            foreach (var o in data.objects)
            {
                if (!Near(o.pos, pivot, cs, r2)) continue;
                int y = o.pos.y;   // 用各自记录的叠放高度（不要再取地面高，否则叠层会画在同一层）

                if (o.type == "slope_box")
                {
                    // 坡度箱：与普通箱子同位置同大小（0.7 立方、浮在格中心），只是顶面削到 25%
                    var basePos = new Vector3(o.pos.x * cs, y * cs + cs * (0.5f - 0.7f * 0.5f), o.pos.z * cs);
                    WireWedge(basePos, o.dir, cs * 0.7f, cs * 0.7f, ColorOf(o.type));
                }
                else
                {
                    // 与游玩态一致：0.7 立方，浮在 1×1×1 格正中心
                    Handles.color = ColorOf(o.type);
                    WireBox(new Vector3(o.pos.x * cs, y * cs + cs * 0.5f, o.pos.z * cs),
                            new Vector3(cs * 0.7f, cs * 0.7f, cs * 0.7f));
                }
            }

            var prevZ = Handles.zTest;
            Handles.zTest = UnityEngine.Rendering.CompareFunction.Always;
            foreach (var m in data.markers)
            {
                if (!Near(m.pos, pivot, cs, r2)) continue;
                int y = m.pos.y;   // 标记多数贴地，但出生点可以叠在箱子上

                if (m.type == "button")
                {
                    // 与游玩态一致：直径 0.35 的球，球心落在地面 → 露半球
                    float rad = 0.175f * cs;
                    WireSphere(new Vector3(m.pos.x * cs, y * cs, m.pos.z * cs), rad, MechanismColors.Get(IntColor(m.color)));
                }
                else if (m.type == "unlock_wall")
                {
                    WireCylinder(new Vector3(m.pos.x * cs, y * cs, m.pos.z * cs), 0.45f * cs, Mathf.Max(1, m.height) * cs, MechanismColors.Get(IntColor(m.color)));
                }
                else if (m.type == "target")
                {
                    // 与游玩态一致：空心方框（贴地、不占高度）
                    WireTargetFrame(new Int3(m.pos.x, y, m.pos.z), cs);
                }
                else
                {
                    DrawMarkerPyramid(new Int3(m.pos.x, y, m.pos.z), ColorOf(m.type), cs);

                    // 出生点：在倒立锥上方显示它的编号（编号即角色颜色）
                    if (m.type == "spawn")
                    {
                        int idx = m.player > 0 ? m.player : 1;

                        // 回到原来的 Handles.Label 写法（能正常显示）
                        var st = SpawnLabelStyle;
                        st.normal.textColor = SpawnColors.Get(idx);
                        st.contentOffset = Vector2.zero;
                        Handles.Label(new Vector3(m.pos.x * cs, y * cs + cs * 1.2f, m.pos.z * cs), idx.ToString(), st);
                    }
                }
            }
            Handles.zTest = prevZ;
        }

        static bool Near(Int3 p, Vector3 pivot, float cs, float r2)
        {
            float dx = p.x * cs - pivot.x;
            float dz = p.z * cs - pivot.z;
            return dx * dx + dz * dz <= r2;
        }

        static int IntColor(string s)
        {
            int v;
            return int.TryParse(s, out v) ? v : 0;
        }

        void WireSphere(Vector3 c, float r, Color color)
        {
            Handles.color = color;
            Handles.DrawWireDisc(c, Vector3.up, r);
            Handles.DrawWireDisc(c, Vector3.right, r);
            Handles.DrawWireDisc(c, Vector3.forward, r);
        }

        // 抵达点：和游玩态一致的空心方框（内外两层线框叠出"框"的厚度），贴地、不占高度
        void WireTargetFrame(Int3 pos, float cs)
        {
            Handles.color = ColorOf("target");

            float outerHalf = cs * 0.87f * 0.5f;                       // markerScale 同游玩态
            float barT = Mathf.Max(0.08f * cs, 0.02f);
            float innerHalf = Mathf.Max(0.02f, outerHalf - barT);
            var c = new Vector3(pos.x * cs, pos.y * cs + cs * 0.04f, pos.z * cs);

            WireSquare(c, outerHalf);
            WireSquare(c, innerHalf);
        }

        void WireSquare(Vector3 c, float half)
        {
            var a = c + new Vector3(-half, 0f, -half);
            var b = c + new Vector3( half, 0f, -half);
            var d = c + new Vector3( half, 0f,  half);
            var e = c + new Vector3(-half, 0f,  half);
            Handles.DrawAAPolyLine(_lineWidth, a, b, d, e, a);
        }

        void WireCylinder(Vector3 baseCenter, float radius, float height, Color color)
        {
            Handles.color = color;
            Vector3 top = baseCenter + Vector3.up * height;
            Handles.DrawWireDisc(baseCenter, Vector3.up, radius);
            Handles.DrawWireDisc(top, Vector3.up, radius);
            for (int i = 0; i < 4; i++)
            {
                float a = i * Mathf.PI * 0.5f;
                Vector3 off = new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius);
                Handles.DrawAAPolyLine(_lineWidth, baseCenter + off, top + off);
            }
        }

        // 倒置四棱锥：底在上、尖朝下，像插在地板上的标记
        GUIStyle _spawnLabelStyle;
        GUIStyle SpawnLabelStyle
        {
            get
            {
                if (_spawnLabelStyle == null)
                {
                    _spawnLabelStyle = new GUIStyle(EditorStyles.boldLabel);
                    _spawnLabelStyle.fontSize = 14;
                    _spawnLabelStyle.alignment = TextAnchor.MiddleCenter;
                    _spawnLabelStyle.normal.textColor = Color.white;
                }
                return _spawnLabelStyle;
            }
        }

        void DrawMarkerPyramid(Int3 cell, Color color, float cs)
        {
            Vector3 c = new Vector3(cell.x * cs, cell.y * cs, cell.z * cs);
            float half = cs * 0.28f;
            Vector3 apex = c + new Vector3(0f, cs * 0.15f, 0f);
            Vector3 b0 = c + new Vector3(half, cs * 0.95f, half);
            Vector3 b1 = c + new Vector3(-half, cs * 0.95f, half);
            Vector3 b2 = c + new Vector3(-half, cs * 0.95f, -half);
            Vector3 b3 = c + new Vector3(half, cs * 0.95f, -half);

            Handles.color = color;
            Handles.DrawLine(apex, b0);
            Handles.DrawLine(apex, b1);
            Handles.DrawLine(apex, b2);
            Handles.DrawLine(apex, b3);
            Handles.DrawLine(b0, b1);
            Handles.DrawLine(b1, b2);
            Handles.DrawLine(b2, b3);
            Handles.DrawLine(b3, b0);
        }

        // 加粗线框盒（Handles.DrawWireCube 线宽不可控，改用 AA 折线）
        void WireBox(Vector3 center, Vector3 size)
        {
            Vector3 e = size * 0.5f;
            var c = new Vector3[8];
            for (int i = 0; i < 8; i++)
            {
                c[i] = center + new Vector3(
                    (i & 1) == 0 ? -e.x : e.x,
                    (i & 2) == 0 ? -e.y : e.y,
                    (i & 4) == 0 ? -e.z : e.z);
            }
            int[,] edges =
            {
                {0,1},{2,3},{4,5},{6,7},
                {0,2},{1,3},{4,6},{5,7},
                {0,4},{1,5},{2,6},{3,7}
            };
            for (int i = 0; i < 12; i++)
            {
                Handles.DrawAAPolyLine(_lineWidth, c[edges[i, 0]], c[edges[i, 1]]);
            }
        }

        void DrawCell(Int3 cell, Color color, float h, float cs)
        {
            float total = cs * h;
            Handles.color = color;
            WireBox(new Vector3(cell.x * cs, cell.y * cs + total * 0.5f, cell.z * cs),
                    new Vector3(cs * 0.8f, total, cs * 0.8f));
        }

        void DrawColumn(Int3 pos, Color color, float cs)
        {
            float total = (pos.y + 1) * cs;
            Handles.color = color;
            WireBox(new Vector3(pos.x * cs, total * 0.5f, pos.z * cs),
                    new Vector3(cs * 0.9f, total, cs * 0.9f));
        }

        // 楔形线框：底面 100%、顶面 25% 的直角梯形棱柱，坡脚在 -dir 侧、顶面在 +dir 侧
        // basePos = 底面中心（贴地），footprint = 底面边长，height = 高度
        void WireWedge(Vector3 basePos, int dir, float footprint, float height, Color color)
        {
            Handles.color = color;

            float half = footprint * 0.5f;
            float topBack = half * 0.5f;     // 顶面保留底面的 25%
            float y1 = height;

            var local = new Vector3[8];
            local[0] = new Vector3(-half, 0f, -half);
            local[1] = new Vector3( half, 0f, -half);
            local[2] = new Vector3( half, 0f,  half);
            local[3] = new Vector3(-half, 0f,  half);
            local[4] = new Vector3( half, y1, -half);
            local[5] = new Vector3( half, y1,  half);
            local[6] = new Vector3(topBack, y1, -half);
            local[7] = new Vector3(topBack, y1,  half);

            var rot = Quaternion.Euler(0f, SlopeDir.Yaw(dir), 0f);
            var w = new Vector3[8];
            for (int i = 0; i < 8; i++) w[i] = basePos + rot * local[i];

            int[,] edges =
            {
                {0,1},{1,2},{2,3},{3,0},   // 底面
                {4,5},{5,7},{7,6},{6,4},   // 顶面
                {0,6},{3,7},               // 坡面两条边（坡脚 → 顶面）
                {1,4},{2,5}                // +dir 侧的竖直面
            };
            for (int i = 0; i < edges.GetLength(0); i++)
            {
                Handles.DrawAAPolyLine(_lineWidth, w[edges[i, 0]], w[edges[i, 1]]);
            }
        }

        // 坡（地形）：柱体 0~pos.y 为实心柱，pos.y~pos.y+1 为坡度段
        void WireSlope(Int3 pos, int dir, Color color, float cs)
        {
            if (pos.y > 0)
            {
                Handles.color = color;
                WireBox(new Vector3(pos.x * cs, pos.y * cs * 0.5f, pos.z * cs),
                        new Vector3(cs * 0.9f, pos.y * cs, cs * 0.9f));
            }

            WireWedge(new Vector3(pos.x * cs, pos.y * cs, pos.z * cs), dir, cs * 0.9f, cs, color);
        }

        Color ColorOf(string typeId)
        {
            var def = _registry != null ? _registry.Get(typeId) : null;
            return def != null ? def.color : Color.magenta;
        }

        readonly Dictionary<string, Texture2D> _swatches = new Dictionary<string, Texture2D>();

        Texture2D Swatch(Color c)
        {
            string key = ColorUtility.ToHtmlStringRGBA(c);
            Texture2D tex;
            if (_swatches.TryGetValue(key, out tex)) return tex;

            tex = new Texture2D(1, 1);
            tex.SetPixel(0, 0, c);
            tex.Apply();
            tex.hideFlags = HideFlags.HideAndDontSave;
            _swatches[key] = tex;
            return tex;
        }

        float HeightOf(string typeId)
        {
            var def = _registry != null ? _registry.Get(typeId) : null;
            return def != null ? Mathf.Max(0.1f, def.placeholderHeight) : 1f;
        }

        void HandleMouse(SceneView sv, LevelData data, float cs)
        {
            Event e = Event.current;
            Ray ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            float planeY = Mathf.Max(1, data.baseHeight) * cs;
            var plane = new Plane(Vector3.up, new Vector3(0f, planeY, 0f));

            float dist;
            if (!plane.Raycast(ray, out dist)) return;

            Vector3 p = ray.GetPoint(dist);
            var cell = new Int3(Mathf.RoundToInt(p.x / cs), 0, Mathf.RoundToInt(p.z / cs));

            if (cell.x < 0 || cell.x >= data.size.x || cell.z < 0 || cell.z >= data.size.z) return;

            Handles.color = _mode == ToolMode.Erase
                ? new Color(1f, 0.55f, 0.10f, 0.95f)
                : new Color(1f, 0.90f, 0.20f, 0.95f);

            if (_category == "terrain")
            {
                if (_terrainBrush == TerrainBrush.Slope)
                {
                    int sh = Mathf.Max(1, _blockHeight);   // 坡柱高下限 1（纯坡）
                    WireSlope(new Int3(cell.x, sh - 1, cell.z), _blockSlopeDir, Handles.color, cs);
                }
                else
                {
                    float th = Mathf.Max(1, _blockHeight) * cs;
                    WireBox(new Vector3(cell.x * cs, th * 0.5f, cell.z * cs), new Vector3(cs, th, cs));
                }
            }
            else
            {
                float h = _brush != null ? HeightOf(_brush.id) : 0.24f;
                float bh = cs * Mathf.Max(0.2f, h);

                // 预览也按真实落点：可叠加类会叠在已有机关之上（地面高 + 已有件数）
                float previewY = planeY;
                if (_brush != null && StackKindOf(_brush.id) == MechStack.Stackable)
                {
                    previewY = (WalkLevelAt(data, cell.x, cell.z) + StackCountAtXZ(data, cell.x, cell.z)) * cs;
                }

                WireBox(new Vector3(cell.x * cs, previewY + bh * 0.5f, cell.z * cs), new Vector3(cs, bh, cs));
            }

            if (_rectActive)
            {
                Handles.color = new Color(0.4f, 1f, 0.5f, 0.95f);
                int rx0 = Mathf.Min(_rectStart.x, _rectEnd.x), rx1 = Mathf.Max(_rectStart.x, _rectEnd.x);
                int rz0 = Mathf.Min(_rectStart.z, _rectEnd.z), rz1 = Mathf.Max(_rectStart.z, _rectEnd.z);
                WireBox(new Vector3((rx0 + rx1) * 0.5f * cs, planeY * 0.5f + cs * 0.5f, (rz0 + rz1) * 0.5f * cs),
                        new Vector3((rx1 - rx0 + 1) * cs, cs, (rz1 - rz0 + 1) * cs));
            }

            // 放置 / 擦除：按下记起点、拖动拉矩形、松开一次性应用。
            // 单点 = 1×1 矩形，拖动 = 矩形（"一个工具两种用法"）；吸管仍是即时点击。
            if (e.type == EventType.MouseDown && e.button == 0)
            {
                if (_mode == ToolMode.Pick)
                {
                    Pick(cell);
                    e.Use();
                }
                else
                {
                    _rectStart = cell;
                    _rectEnd = cell;
                    _rectActive = true;
                    e.Use();
                }
            }
            else if (e.type == EventType.MouseDrag && e.button == 0 && _rectActive)
            {
                _rectEnd = cell;
                sv.Repaint();
                e.Use();
            }
            else if (e.type == EventType.MouseUp && e.button == 0 && _rectActive)
            {
                _rectActive = false;
                FillRect(_rectStart, _rectEnd);
                e.Use();
            }
        }

        // ---------- 编辑数据 ----------

        // 已弃用（单格放置已并入 FillRect：单点 = 1×1 矩形，拖动 = 矩形）
        // void Place(Int3 cell)
        // {
        //     if (_asset == null) return;
        //     var data = _asset.data;
        //     int x = cell.x;
        //     int z = cell.z;
        //     Edit(() => ApplyBrush(data, x, z));
        // }

        // ---------- 机关分类（叠加规则） ----------
        // 标记类（抵达点 / 按钮）：高 0、只能贴地、每格限 1 个；同格上面可以再叠别的东西
        // 独占类（可破坏墙）：只能贴地，且同格不能有任何其他机关
        // 可叠加类（出生点 / 箱子 / 坡度箱）：可以叠在别的上面，也可以自己叠
        enum MechStack { Marker, Exclusive, Stackable }

        static MechStack StackKindOf(string id)
        {
            if (id == "target" || id == "button") return MechStack.Marker;
            if (id == "unlock_wall") return MechStack.Exclusive;
            return MechStack.Stackable;   // spawn / box / slope_box
        }

        // 该格"可叠加机关"的件数（决定下一件放第几层）
        static int StackCountAtXZ(LevelData data, int x, int z)
        {
            int n = 0;
            for (int i = 0; i < data.objects.Count; i++)
            {
                var o = data.objects[i];
                if (o.pos.x == x && o.pos.z == z) n++;
            }
            for (int i = 0; i < data.markers.Count; i++)
            {
                var m = data.markers[i];
                if (m.pos.x == x && m.pos.z == z && StackKindOf(m.type) == MechStack.Stackable) n++;
            }
            return n;
        }

        static bool HasExclusiveAtXZ(LevelData data, int x, int z)
        {
            for (int i = 0; i < data.markers.Count; i++)
            {
                var m = data.markers[i];
                if (m.pos.x == x && m.pos.z == z && StackKindOf(m.type) == MechStack.Exclusive) return true;
            }
            return false;
        }

        // 该格是否已有"非可破坏墙"的机关（物件 / 标记类）→ 有的话独占类不能放
        static bool HasNonWallAtXZ(LevelData data, int x, int z)
        {
            for (int i = 0; i < data.objects.Count; i++)
            {
                var o = data.objects[i];
                if (o.pos.x == x && o.pos.z == z) return true;   // 物件都属于可叠加类
            }
            for (int i = 0; i < data.markers.Count; i++)
            {
                var m = data.markers[i];
                if (m.pos.x == x && m.pos.z == z && StackKindOf(m.type) != MechStack.Exclusive) return true;
            }
            return false;
        }

        // 在单格应用当前画笔（不做撤销/脏处理）
        void ApplyBrush(LevelData data, int x, int z)
        {
            if (_category == "terrain")
            {
                RemoveTerrainAtXZ(data, x, z);
                if (_terrainBrush != TerrainBrush.Base)
                {
                    bool slope = _terrainBrush == TerrainBrush.Slope;
                    int colH = Mathf.Max(1, _blockHeight);   // 坡柱高下限 1（纯坡）
                    var te = new TerrainEntry { type = _blockMaterialId, pos = new Int3(x, colH - 1, z), slope = slope };
                    if (slope) te.dir = _blockSlopeDir;
                    data.terrain.Add(te);
                }
                ResyncHeights(data);
                return;
            }

            if (_brush == null) return;
            int ground = WalkLevelAt(data, x, z);
            if (ground <= 0) return;

            var kind = StackKindOf(_brush.id);

            // 独占类（可破坏墙）：格子里**只有墙**时允许直接替换（换高度 / 换颜色）；
            // 若同格有标记 / 可叠加物 → 拒绝（无操作）
            if (kind == MechStack.Exclusive && HasNonWallAtXZ(data, x, z)) return;
            // 其它类：同格已有独占件 → 也拒绝
            if (kind != MechStack.Exclusive && HasExclusiveAtXZ(data, x, z)) return;

            if (kind == MechStack.Stackable)
            {
                // 一格最多叠 9 个可叠加机关；到顶后再放无反应
                if (StackCountAtXZ(data, x, z) >= 9) return;

                if (_brush.storeKind == "object")
                {
                    int y = ground + StackCountAtXZ(data, x, z);   // 可叠加：落在已有件之上
                    var oe = new ObjectEntry { type = _brush.id, pos = new Int3(x, y, z) };
                    if (_brush.id == "slope_box") oe.dir = _mechDir;
                    data.objects.Add(oe);
                }
                else
                {
                    int player = _brush.id == "spawn" ? _mechPlayer : -1;

                    // 出生点编号唯一：同编号已存在 → 先把旧的挪掉（再算层高，避免把旧的算进去）
                    if (_brush.id == "spawn")
                    {
                        for (int i = data.markers.Count - 1; i >= 0; i--)
                        {
                            var mm = data.markers[i];
                            if (mm.type == "spawn" && mm.player == player) data.markers.RemoveAt(i);
                        }
                    }

                    int y = ground + StackCountAtXZ(data, x, z);
                    data.markers.Add(new MarkerEntry { type = _brush.id, pos = new Int3(x, y, z), player = player, color = "", height = 1 });
                }
                return;
            }

            // 标记类：每格限 1 个 **标记类**（同格的箱子 / 出生点等可叠加件不动它）。
            // 标记贴地（y = 地面高）、不占高度，所以叠在上面的东西照旧。
            for (int i = data.markers.Count - 1; i >= 0; i--)
            {
                var mm = data.markers[i];
                if (mm.pos.x != x || mm.pos.z != z) continue;

                // 标记类：清掉该格其它标记（出生点等可叠加件不替换）
                if (kind == MechStack.Marker && StackKindOf(mm.type) == MechStack.Marker)
                {
                    data.markers.RemoveAt(i);
                }
                // 独占类：清掉旧的可破坏墙（允许直接换高度 / 换颜色）
                else if (kind == MechStack.Exclusive && StackKindOf(mm.type) == MechStack.Exclusive)
                {
                    data.markers.RemoveAt(i);
                }
            }

            string color = (_brush.id == "unlock_wall" || _brush.id == "button") ? _mechColor.ToString() : "";
            int height = _brush.id == "unlock_wall" ? Mathf.Max(1, _mechHeight) : 1;
            data.markers.Add(new MarkerEntry { type = _brush.id, pos = new Int3(x, ground, z), player = -1, color = color, height = height });
        }

        // 矩形填充（一次编辑、一次撤销）
        void FillRect(Int3 a, Int3 b)
        {
            if (_asset == null) return;
            var data = _asset.data;
            int x0 = Mathf.Min(a.x, b.x), x1 = Mathf.Max(a.x, b.x);
            int z0 = Mathf.Min(a.z, b.z), z1 = Mathf.Max(a.z, b.z);

            bool erase = _mode == ToolMode.Erase;
            Edit(() =>
            {
                for (int x = x0; x <= x1; x++)
                {
                    for (int z = z0; z <= z1; z++)
                    {
                        // 擦除模式：每格擦一个；放置模式：放不下就跳过这格（"只放能放的"）
                        if (erase) EraseCell(data, x, z);
                        else ApplyBrush(data, x, z);
                    }
                }
            });
        }

        // 吸管：同时取该格的机关和地形；非虚空跳到放置，虚空跳到擦除
        void Pick(Int3 cell)
        {
            if (_asset == null) return;
            var data = _asset.data;
            int x = cell.x, z = cell.z;

            // 地形数据（总是取，之后手动切到地形分类也是这格的数据）
            var et = TerrainAtXZ(data, x, z);
            bool explicitVoid = et != null && et.type == "void";
            if (et == null || explicitVoid)
            {
                _terrainBrush = TerrainBrush.Base;
            }
            else
            {
                _terrainBrush = et.slope ? TerrainBrush.Slope : TerrainBrush.Block;
                _blockMaterialId = et.type;
                _blockHeight = et.pos.y + 1;
                if (et.slope) _blockSlopeDir = Mathf.Clamp(et.dir, 0, 3);
            }

            // 机关数据（有就取）
            var eo = ObjectAtXZ(data, x, z);
            var em = MarkerAtXZ(data, x, z);
            TileTypeDefinition mechDef = null;
            if (eo != null || em != null)
            {
                mechDef = _registry != null ? _registry.Get(eo != null ? eo.type : em.type) : null;
                if (mechDef != null) _brush = mechDef;

                // 物件：坡度箱还要取坡面朝向
                if (eo != null && eo.type == "slope_box") _mechDir = Mathf.Clamp(eo.dir, 0, 3);

                // 一并取颜色 / 高度
                if (em != null)
                {
                    int col;
                    if (int.TryParse(em.color, out col)) _mechColor = Mathf.Clamp(col, 1, MechanismColors.Count);
                    if (em.type == "unlock_wall") _mechHeight = Mathf.Max(1, em.height);
                    if (em.type == "spawn" && em.player > 0) _mechPlayer = Mathf.Clamp(em.player, 1, SpawnColors.Count);
                }
            }

            // 跳转：真虚空 → 擦除；否则 → 放置（有机关则切到机关分类）
            if (explicitVoid)
            {
                _mode = ToolMode.Erase;
                _category = "terrain";
            }
            else
            {
                _mode = ToolMode.Paint;
                _category = mechDef != null ? "mechanism" : "terrain";
            }
        }

        static TerrainEntry TerrainAtXZ(LevelData data, int x, int z)
        {
            for (int i = 0; i < data.terrain.Count; i++)
            {
                var t = data.terrain[i];
                if (t.pos.x == x && t.pos.z == z) return t;
            }
            return null;
        }

        // 该格最上面的物件 / 标记（叠放时返回最高的那个）
        static ObjectEntry ObjectAtXZ(LevelData data, int x, int z)
        {
            ObjectEntry best = null;
            for (int i = 0; i < data.objects.Count; i++)
            {
                var o = data.objects[i];
                if (o.pos.x != x || o.pos.z != z) continue;
                if (best == null || o.pos.y > best.pos.y) best = o;
            }
            return best;
        }

        static MarkerEntry MarkerAtXZ(LevelData data, int x, int z)
        {
            MarkerEntry best = null;
            for (int i = 0; i < data.markers.Count; i++)
            {
                var m = data.markers[i];
                if (m.pos.x != x || m.pos.z != z) continue;
                if (best == null || m.pos.y > best.pos.y) best = m;
            }
            return best;
        }

        static int WalkLevelAt(LevelData data, int x, int z)
        {
            int top = -1;
            bool has = false;
            bool isVoid = false;
            for (int i = 0; i < data.terrain.Count; i++)
            {
                var e = data.terrain[i];
                if (e.pos.x != x || e.pos.z != z) continue;
                has = true;
                if (e.type == "void") isVoid = true;
                else if (e.pos.y > top) top = e.pos.y;
            }

            if (isVoid) return 0;
            if (has && top >= 0) return top + 1;
            return data.baseHeight;
        }

        static long CellKey(int x, int z) { return ((long)x << 32) ^ (uint)z; }

        // 柱高改动后重排机关高度：
        //   标记类 / 独占类 → 贴地（y = 地面高）
        //   可叠加类 → 从地面高起，按原有上下顺序依次 +1（保持叠放关系）
        static void ResyncHeights(LevelData data)
        {
            var groups = new Dictionary<long, List<(int y, ObjectEntry o, MarkerEntry m)>>();
            var groundCache = new Dictionary<long, int>();

            for (int i = 0; i < data.objects.Count; i++)
            {
                var o = data.objects[i];
                long k = CellKey(o.pos.x, o.pos.z);
                List<(int, ObjectEntry, MarkerEntry)> l;
                if (!groups.TryGetValue(k, out l)) { l = new List<(int, ObjectEntry, MarkerEntry)>(); groups[k] = l; }
                l.Add((o.pos.y, o, null));
            }
            for (int i = 0; i < data.markers.Count; i++)
            {
                var m = data.markers[i];
                if (StackKindOf(m.type) != MechStack.Stackable)
                {
                    m.pos.y = WalkLevelAt(data, m.pos.x, m.pos.z);   // 贴地
                    continue;
                }
                long k = CellKey(m.pos.x, m.pos.z);
                List<(int, ObjectEntry, MarkerEntry)> l;
                if (!groups.TryGetValue(k, out l)) { l = new List<(int, ObjectEntry, MarkerEntry)>(); groups[k] = l; }
                l.Add((m.pos.y, null, m));
            }

            foreach (var kv in groups)
            {
                var list = kv.Value;
                list.Sort((a, b) => a.y.CompareTo(b.y));

                var first = list[0].o != null ? list[0].o.pos : list[0].m.pos;
                int ground = WalkLevelAt(data, first.x, first.z);

                for (int i = 0; i < list.Count; i++)
                {
                    int y = ground + i;
                    if (list[i].o != null) list[i].o.pos.y = y;
                    else list[i].m.pos.y = y;
                }
            }
        }

        // 已弃用（单格擦除已并入 FillRect：单点 = 1×1 矩形，拖动 = 矩形擦）
        // void Erase(Int3 cell)
        // {
        //     if (_asset == null) return;
        //     var data = _asset.data;
        //     int x = cell.x;
        //     int z = cell.z;
        //
        //     var eo = ObjectAtXZ(data, x, z);
        //     var em = MarkerAtXZ(data, x, z);
        //     var et = TerrainAtXZ(data, x, z);
        //
        //     if (_category == "terrain")
        //     {
        //         bool willChange;
        //         if (eo != null || em != null) willChange = true;
        //         else if (et != null) willChange = et.type != "void";
        //         else willChange = true; // 裸格 → 写成显式虚空
        //         if (!willChange) return;
        //     }
        //     else
        //     {
        //         if (eo == null && em == null) return;
        //     }
        //
        //     Edit(() => EraseCell(data, x, z));
        // }

        // 擦除单格（不含撤销/脏处理）；矩形擦除也复用它
        void EraseCell(LevelData data, int x, int z)
        {
            if (_category == "terrain")
            {
                // 地形没了 → 上面的机关失去支撑，一起消失
                RemoveObjectsAtXZ(data, x, z);
                RemoveMarkersAtXZ(data, x, z);
                RemoveTerrainAtXZ(data, x, z);

                // 显式虚空：标记"这是被挖掉的真虚空"（与裸格区分）
                data.terrain.Add(new TerrainEntry { type = "void", pos = new Int3(x, 0, z) });
            }
            else
            {
                // 机关：点一下删一个，从最上面那个开始（同高度时优先删箱子/出生点这类实体）
                EraseTopMech(data, x, z);
            }
        }

        static void EraseTopMech(LevelData data, int x, int z)
        {
            ObjectEntry topO = null;
            MarkerEntry topM = null;

            for (int i = 0; i < data.objects.Count; i++)
            {
                var o = data.objects[i];
                if (o.pos.x == x && o.pos.z == z && (topO == null || o.pos.y > topO.pos.y)) topO = o;
            }
            for (int i = 0; i < data.markers.Count; i++)
            {
                var m = data.markers[i];
                if (m.pos.x == x && m.pos.z == z && (topM == null || m.pos.y > topM.pos.y)) topM = m;
            }

            if (topO == null && topM == null) return;
            if (topO == null) { data.markers.Remove(topM); return; }
            if (topM == null) { data.objects.Remove(topO); return; }

            if (topO.pos.y >= topM.pos.y) data.objects.Remove(topO);
            else data.markers.Remove(topM);
        }

        static void RemoveTerrainAtXZ(LevelData data, int x, int z)
        {
            for (int i = data.terrain.Count - 1; i >= 0; i--)
            {
                var p = data.terrain[i].pos;
                if (p.x == x && p.z == z) data.terrain.RemoveAt(i);
            }
        }

        static void RemoveObjectsAtXZ(LevelData data, int x, int z)
        {
            for (int i = data.objects.Count - 1; i >= 0; i--)
            {
                var p = data.objects[i].pos;
                if (p.x == x && p.z == z) data.objects.RemoveAt(i);
            }
        }

        static void RemoveMarkersAtXZ(LevelData data, int x, int z)
        {
            for (int i = data.markers.Count - 1; i >= 0; i--)
            {
                var p = data.markers[i].pos;
                if (p.x == x && p.z == z) data.markers.RemoveAt(i);
            }
        }

        // ---------- 文件 ----------

        void NewLevelDialog()
        {
            if (!ConfirmDiscard()) return;

            var w = CreateInstance<NewLevelPopup>();
            w.owner = this;
            w.titleContent = new GUIContent("新建关卡");
            w.minSize = new Vector2(220f, 100f);
            w.maxSize = new Vector2(220f, 100f);
            w.ShowUtility();
        }

        // 延后到主窗口下一帧 OnGUI 开头执行
        public void CreateLevel(int len, int wid)
        {
            if (EditorApplication.isPlaying)
            {
                Debug.LogWarning("[关卡编辑器] 试玩中不能新建关卡，请先退出 Play。");
                return;
            }

            s_pendingCreate = true;
            s_pendingLen = len;
            s_pendingWid = wid;
            Repaint();
        }

        void ApplyCreateLevel(int len, int wid)
        {
            var data = new LevelData();
            data.id = "新建关卡";
            data.size = new Int3(Mathf.Clamp(len, 1, MaxSize), 2, Mathf.Clamp(wid, 1, MaxSize));
            data.baseHeight = 1;
            data.baseMaterial = "gray_light";

            _asset = ScriptableObject.CreateInstance<LevelAsset>();
            _asset.data = data;
            _path = null;
            _dirty = true;
            _solveTested = false;
            s_hasSaved = false;
            s_saved = null;
            s_undo.Clear();
            s_redo.Clear();
            s_propFresh = true;   // 属性面板按新关卡重建
            SceneView.RepaintAll();
        }

        // 关闭当前关卡：回到"未选关卡"的列表界面（延后到下一帧 Layout 执行，和开/新一致）
        void CloseLevel()
        {
            if (_asset == null) return;
            s_pendingClose = true;
            Repaint();
        }

        void ApplyCloseLevel()
        {
            _asset = null;
            _path = null;
            _dirty = false;
            _solveTested = false;
            _issues.Clear();
            s_hasSaved = false;
            s_saved = null;
            s_undo.Clear();
            s_redo.Clear();
            s_propFresh = true;   // 下次打开时属性面板重建
            SceneView.RepaintAll();
        }

        // 延后到主窗口下一帧 OnGUI 开头执行
        void OpenLevelPath(string path)
        {
            // 试玩期间不允许再打开关卡（否则运行时与编辑器场景会叠在一起）
            if (EditorApplication.isPlaying)
            {
                Debug.LogWarning("[关卡编辑器] 试玩中不能打开关卡，请先退出 Play。");
                return;
            }

            s_pendingOpen = path;
            Repaint();
        }

        void ApplyOpenLevelPath(string path)
        {
            var data = LevelIO.Load(path);
            if (data == null)
            {
                Debug.LogError("[关卡编辑器] 读取失败: " + path);
                return;
            }

            _asset = ScriptableObject.CreateInstance<LevelAsset>();
            _asset.data = data;
            _path = path;
            _dirty = false;
            _solveTested = false;
            _cellSize = 1f;
            s_hasSaved = true;
            s_saved = LevelIO.ToJson(data, false);
            s_undo.Clear();
            s_redo.Clear();
            s_propFresh = true;   // 属性面板按新关卡重建
            SceneView.RepaintAll();
        }

        // 改"关卡 ID" = 重命名关卡文件（id 必须等于文件名）。
        // 未保存过的新关卡只改内存里的 id；已保存的先弹确认，再 RenameAsset。
        void RenameLevel(string newId)
        {
            if (_asset == null) return;

            newId = (newId ?? "").Trim();
            if (newId.Length == 0 || newId == _asset.data.id) return;

            if (string.IsNullOrEmpty(_path))
            {
                Edit(() => _asset.data.id = newId);   // 首次保存时文件名仍以"另存为"对话框为准
                return;
            }

            bool ok = EditorUtility.DisplayDialog(
                "重命名关卡",
                "把关卡文件重命名为「" + newId + ".json」吗？\n\n注意：存档记录是按文件名存的，改名后这一关的通关进度会对不上。",
                "重命名", "取消");
            if (!ok) return;

            EndEditing();   // 抢焦点前先结束编辑，避免 Layout 被 ExitGUI 打断

            string err = AssetDatabase.RenameAsset(_path, newId);
            if (!string.IsNullOrEmpty(err))
            {
                EditorUtility.DisplayDialog("重命名失败", err, "好");
                return;
            }

            string dir = System.IO.Path.GetDirectoryName(_path).Replace('\\', '/');
            AssetDatabase.Refresh();

            _path = dir + "/" + newId + ".json";
            _asset.data.id = newId;
            _dirty = false;
            s_hasSaved = true;
            s_saved = LevelIO.ToJson(_asset.data, false);
            Debug.Log("[关卡编辑器] 已重命名为: " + _path);
            Repaint();
        }

        bool SaveLevel()
        {
            if (_asset == null) return true;
            if (string.IsNullOrEmpty(_path)) return SaveLevelAs();

            // 让 id 与文件名保持一致
            _asset.data.id = System.IO.Path.GetFileNameWithoutExtension(_path);

            int errs = CountErrors();
            if (errs > 0 && !EditorUtility.DisplayDialog("校验未通过",
                    "有 " + errs + " 个错误，仍要保存吗？", "仍要保存", "取消"))
            {
                return false;
            }

            LevelIO.Save(_path, _asset.data);
            AssetDatabase.Refresh();
            s_saved = LevelIO.ToJson(_asset.data, false);
            s_hasSaved = true;
            _dirty = false;
            Debug.Log("[关卡编辑器] 已保存: " + _path);
            return true;
        }

        void HandleSaveShortcut()
        {
            var e = Event.current;
            if (e == null || e.type != EventType.KeyDown) return;
            if (!(e.control || e.command)) return;

            if (e.keyCode == KeyCode.S) { SaveLevel(); e.Use(); }
            else if (e.keyCode == KeyCode.Z) { DoUndo(); e.Use(); }
            else if (e.keyCode == KeyCode.Y) { DoRedo(); e.Use(); }
        }

        bool SaveLevelAs()
        {
            if (_asset == null) return false;
            string dir = AbsDir(LevelsDir);
            string name = string.IsNullOrEmpty(_asset.data.id) ? "level" : _asset.data.id;
            string abs = EditorUtility.SaveFilePanel("保存关卡", dir, name + ".json", "json");
            if (string.IsNullOrEmpty(abs)) return false;

            _path = ToProjectPath(abs);
            return SaveLevel();
        }

        static string AbsDir(string assetPath)
        {
            return Path.Combine(Application.dataPath, assetPath.Substring("Assets/".Length)).Replace('\\', '/');
        }

        static string ToProjectPath(string abs)
        {
            abs = abs.Replace('\\', '/');
            string dp = Application.dataPath.Replace('\\', '/');
            if (abs.StartsWith(dp)) return "Assets" + abs.Substring(dp.Length);
            return abs;
        }
    }

    // 新建关卡的小弹窗：输入长(X)/宽(Z)
    public class NewLevelPopup : EditorWindow
    {
        public LevelEditorWindow owner;
        int _len = 5;
        int _wid = 5;

        void OnGUI()
        {
            EditorGUILayout.Space();
            _len = Mathf.Clamp(EditorGUILayout.IntField("长 (X)", _len), 1, LevelEditorWindow.MaxSize);
            _wid = Mathf.Clamp(EditorGUILayout.IntField("宽 (Z)", _wid), 1, LevelEditorWindow.MaxSize);
            EditorGUILayout.Space();

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("确定"))
            {
                if (owner != null) owner.CreateLevel(_len, _wid);
                Close();
            }
            if (GUILayout.Button("取消")) Close();
            EditorGUILayout.EndHorizontal();
        }
    }
}
