using System;
using System.Collections.Generic;
using Game.Data;

namespace Game.Core
{
    /// <summary>
    /// 背包：只管"某物品有多少个"。
    /// 物品 ID 复用配置表里的丹药 ID，后续材料也走这套。
    /// </summary>
    public sealed class InventorySystem
    {
        readonly Dictionary<string, int> _items = new Dictionary<string, int>(StringComparer.Ordinal);
        readonly RunData _run;

        public InventorySystem(RunData run)
        {
            _run = run ?? throw new ArgumentNullException(nameof(run));

            if (run.items != null)
            {
                foreach (var entry in run.items)
                {
                    if (entry == null || string.IsNullOrEmpty(entry.id) || entry.count <= 0) continue;
                    _items[entry.id] = entry.count;
                }
            }
        }

        public int Get(string itemId)
            => !string.IsNullOrEmpty(itemId) && _items.TryGetValue(itemId, out int count) ? count : 0;

        public bool Has(string itemId) => Get(itemId) > 0;

        /// <summary>增加数量；超过上限时返回 false 且不增加。</summary>
        public bool TryAdd(string itemId, int amount, int maxCarry = int.MaxValue)
        {
            if (string.IsNullOrEmpty(itemId) || amount <= 0) return false;

            int current = Get(itemId);
            if (current + amount > maxCarry) return false;

            _items[itemId] = current + amount;
            return true;
        }

        /// <summary>扣除数量；不足时返回 false 且不扣。</summary>
        public bool TryRemove(string itemId, int amount)
        {
            if (amount <= 0) return false;
            int current = Get(itemId);
            if (current < amount) return false;

            int next = current - amount;
            if (next == 0) _items.Remove(itemId);
            else _items[itemId] = next;
            return true;
        }

        /// <summary>清空背包（飞升重置用）。</summary>
        public void Clear()
        {
            _items.Clear();
            _run.items?.Clear();
        }

        /// <summary>写回存档结构（导出存档前调用）。</summary>
        public void ExportToSave()
        {
            _run.items.Clear();
            foreach (var pair in _items)
            {
                if (pair.Value <= 0) continue;
                _run.items.Add(new ItemCount { id = pair.Key, count = pair.Value });
            }
        }
    }
}
