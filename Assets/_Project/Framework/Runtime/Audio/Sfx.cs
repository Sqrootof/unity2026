using UnityEngine;

// 音效接口：先把「事件 → 音频」的骨架搭好，音频资源以后再补。
// 所有 clip 留空时 Play 直接静默返回（不报错、不刷日志）；以后把 AudioClip 拖到对应字段即可，无需改代码。
//
// 用法：LevelManager 会保证场景里有一个 Sfx（若你已在 LevelManager 物体上手动加了 Sfx 并挂了 clip，则用它）。
//      代码里调用 Sfx.Play(SfxId.XXX)。

namespace Sokoban3D.Framework
{
    public enum SfxId
    {
        Move,       // 角色走一格
        Push,       // 推箱
        Fall,       // 角色 / 箱子下落
        Target,     // 箱子抵达目标
        Unlock,     // 可解锁墙消失
        Button,     // 踩到按钮
        Switch,     // 切换操控角色
        ClickOk,    // 点击寻路成功
        ClickFail,  // 点击不可达
        Win,        // 通关
        Undo,       // 撤销
        Reset,      // 重置
        EnterLevel, // 从主菜单进入关卡
    }

    public class Sfx : MonoBehaviour
    {
        public static Sfx Instance { get; private set; }

        [Header("播放")]
        [Range(0f, 1f)] public float volume = 1f;
        public int voices = 4;              // 同时可叠的音频源数量

        [Header("音频资源（留空 = 静音，之后再补）")]
        public AudioClip move;
        public AudioClip push;
        public AudioClip fall;
        public AudioClip target;
        public AudioClip unlock;
        public AudioClip button;
        public AudioClip switchChar;
        public AudioClip clickOk;
        public AudioClip clickFail;
        public AudioClip win;
        public AudioClip undo;
        public AudioClip reset;
        public AudioClip enterLevel;

        [Header("调试")]
        public bool logMissing = false;     // 打开后：播放到空 clip 会打日志

        AudioSource[] _sources;
        int _next;

        void Awake()
        {
            Instance = this;

            int n = Mathf.Max(1, voices);
            _sources = new AudioSource[n];
            for (int i = 0; i < n; i++)
            {
                var s = gameObject.AddComponent<AudioSource>();
                s.playOnAwake = false;
                s.spatialBlend = 0f;        // 2D 音效
                s.volume = volume;
                _sources[i] = s;
            }
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public static void Play(SfxId id)
        {
            if (Instance != null) Instance.PlayInternal(id);
        }

        void PlayInternal(SfxId id)
        {
            var clip = ClipOf(id);
            if (clip == null)
            {
// [已注释]                 if (logMissing) Debug.Log("[Sfx] 未配置音频：" + id);
                return;
            }
            if (_sources == null || _sources.Length == 0) return;

            var s = _sources[_next];
            _next = (_next + 1) % _sources.Length;
            s.volume = volume;
            s.PlayOneShot(clip, volume);
        }

        AudioClip ClipOf(SfxId id)
        {
            switch (id)
            {
                case SfxId.Move: return move;
                case SfxId.Push: return push;
                case SfxId.Fall: return fall;
                case SfxId.Target: return target;
                case SfxId.Unlock: return unlock;
                case SfxId.Button: return button;
                case SfxId.Switch: return switchChar;
                case SfxId.ClickOk: return clickOk;
                case SfxId.ClickFail: return clickFail;
                case SfxId.Win: return win;
                case SfxId.Undo: return undo;
                case SfxId.Reset: return reset;
                case SfxId.EnterLevel: return enterLevel;
                default: return null;
            }
        }
    }
}
