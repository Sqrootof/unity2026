using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// 游玩态 / 主菜单 UI（uGUI + TextMeshPro，运行时生成）：
//  关卡组：左上 关卡名·步数·推数·目标进度；右上 撤销/重置/返回主菜单/键位介绍/投影；键位面板
//  菜单组：右上 退出游戏 / 投影
// Tab 也可切换投影（透视 / 正交）。

namespace Sokoban3D.Framework
{
    public class LevelHud : MonoBehaviour
    {
        public LevelManager manager;

        Canvas _canvas;
        GameObject _levelGroup, _menuGroup;
        TMP_Text _title, _steps, _progress;   // 只用步数指标，推数已去掉
        Button _undoBtn;
        RectTransform _hintPanel;
        TMP_Text _projLabelLevel, _projLabelMenu;
        TMP_Text _winLabelMenu;

        RectTransform _resultPanel;
        TMP_Text _resultMain, _resultScore;
        Button _nextBtn;
        TMP_Text _nextLabel;
        TMP_Text _menuTitle, _menuSub;

        const float BtnW = 150f;
        const float BtnH = 44f;
        const float BtnGap = 8f;
        const float Margin = 24f;

        // 键位介绍面板
        const float HintPad = 12f;      // 面板内边距
        const float HintLineH = 26f;    // 每行高（24 号字的实际行高约 29 → 原来 30 会在底部留白）
        const float HintKeyW = 110f;    // 按键列宽
        const float HintFuncW = 150f;   // 功能列宽
        const float HintColGap = 12f;   // 两列间距

        // "按键|功能"，一行一条
        static readonly string[] HintRows =
        {
            "W A S D|移动",
            "Q E|旋转视角",
            "滚轮|缩放",
            "Tab|切换投影方式",
            "F|切换角色",
            "左键|切换角色",
            "左键|自动寻路至可",
            "|往返点位",
            "Shift|显示可达点位",
            "R|撤销",
            "P|重置",
            "Esc|返回主菜单",
            "[|上一关",
            "]|下一关",
        };

        void Awake()
        {
            if (manager == null) manager = FindObjectOfType<LevelManager>();
        }

        void Start()
        {
            Build();
        }

        void Update()
        {
            if (manager == null || _canvas == null) return;

            bool menu = manager.IsMenu;
            if (_levelGroup != null && _levelGroup.activeSelf == menu) _levelGroup.SetActive(!menu);
            if (_menuGroup != null && _menuGroup.activeSelf != menu) _menuGroup.SetActive(menu);

            string proj = manager.IsOrthographic ? "投影：正交" : "投影：透视";
            if (_projLabelLevel != null && _projLabelLevel.text != proj) _projLabelLevel.text = proj;
            if (_projLabelMenu != null && _projLabelMenu.text != proj) _projLabelMenu.text = proj;

            // 窗口模式按钮文字 = 当前模式
            string win = manager.IsFullscreenWindow ? "全屏窗口" : "自由窗口";
            if (_winLabelMenu != null && _winLabelMenu.text != win) _winLabelMenu.text = win;

            if (menu)
            {
                UpdateMenuStats();
                return;
            }

            _title.text = manager.CurrentLevelName + "   " + manager.CurrentLevelTitle;
            _steps.text = "步数：" + manager.Steps;
            _progress.text = "目标进度：" + manager.TargetsDone + "/" + manager.TargetTotal;

            if (_undoBtn != null) _undoBtn.interactable = manager.CanUndo;

            bool done = manager.IsSolved;
            if (_resultPanel != null && _resultPanel.gameObject.activeSelf != done) _resultPanel.gameObject.SetActive(done);
            if (done) UpdateResult();
        }

        // 主菜单左上角：通关 x/n（"完美通关"依赖评分，已注释）
        void UpdateMenuStats()
        {
            if (_menuSub == null) return;

            int n = manager.catalog != null ? manager.catalog.Count : 0;
            int cleared = 0;
            for (int i = 0; i < n; i++)
            {
                var asset = manager.catalog.Get(i);
                string id = asset != null ? asset.name : "";
                if (SaveSystem.IsCleared(id)) cleared++;
            }

            string s = "通关 " + cleared + "/" + n;
            if (_menuSub.text != s) _menuSub.text = s;
        }

        void UpdateResult()
        {
            _resultMain.text = "所用步数 " + manager.Steps;

            // 评分逻辑已注释（最优步数 / 成绩不再显示）
            if (_resultScore != null) _resultScore.text = "";

            // 后面还有关 → "下一关"；已经是最后一关 → "返回主菜单"
            if (_nextBtn != null)
            {
                _nextBtn.interactable = true;
                string label = manager.HasNextLevel ? "下一关" : "返回主菜单";
                if (_nextLabel != null && _nextLabel.text != label) _nextLabel.text = label;
            }
        }

        void Build()
        {
            if (manager == null) manager = FindObjectOfType<LevelManager>();
            if (manager == null) return;
            if (TMP_Settings.defaultFontAsset == null)
            {
// [已注释]                 Debug.LogWarning("[LevelHud] 未导入 TMP Essential Resources（Window > TextMeshPro > Import TMP Essential Resources）");
            }

            var cgo = new GameObject("LevelHudCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            cgo.transform.SetParent(transform, false);
            _canvas = cgo.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;

            var scaler = cgo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            if (FindObjectOfType<EventSystem>() == null)
            {
                new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
            }

            // ================= 关卡组 =================
            _levelGroup = MakeGroup(cgo.transform, "LevelGroup");

            _title = MakeText(_levelGroup.transform, new Vector2(Margin, -Margin), 900f, 34f, 32f, TextAlignmentOptions.Left);
            _steps = MakeText(_levelGroup.transform, new Vector2(Margin, -Margin - 44f), 400f, 30f, 24f, TextAlignmentOptions.Left);
            _progress = MakeText(_levelGroup.transform, new Vector2(Margin, -Margin - 80f), 400f, 30f, 24f, TextAlignmentOptions.Left);

            // 右上按钮（**从左往右**：撤销 / 重置 / 顺时针90° / 逆时针90° / 重置视角 / 投影 / 键位介绍 / 返回主菜单）
            // RightX(n) 是从右边缘往左数，所以这里的索引要倒着写。
            float y = -Margin;
            _undoBtn = MakeButton(_levelGroup.transform, new Vector2(RightX(7), y), "撤销", OnUndo);
            MakeButton(_levelGroup.transform, new Vector2(RightX(6), y), "重置", OnReset);
            MakeButton(_levelGroup.transform, new Vector2(RightX(5), y), "顺时针90°", () => RotateCamera(-1));
            MakeButton(_levelGroup.transform, new Vector2(RightX(4), y), "逆时针90°", () => RotateCamera(+1));
            MakeButton(_levelGroup.transform, new Vector2(RightX(3), y), "重置视角", OnResetView);
            var bProj = MakeButton(_levelGroup.transform, new Vector2(RightX(2), y), "投影：透视", OnToggleProjection);
            _projLabelLevel = bProj.GetComponentInChildren<TMP_Text>();
            MakeButton(_levelGroup.transform, new Vector2(RightX(1), y), "键位介绍", ToggleHints);
            MakeButton(_levelGroup.transform, new Vector2(RightX(0), y), "返回主菜单", OnBackToMenu);

            // 键位面板：左列=按键，右列=功能（在按钮下方）
            int rows = HintRows.Length;
            float panelW = HintKeyW + HintColGap + HintFuncW + HintPad * 2f;
            float panelH = rows * HintLineH + HintPad * 2f;

            _hintPanel = MakePanel(_levelGroup.transform, new Vector2(1f, 1f), new Vector2(-Margin, y - BtnH - 12f), panelW, panelH);
            MakeColumn(_hintPanel, new Vector2(HintPad, -HintPad), HintKeyW, rows, true);
            MakeColumn(_hintPanel, new Vector2(HintPad + HintKeyW + HintColGap, -HintPad), HintFuncW, rows, false);
            _hintPanel.gameObject.SetActive(false);

            // ---- 通关结算（右下角，默认隐藏）----
            _resultPanel = MakePanel(_levelGroup.transform, new Vector2(1f, 0f), new Vector2(-Margin, Margin), 460f, 240f);

            var rTitle = MakeText(_resultPanel, new Vector2(20f, -14f), 420f, 50f, 40f, TextAlignmentOptions.Left);
            rTitle.text = "通关！";
            _resultMain = MakeText(_resultPanel, new Vector2(20f, -70f), 420f, 30f, 26f, TextAlignmentOptions.Left);
            _resultScore = MakeText(_resultPanel, new Vector2(20f, -106f), 420f, 80f, 20f, TextAlignmentOptions.TopLeft);
            _nextBtn = MakeButtonCore(_resultPanel, new Vector2(1f, 0f), new Vector2(-20f, 18f), 150f, 44f, "下一关", OnNextLevel);
            _nextLabel = _nextBtn.GetComponentInChildren<TMP_Text>();

            _resultPanel.gameObject.SetActive(false);

            // ================= 菜单组 =================
            _menuGroup = MakeGroup(cgo.transform, "MenuGroup");

            // 左上：项目名 + 进度
            _menuTitle = MakeText(_menuGroup.transform, new Vector2(Margin, -Margin), 800f, 64f, 52f, TextAlignmentOptions.Left);
            _menuTitle.text = "推箱子";
            _menuSub = MakeText(_menuGroup.transform, new Vector2(Margin, -Margin - 72f), 800f, 30f, 24f, TextAlignmentOptions.Left);

            // 从右往左：退出游戏 / 窗口模式 / 投影 / 重置视角
            MakeButton(_menuGroup.transform, new Vector2(RightX(0), -Margin), "退出游戏", OnQuit);
            var mWin = MakeButton(_menuGroup.transform, new Vector2(RightX(1), -Margin), "全屏窗口", OnToggleWindowMode);
            _winLabelMenu = mWin.GetComponentInChildren<TMP_Text>();
            var mProj = MakeButton(_menuGroup.transform, new Vector2(RightX(2), -Margin), "投影：透视", OnToggleProjection);
            _projLabelMenu = mProj.GetComponentInChildren<TMP_Text>();
            MakeButton(_menuGroup.transform, new Vector2(RightX(3), -Margin), "重置视角", OnResetView);

            _menuGroup.SetActive(false);
        }

        static float RightX(int indexFromRight)
        {
            return -Margin - indexFromRight * (BtnW + BtnGap);
        }

        // ---------- 控件 ----------

        GameObject MakeGroup(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            return go;
        }

        TMP_Text MakeText(Transform parent, Vector2 topLeftPos, float w, float h, float fontSize, TextAlignmentOptions align)
        {
            var go = new GameObject("Text", typeof(RectTransform));
            go.transform.SetParent(parent, false);

            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = topLeftPos;
            rt.sizeDelta = new Vector2(w, h);

            var t = go.AddComponent<TextMeshProUGUI>();
            ApplyDefaultFont(t);
            t.fontSize = fontSize;
            t.alignment = align;
            t.color = Color.white;
            t.text = "";
            return t;
        }

        static void ApplyDefaultFont(TMP_Text t)
        {
            if (TMP_Settings.defaultFontAsset != null) t.font = TMP_Settings.defaultFontAsset;
        }

        TMP_Text MakeChildText(Transform parent, float pad, string text, float fontSize, TextAlignmentOptions align)
        {
            var go = new GameObject("Text", typeof(RectTransform));
            go.transform.SetParent(parent, false);

            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(pad, pad);
            rt.offsetMax = new Vector2(-pad, -pad);

            var t = go.AddComponent<TextMeshProUGUI>();
            ApplyDefaultFont(t);
            t.fontSize = fontSize;
            t.alignment = align;
            t.color = Color.white;
            t.text = text;
            return t;
        }

        RectTransform MakePanel(Transform parent, Vector2 anchor, Vector2 pos, float w, float h)
        {
            var go = new GameObject("Panel", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);

            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = anchor;
            rt.pivot = anchor;
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(w, h);

            var img = go.GetComponent<Image>();
            img.color = new Color(0f, 0f, 0f, 0.55f);
            return rt;
        }

        Button MakeButton(Transform parent, Vector2 topRightPos, string label, UnityEngine.Events.UnityAction onClick)
        {
            return MakeButtonCore(parent, new Vector2(1f, 1f), topRightPos, BtnW, BtnH, label, onClick);
        }

        Button MakeButtonCore(Transform parent, Vector2 anchor, Vector2 pos, float w, float h, string label,
                              UnityEngine.Events.UnityAction onClick)
        {
            var go = new GameObject("Btn_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);

            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = anchor;
            rt.pivot = anchor;
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(w, h);

            var img = go.GetComponent<Image>();
            img.color = Color.white;   // 观感全部交给 ColorBlock（否则会与 Image.color 的 alpha 相乘）

            var btn = go.GetComponent<Button>();
            btn.targetGraphic = img;
            btn.navigation = new Navigation { mode = Navigation.Mode.None };   // 不残留在"选中"态

            var colors = btn.colors;
            colors.normalColor = new Color(1f, 1f, 1f, 0.14f);
            colors.highlightedColor = new Color(1f, 1f, 1f, 0.30f);
            colors.pressedColor = new Color(1f, 1f, 1f, 0.45f);
            colors.selectedColor = new Color(1f, 1f, 1f, 0.14f);
            colors.disabledColor = new Color(1f, 1f, 1f, 0.05f);
            colors.fadeDuration = 0f;
            btn.colors = colors;

            btn.onClick.AddListener(Deselect);   // 点完清掉 EventSystem 选中，悬浮变色就恢复
            if (onClick != null) btn.onClick.AddListener(onClick);

            MakeChildText(go.transform, 0f, label, 24f, TextAlignmentOptions.Center);
            return btn;
        }

        // 键位面板的一列：keyCol=true 取 "|" 左边（按键），否则取右边（功能）
        TMP_Text MakeColumn(Transform parent, Vector2 topLeft, float w, int rows, bool keyCol)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < rows; i++)
            {
                if (i > 0) sb.Append('\n');
                sb.Append(SplitRow(HintRows[i], keyCol));
            }

            var go = new GameObject(keyCol ? "Keys" : "Funcs", typeof(RectTransform));
            go.transform.SetParent(parent, false);

            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = topLeft;
            rt.sizeDelta = new Vector2(w, rows * HintLineH);

            var t = go.AddComponent<TextMeshProUGUI>();
            ApplyDefaultFont(t);
            t.text = sb.ToString();
            t.fontSize = 24f;
            t.alignment = TextAlignmentOptions.TopLeft;

            // 让"实际行距"正好等于 HintLineH：TMP 默认行距 = 字体自身行高（≈1.25×字号 ≈ 30），
            // 与 26 不一致时要么底部留白、要么溢出。这里按字体度量把差值补进 lineSpacing。
            var fa = t.font;   // TMP_Text 上字体属性叫 font（类型是 TMP_FontAsset）
            var fi = fa != null ? fa.faceInfo : default;
            float fontLine = (fi.pointSize > 0) ? fi.lineHeight / fi.pointSize * t.fontSize : HintLineH;
            t.lineSpacing = HintLineH - fontLine;
            t.color = Color.white;
            t.enableWordWrapping = false;
            return t;
        }

        static string SplitRow(string row, bool left)
        {
            int p = row.IndexOf('|');
            if (p < 0) return left ? row : "";
            return left ? row.Substring(0, p) : row.Substring(p + 1);
        }

        // ---------- 回调 ----------

        static void Deselect()
        {
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        }

        void OnUndo()
        {
            if (manager != null) manager.Undo();
        }

        void OnReset()
        {
            if (manager != null) manager.ResetLevel();
        }

        void OnBackToMenu()
        {
            if (manager != null) manager.ReturnToMenu();
        }

        void OnToggleProjection()
        {
            if (manager != null) manager.ToggleProjection();
        }

        void OnResetView()
        {
            if (manager != null) manager.ResetCameraView();
        }

        // 顺时针 / 逆时针 90°（+1 / -1）
        void RotateCamera(int dir)
        {
            if (manager != null) manager.RotateCameraStep(dir);
        }

        // 全屏窗口 ↔ 自由窗口（可拉伸，最小 480x270）
        void OnToggleWindowMode()
        {
            if (manager != null) manager.ToggleWindowMode();
        }

        void OnNextLevel()
        {
            if (manager == null) return;
            if (manager.HasNextLevel) manager.NextLevel();
            else manager.ReturnToMenu();
        }

        void OnQuit()
        {
            if (manager != null) manager.QuitGame();
        }

        void ToggleHints()
        {
            if (_hintPanel != null) _hintPanel.gameObject.SetActive(!_hintPanel.gameObject.activeSelf);
        }
    }
}
