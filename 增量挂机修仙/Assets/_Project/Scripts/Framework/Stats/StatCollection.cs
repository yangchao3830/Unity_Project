using System;
using System.Collections.Generic;
using Game.Framework.Numbers;

namespace Game.Framework.Stats
{
    /// <summary>
    /// 属性集合：按 ID 索引一组 Stat，供系统统一初始化、统一清理。
    /// 用字符串 ID 而不是 enum，是为了让 Framework 层完全不知道游戏有哪些属性；
    /// 游戏层自己定义 ID 常量（如 "CultivationPerSec"），框架只负责存取。
    /// </summary>
    public sealed class StatCollection
    {
        readonly Dictionary<string, Stat> _byId = new Dictionary<string, Stat>(16, StringComparer.Ordinal);
        readonly List<Stat> _stats = new List<Stat>(16);

        /// <summary>按注册顺序返回所有属性，便于遍历刷新。</summary>
        public IReadOnlyList<Stat> Stats => _stats;

        public int Count => _stats.Count;

        /// <summary>取属性，不存在则创建（首次调用时指定基础值）。</summary>
        public Stat GetOrCreate(string id, BigNumber baseValue = default)
        {
            if (string.IsNullOrEmpty(id)) throw new ArgumentException("属性 ID 不能为空", nameof(id));

            if (_byId.TryGetValue(id, out var existing)) return existing;

            var stat = new Stat(id, baseValue);
            _byId.Add(id, stat);
            _stats.Add(stat);
            return stat;
        }

        public bool TryGet(string id, out Stat stat) => _byId.TryGetValue(id, out stat);

        /// <summary>索引器：取不到会创建零基础值的属性，适合"先占位后配置"的场景。</summary>
        public Stat this[string id] => GetOrCreate(id);

        /// <summary>清空所有属性的修饰器（飞升重置时用，基础值需另行处理）。</summary>
        public void ClearAllModifiers()
        {
            for (int i = 0; i < _stats.Count; i++) _stats[i].ClearModifiers();
        }
    }
}
