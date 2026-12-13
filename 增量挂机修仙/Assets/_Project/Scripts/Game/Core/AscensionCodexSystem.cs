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
        readonly System.Random _random = new System.Random();

        public AscensionCodexSystem(GameConfigs configs, MetaData meta, CurrencySystem currencies)
        {
            _configs = configs ?? throw new ArgumentNullException(nameof(configs));
            _meta = meta ?? throw new ArgumentNullException(nameof(meta));
            _currencies = currencies ?? throw new ArgumentNullException(nameof(currencies));

            // 老存档没有图鉴字段（JsonUtility 不跑字段初始化），缺字段时补空集合
            if (_meta.ascensionCodex == null) _meta.ascensionCodex = new List<string>();

            RandomSource = () => _random.NextDouble();
        }

        /// <summary>随机源 [0,1)；测试注入固定值来锁定抽中哪一行。</summary>
        public Func<double> RandomSource { get; set; }

        /// <summary>全部图鉴条目（表内顺序，价格从低到高）。</summary>
        public IReadOnlyList<CodexRow> Definitions => _configs.AscensionCodex.Rows;

        /// <summary>随机兑换单次花费（天赋点），未配置时按 150。</summary>
        public BigNumber DrawCost
        {
            get
            {
                double cost = _configs.Settings.ascensionCodexDrawCost;
                return new BigNumber(cost > 0 ? cost : 150);
            }
        }

        /// <summary>抽到已收录时的返还比例，未配置时按 0.4。</summary>
        public double DrawRefundRatio
        {
            get
            {
                double ratio = _configs.Settings.ascensionCodexDrawRefundRatio;
                return ratio > 0 ? ratio : 0.4;
            }
        }

        /// <summary>是否已收录全部条目（集齐后随机兑换无意义）。</summary>
        public bool IsComplete => OwnedCount >= TotalCount;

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

        /// <summary>随机兑换结果：抽中的行、是否新收录、本次花费与重复返还。</summary>
        public sealed class DrawResult
        {
            public CodexRow Row;
            public bool IsNew;
            public BigNumber Cost;
            public BigNumber Refund;
        }

        /// <summary>
        /// 随机兑换：扣一次花费，按 drawWeight 加权抽 1 件图鉴。
        /// 抽到已收录时按 DrawRefundRatio 返还部分天赋点，避免重复纯亏；集齐/余额不足返回 null 且无副作用。
        /// </summary>
        public DrawResult TryDrawRandom()
        {
            IReadOnlyList<CodexRow> rows = _configs.AscensionCodex.Rows;
            if (rows.Count == 0 || IsComplete) return null;

            BigNumber cost = DrawCost;
            if (!_currencies.TrySpend(CurrencyIds.TalentPoints, cost)) return null;

            CodexRow row = PickWeighted(rows);
            bool isNew = !IsOwned(row.id);
            BigNumber refund = BigNumber.Zero;

            if (isNew)
            {
                _meta.ascensionCodex.Add(row.id);
            }
            else
            {
                refund = cost * new BigNumber(DrawRefundRatio);
                if (!refund.IsZero) _currencies.Add(CurrencyIds.TalentPoints, refund);
            }

            return new DrawResult { Row = row, IsNew = isNew, Cost = cost, Refund = refund };
        }

        /// <summary>权重抽取；权重全为 0 时退化成均匀抽取。</summary>
        CodexRow PickWeighted(IReadOnlyList<CodexRow> rows)
        {
            double total = 0;
            for (int i = 0; i < rows.Count; i++) total += Math.Max(0, rows[i].drawWeight);

            double roll = RandomSource != null ? RandomSource() : 0.0;
            // 注入源可能返回 1.0，夹到 [0,1) 避免落表尾/越界
            if (roll < 0) roll = 0;
            if (roll >= 1) roll = 0.999999999999;

            if (total <= 0)
            {
                int index = (int)(roll * rows.Count);
                if (index >= rows.Count) index = rows.Count - 1;
                return rows[index];
            }

            double target = roll * total;
            double accumulated = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                accumulated += Math.Max(0, rows[i].drawWeight);
                if (target < accumulated) return rows[i];
            }

            return rows[rows.Count - 1];
        }
    }
}
