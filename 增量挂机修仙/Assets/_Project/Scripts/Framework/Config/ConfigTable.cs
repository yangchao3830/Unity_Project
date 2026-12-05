using System;
using System.Collections.Generic;

namespace Game.Framework.Config
{
    /// <summary>
    /// 一张配置表：行数据 + ID 索引。
    ///
    /// 设计取舍：
    /// 1. 数值一律来自 JSON（策划改表不用开引擎、不用等域重载），SO 只留给少量结构化配置；
    /// 2. 加载时就把 ID 索引建好并做重复/空值校验 —— 配置错误必须在启动时炸，
    ///    不能等到玩家点了某个按钮才 NullReference；
    /// 3. 表对象不可变，运行时不会被误改。
    /// </summary>
    public sealed class ConfigTable<TRow>
    {
        readonly Dictionary<string, TRow> _byId;
        readonly List<TRow> _rows;

        public ConfigTable(string name, TRow[] rows, Func<TRow, string> idSelector)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("配置表必须有名字", nameof(name));
            if (rows == null) throw new ArgumentNullException(nameof(rows));
            if (idSelector == null) throw new ArgumentNullException(nameof(idSelector));

            Name = name;
            _rows = new List<TRow>(rows.Length);
            _byId = new Dictionary<string, TRow>(rows.Length, StringComparer.Ordinal);

            for (int i = 0; i < rows.Length; i++)
            {
                TRow row = rows[i];
                string id = idSelector(row);

                if (string.IsNullOrEmpty(id))
                    throw new InvalidOperationException($"配置表 {name} 第 {i + 1} 行的 ID 为空");

                if (_byId.ContainsKey(id))
                    throw new InvalidOperationException($"配置表 {name} 存在重复 ID：{id}");

                _byId.Add(id, row);
                _rows.Add(row);
            }
        }

        public string Name { get; }

        public int Count => _rows.Count;

        /// <summary>按表内顺序返回所有行（遍历 UI 列表时用）。</summary>
        public IReadOnlyList<TRow> Rows => _rows;

        /// <summary>按 ID 取行，缺失时抛异常并带上表名，便于定位是哪张表漏了配置。</summary>
        public TRow Get(string id)
        {
            if (string.IsNullOrEmpty(id))
                throw new ArgumentException($"查询 {Name} 时 ID 为空", nameof(id));

            if (_byId.TryGetValue(id, out var row)) return row;
            throw new KeyNotFoundException($"配置表 {Name} 中找不到 ID：{id}");
        }

        public bool TryGet(string id, out TRow row)
        {
            if (string.IsNullOrEmpty(id))
            {
                row = default;
                return false;
            }

            return _byId.TryGetValue(id, out row);
        }

        public bool Contains(string id) => !string.IsNullOrEmpty(id) && _byId.ContainsKey(id);
    }
}
