using System.Collections.Generic;
using TMPro;
using UnityEngine;

// 主菜单的世界空间提示（不使用任何屏幕 UI）：
//  - 每个入口的上方（+z 一格）浮一个白色关卡编号，平躺在 XZ 面（y = 1）
//  - 玩家踩在入口格上时，其 z-1 格浮现一个白色 "F"
// 外观（字体 / 字号 / 材质）全部由预制体决定，本脚本只负责摆放与显隐。

namespace Sokoban3D.Framework
{
    public class MenuPresenter : MonoBehaviour
    {
        public LevelManager manager;

        [Header("预制体（各含一个 TextMeshPro）")]
        public GameObject labelPrefab;    // 关卡编号
        public GameObject promptPrefab;   // "F" 提示
        public GameObject dataPrefab;     // 关卡数据（留空则复用 labelPrefab）
        public GameObject hintPrefab;     // 开局提示（留空则复用 labelPrefab）

        // 摆放常量（不做序列化，避免场景里残留旧值覆盖代码改动）
        const float LabelY = 1.13f;       // 编号 y：高过出生点蓝板 / 抵达点绿板（约 1.0~1.12）
        const float LabelZOffset = 1f;    // 相对入口格再往 +z 偏 1 格
        const float PromptY = 1.13f;      // "F" 的 y
        const float DataY = 1.13f;        // 关卡数据的 y
        const float DataZOffset = -2.5f;  // 在入口格 z-1（"F" 那格）再往下 1.5 格

        readonly List<GameObject> _labels = new List<GameObject>();
        GameObject _prompt;
        GameObject _dataText;
        GameObject _hint;
        int _builtFor = -1;

        void Awake()
        {
            if (manager == null) manager = FindObjectOfType<LevelManager>();
        }

        void Update()
        {
            if (manager == null) return;

            int n = manager.MenuLevelCount;
            if (!manager.IsMenu || n <= 0)
            {
                Hide();
                return;
            }

            BuildLabels(n);
            UpdatePrompt(n);
            UpdateStartHint();
        }

        // 开局提示：锚点**写死在左下角那一格 (0,0)**——不随"进出关卡后主菜单重建出生点"而变化；
        // 显示条件只有一条：角色此刻正站在这格上（离开就隐藏）。
        // y 与关卡提示（HintView 的 y = max(1, 底面高度)）大致同高。
        const float HintY = 1.0f;
        const float HintZOffset = -1f;   // 往 -z（朝相机一侧）偏一格

        void UpdateStartHint()
        {
            // 固定锚点：左下角格子（不要再去 Model 里找 spawn，那个会被"返回菜单"改成入口下方）
            const int AnchorX = 0;
            const int AnchorZ = 0;
            Int3 cell = manager.PlayerCell;
            bool on = cell.x == AnchorX && cell.z == AnchorZ;

            var prefab = hintPrefab != null ? hintPrefab : labelPrefab;
            if (prefab == null) return;

            if (_hint == null)
            {
                if (!on) return;
                _hint = Instantiate(prefab, transform);
                _hint.name = "StartHint";
                _hint.transform.position = new Vector3(AnchorX, HintY, AnchorZ + HintZOffset);
                SetText(_hint, "WASD/鼠标左键移动角色");
            }

            _hint.SetActive(on);
        }

        void BuildLabels(int n)
        {
            if (_builtFor == n && _labels.Count == n) return;

            ClearLabels();
            if (labelPrefab == null) return;

            for (int i = 0; i < n; i++)
            {
                // 入口在第 i+1 列（最左列是出生点）；编号浮在该入口 +z 一格
                var go = Instantiate(labelPrefab, transform);
                go.name = "LevelLabel " + i;
                go.transform.position = new Vector3(i + 1, LabelY, 1f + LabelZOffset);
                SetText(go, (i + 1).ToString());   // 显示自动序号 1..n（不再显示关卡 ID）
                _labels.Add(go);
            }
            _builtFor = n;
        }

        // 已弃用：入口上方改为显示自动序号（1..n），不再显示关卡 ID
        // string LevelLabel(int i)
        // {
        //     var asset = manager.catalog != null ? manager.catalog.Get(i) : null;
        //     return asset != null ? asset.name : (i + 1).ToString();
        // }

        // 关卡名称（读 JSON 的 name 字段；空则回退到文件名），带缓存，避免每帧解析
        readonly Dictionary<int, string> _nameCache = new Dictionary<int, string>();

        string LevelName(int index)
        {
            string s;
            if (_nameCache.TryGetValue(index, out s)) return s;

            s = "";
            var asset = manager.catalog != null ? manager.catalog.Get(index) : null;
            if (asset != null)
            {
                var d = LevelIO.FromJson(asset.text);
                s = (d != null && !string.IsNullOrEmpty(d.name)) ? d.name : asset.name;
            }
            _nameCache[index] = s;
            return s;
        }

        void UpdatePrompt(int n)
        {
            Int3 cell = manager.PlayerCell;
            bool on = cell.z == 1 && cell.x >= 1 && cell.x <= n;   // 入口从第 1 列起

            // "F" 提示（入口格 z-1）
            if (_prompt == null)
            {
                if (!on || promptPrefab == null) return;
                _prompt = Instantiate(promptPrefab, transform);
                _prompt.name = "FPrompt";
            }

            _prompt.SetActive(on);
            if (on) _prompt.transform.position = new Vector3(cell.x, PromptY, cell.z - 1);

            // 该关数据（"F" 下方 1.5 格）
            var prefab = dataPrefab != null ? dataPrefab : labelPrefab;
            if (_dataText == null)
            {
                if (!on || prefab == null) return;
                _dataText = Instantiate(prefab, transform);
                _dataText.name = "LevelData";
            }

            _dataText.SetActive(on);
            if (on)
            {
                _dataText.transform.position = new Vector3(cell.x, DataY, cell.z + DataZOffset);
                SetText(_dataText, LevelStatusText(cell.x - 1));
            }
        }

        // 两行：第一行关卡名称，第二行 是否通关（通关且记录到步数时带上最佳步数）
        string LevelStatusText(int index)
        {
            var asset = manager.catalog != null ? manager.catalog.Get(index) : null;
            string id = asset != null ? asset.name : "";

            var r = SaveSystem.Get(id);
            bool cleared = r != null && r.cleared;

            string line = cleared
                ? (r.bestSteps > 0 ? ("已通关　最佳步数 " + r.bestSteps) : "已通关")
                : "尚未通关";

            string name = LevelName(index);
            return string.IsNullOrEmpty(name) ? line : (name + "\n" + line);
        }

        static void SetText(GameObject go, string text)
        {
            var tmp = go.GetComponentInChildren<TextMeshPro>();
            if (tmp != null) tmp.text = text;
        }

        void Hide()
        {
            ClearLabels();
            if (_prompt != null) _prompt.SetActive(false);
            if (_dataText != null) _dataText.SetActive(false);
            if (_hint != null) _hint.SetActive(false);
        }

        void ClearLabels()
        {
            for (int i = 0; i < _labels.Count; i++)
            {
                if (_labels[i] != null) Destroy(_labels[i]);
            }
            _labels.Clear();
            _builtFor = -1;
        }
    }
}
