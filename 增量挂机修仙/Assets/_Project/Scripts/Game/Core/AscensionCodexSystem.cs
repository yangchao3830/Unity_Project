using System;
using System.Collections.Generic;
using Game.Data;
using Game.Framework.Numbers;
using Game.Framework.Systems;

namespace Game.Core
{
    /// <summary>
    /// 修炼图鉴：飞升台里用天赋点一次性买断的收藏件，每件带一条永久属性加成。
    ///
    /// 与 CodexSystem（境界/法宝/Boss 的被动收录展示）不同，这里是主动兑换的强化系统；
    /// 已购条目记在 meta（永久区），飞升不清空，加成在 GameSession.RebuildStats 里
    /// 随天赋一起重挂（GameStats.Rebuild 的 ascensionCodex 参数）。
    /// </summary>
    public sealed class AscensionCodexSystem
    {
        readonly GameConfigs _configs;
        readonly MetaData _meta;
        readonly CurrencySystem _currencies;

        public AscensionCodexSystem(GameConfigs configs, MetaData meta, CurrencySystem currencies)
        {
            _configs = configs ?? throw new ArgumentNullException(nameof(configs));
            _meta = meta ?? throw new ArgumentNullException(nameof(meta));
            _currencies = currencies ?? throw new ArgumentNullException(nameof(currencies));

            // 老存档没有图鉴字段（JsonUtility 不跑字段初始化），缺字段时补空集合
            if (_meta.ascensionCodex == null) _meta.ascensionCodex = new List<string>();
        }

        /// <summary>全部图鉴条目（表内顺序，价格从低到高）。</summary>
        public IReadOnlyList<CodexRow> Definitions => _configs.AscensionCodex.Rows;

        public bool IsOwned(string codexId)
            => !string.IsNullOrEmpty(codexId) && _meta.ascensionCodex.Contains(codexId);

        /// <summary>已收录数量（按表内条目统计，忽略存档里的脏数据）。</summary>
        public int OwnedCount
        {
            get
            {
                int count = 0;
                foreach (CodexRow row in _configs.AscensionCodex.Rows)
                {
                    if (IsOwned(row.id)) count++;
                }
                return count;
            }
        }

        public int TotalCount => _configs.AscensionCodex.Rows.Count;

        /// <summary>已购条目的配置行（表内顺序），RebuildStats 用它挂修饰器。</summary>
        public List<CodexRow> GetOwnedRows()
        {
            var rows = new List<CodexRow>();
            foreach (CodexRow row in _configs.AscensionCodex.Rows)
            {
                if (IsOwned(row.id)) rows.Add(row);
            }
            return rows;
        }

        /// <summary>兑换：成功扣天赋点并记录收录，余额不足/已拥有返回 false 且无副作用。</summary>
        public bool TryPurchase(string codexId)
        {
            if (string.IsNullOrEmpty(codexId) || !_configs.AscensionCodex.Contains(codexId)) return false;
            if (IsOwned(codexId)) return false;

            CodexRow row = _configs.AscensionCodex.Get(codexId);
            if (!_currencies.TrySpend(CurrencyIds.TalentPoints, new BigNumber(row.cost))) return false;

            _meta.ascensionCodex.Add(codexId);
            return true;
        }
    }
}
