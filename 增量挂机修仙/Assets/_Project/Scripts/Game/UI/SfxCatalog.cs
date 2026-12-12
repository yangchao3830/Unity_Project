using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.UI
{
    /// <summary>
    /// 音效表：SfxId → clip + 单条音量。放在 Resources 之外由 GameAudio 序列化引用，
    /// 缺失条目在运行时静默跳过，因此可以先接代码、后补音频。
    /// </summary>
    [CreateAssetMenu(fileName = "SfxCatalog", menuName = "Game/Audio/Sfx Catalog")]
    public sealed class SfxCatalog : ScriptableObject
    {
        [Serializable]
        public struct Entry
        {
            public SfxId id;
            public AudioClip clip;
            [Range(0f, 1f)] public float volume;
        }

        [SerializeField] Entry[] entries = Array.Empty<Entry>();

        Dictionary<SfxId, Entry> _lookup;

        public bool TryGet(SfxId id, out AudioClip clip, out float volume)
        {
            clip = null;
            volume = 1f;
            if (id == SfxId.None) return false;

            if (_lookup == null)
            {
                _lookup = new Dictionary<SfxId, Entry>(entries?.Length ?? 0);
                if (entries != null)
                {
                    // 重复 ID 以第一条为准，避免手滑录入后出现不确定行为
                    for (int i = 0; i < entries.Length; i++)
                        if (!_lookup.ContainsKey(entries[i].id)) _lookup.Add(entries[i].id, entries[i]);
                }
            }

            if (!_lookup.TryGetValue(id, out Entry entry) || entry.clip == null) return false;
            clip = entry.clip;
            volume = entry.volume <= 0f ? 1f : entry.volume;
            return true;
        }

#if UNITY_EDITOR
        /// <summary>编辑器侧补录用：返回可写条目数组。</summary>
        public Entry[] EditorEntries => entries;

        public void EditorSetEntries(Entry[] value)
        {
            entries = value ?? Array.Empty<Entry>();
            _lookup = null;
        }

        public bool EditorContains(SfxId id)
        {
            if (entries == null) return false;
            for (int i = 0; i < entries.Length; i++) if (entries[i].id == id) return true;
            return false;
        }
#endif
    }
}
