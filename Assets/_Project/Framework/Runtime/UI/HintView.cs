using TMPro;
using UnityEngine;

// 关卡提示：在关卡"左下角格（0,0）往 -z 偏 1.5 格"的位置，显示一段世界空间文字。
// 与底面上层齐平、左对齐、固定字号、不自动换行（只认显式 \n）、向右侧延伸。
// 主菜单 / 提示为空时不显示。

namespace Sokoban3D.Framework
{
    public class HintView : MonoBehaviour
    {
        public LevelManager manager;
        public GameObject hintPrefab;     // 留空则用代码生成一个 TMP

        const float FontSize = 3.6f;      // 固定字号（原 6 的 60%）
        const float X = -0.5f;            // 相对左下角格往 -x 偏 0.5 格
        const float ZOffset = -1.2f;      // 相对左下角格往 -z 偏 1.2 格

        GameObject _go;
        TextMeshPro _text;
        string _shown;

        void Awake()
        {
            if (manager == null) manager = FindObjectOfType<LevelManager>();
        }

        void Update()
        {
            if (manager == null || manager.builder == null || manager.Model == null)
            {
                Hide();
                return;
            }

            string hint = manager.builder.Data != null ? manager.builder.Data.hint : "";

            if (manager.IsMenu || string.IsNullOrEmpty(hint))
            {
                Hide();
                return;
            }

            Ensure();
            if (_go == null) return;

            if (!_go.activeSelf) _go.SetActive(true);

            if (_shown != hint)
            {
                _shown = hint;
                if (_text != null) _text.text = hint;
            }

            // 高度取"底面上层"= 关卡的底面高度（不能用角落格的地形高：那格可能是洞）
            float cs = manager.CellSize;
            int baseTop = manager.builder.Data != null ? Mathf.Max(1, manager.builder.Data.baseHeight) : 1;
            _go.transform.position = new Vector3(X, baseTop * cs, ZOffset * cs);
        }

        void Ensure()
        {
            if (_go != null) return;

            if (hintPrefab != null)
            {
                _go = Instantiate(hintPrefab, transform);
                _go.name = "LevelHint";
                _text = _go.GetComponentInChildren<TextMeshPro>();
                return;
            }

            if (TMP_Settings.defaultFontAsset == null) return;

            _go = new GameObject("LevelHint");
            _go.transform.SetParent(transform, false);
            _go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);   // 平躺

            _text = _go.AddComponent<TextMeshPro>();
            _text.font = TMP_Settings.defaultFontAsset;
            _text.fontSize = FontSize;
            _text.alignment = TextAlignmentOptions.TopLeft;
            _text.enableWordWrapping = false;
            _text.color = Color.white;

            var rt = _text.rectTransform;
            rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(80f, 20f);
        }

        void Hide()
        {
            if (_go != null && _go.activeSelf) _go.SetActive(false);
        }
    }
}
