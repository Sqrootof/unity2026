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

        // 摆放常量（不做序列化，避免场景里残留旧值覆盖代码改动）
        const float LabelY = 1.13f;       // 编号 y：高过出生点蓝板 / 抵达点绿板（约 1.0~1.12）
        const float LabelZOffset = 1f;    // 相对入口格再往 +z 偏 1 格
        const float PromptY = 1.13f;      // "F" 的 y
        const float DataY = 1.13f;        // 关卡数据的 y
        const float DataZOffset = -2.5f;  // 在入口格 z-1（"F" 那格）再往下 1.5 格

        readonly List<GameObject> _labels = new List<GameObject>();
        GameObject _prompt;
        GameObject _dataText;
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
                SetText(go, LevelLabel(i));
                _labels.Add(go);
            }
            _builtFor = n;
        }

        // 编号取自关卡文件名（即关卡 id，如 "1-1"）
        string LevelLabel(int i)
        {
            var asset = manager.catalog != null ? manager.catalog.Get(i) : null;
            return asset != null ? asset.name : (i + 1).ToString();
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

        // "尚未通关" / "已通关　最佳成绩XX.XX"
        string LevelStatusText(int index)
        {
            var asset = manager.catalog != null ? manager.catalog.Get(index) : null;
            string id = asset != null ? asset.name : "";
            var r = SaveSystem.Get(id);
            if (r == null || !r.cleared) return "尚未通关";

            // 成绩逻辑已注释；改为显示最佳步数
            return r.bestSteps > 0 ? ("已通关　最佳步数 " + r.bestSteps) : "已通关";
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
