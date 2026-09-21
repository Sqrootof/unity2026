using System.Collections.Generic;
using System.IO;
using UnityEngine;

// 本地存档：每关记「最佳步数 + 理论最优步数」（成绩由二者推导，不单独存）。
// 开游戏读一次进内存缓存；只有记录真正变好时才写盘（通关后反复 R 重打不会频繁写）。

namespace Sokoban3D.Framework
{
    [System.Serializable]
    public class LevelRecord
    {
        public string id = "";
        public bool cleared = false;
        public int bestSteps = 0;      // 最佳（最少）步数
        public int optimalSteps = 0;   // 通关时算出的理论最优步数（0 = 未知）
    }

    [System.Serializable]
    public class SaveData
    {
        public int version = 1;
        public List<LevelRecord> levels = new List<LevelRecord>();
    }

    public static class SaveSystem
    {
        static SaveData _data;

        static string FilePath
        {
            get { return System.IO.Path.Combine(Application.persistentDataPath, "progress.json"); }
        }

        public static SaveData Data
        {
            get { if (_data == null) Load(); return _data; }
        }

        public static void Load()
        {
            _data = new SaveData();
            try
            {
                if (File.Exists(FilePath))
                {
                    var json = File.ReadAllText(FilePath);
                    var d = JsonUtility.FromJson<SaveData>(json);
                    if (d != null && d.levels != null) _data = d;
                }
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[SaveSystem] 读存档失败，按空存档处理：" + e.Message);
                _data = new SaveData();
            }
        }

        public static void Save()
        {
            try
            {
                var json = JsonUtility.ToJson(Data, true);
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, json, new System.Text.UTF8Encoding(false));
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(tmp, FilePath);
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[SaveSystem] 写存档失败：" + e.Message);
            }
        }

        public static LevelRecord Get(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            for (int i = 0; i < Data.levels.Count; i++)
            {
                if (Data.levels[i].id == id) return Data.levels[i];
            }
            return null;
        }

        public static bool IsCleared(string id)
        {
            var r = Get(id);
            return r != null && r.cleared;
        }

        // 完美判定（最佳步数 == 理论最优）—— 依赖评分，已注释
        // public static bool IsPerfect(string id)
        // {
        //     var r = Get(id);
        //     return r != null && r.cleared && r.optimalSteps > 0 && r.bestSteps <= r.optimalSteps;
        // }

        // 记录一次通关。返回 true = 有更新（调用方据此决定是否写盘）
        public static bool RecordClear(string id, int steps)
        {
            if (string.IsNullOrEmpty(id) || steps <= 0) return false;

            var r = Get(id);
            if (r == null)
            {
                r = new LevelRecord { id = id };
                Data.levels.Add(r);
            }

            bool changed = false;

            if (!r.cleared) { r.cleared = true; changed = true; }
            if (r.bestSteps <= 0 || steps < r.bestSteps) { r.bestSteps = steps; changed = true; }

            // 评分逻辑已注释：不再记录/更新理论最优步数
            return changed;
        }

        public static void Reset()
        {
            _data = new SaveData();
            try
            {
                if (File.Exists(FilePath)) File.Delete(FilePath);
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[SaveSystem] 清存档失败：" + e.Message);
            }
        }

        // 成绩 = 最优 / 最佳 × 100 —— 评分逻辑已注释
        // public static float Score(LevelRecord r)
        // {
        //     if (r == null || !r.cleared || r.bestSteps <= 0 || r.optimalSteps <= 0) return 0f;
        //     return (float)r.optimalSteps / r.bestSteps * 100f;
        // }
    }
}
