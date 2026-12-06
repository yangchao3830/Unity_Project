using System;
using System.Collections.Generic;
using Game.Data;
using Game.Framework.Numbers;
using Game.Framework.Systems;

namespace Game.Core
{
    /// <summary>
    /// 丹药：炼制（灵石 + 材料 → 背包）与服用（背包 → 限时加成）。
    /// 效果与材料都是一对多，分别来自 PillEffect / PillIngredient 子表。
    /// 商店、秘境掉落都往同一个背包里塞，UI 只需读 Count。
    /// </summary>
    public sealed class PillSystem
    {
        readonly GameConfigs _configs;
        readonly RunData _run;
        readonly InventorySystem _inventory;
        readonly CurrencySystem _currencies;
        readonly BuffSystem _buffs;
        readonly Dictionary<string, long> _cooldownReadyAtTicks = new Dictionary<string, long>(StringComparer.Ordinal);
        readonly Dictionary<string, List<PillEffectRow>> _effectsByPill = new Dictionary<string, List<PillEffectRow>>(StringComparer.Ordinal);
        readonly Dictionary<string, List<PillIngredientRow>> _ingredientsByPill = new Dictionary<string, List<PillIngredientRow>>(StringComparer.Ordinal);

        public PillSystem(GameConfigs configs, RunData run, InventorySystem inventory, CurrencySystem currencies, BuffSystem buffs)
        {
            _configs = configs ?? throw new ArgumentNullException(nameof(configs));
            _run = run ?? throw new ArgumentNullException(nameof(run));
            _inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));
            _currencies = currencies ?? throw new ArgumentNullException(nameof(currencies));
            _buffs = buffs ?? throw new ArgumentNullException(nameof(buffs));

            IndexByPill(_configs.PillEffects.Rows, row => row.pillId, _effectsByPill);
            IndexByPill(_configs.PillIngredients.Rows, row => row.pillId, _ingredientsByPill);

            // 冷却持久化（批次④-N4）：读档恢复截止时间戳，关游戏不再清冷却
            if (_run.pillCooldowns != null)
            {
                foreach (PillCooldownEntry entry in _run.pillCooldowns)
                {
                    if (entry == null || string.IsNullOrEmpty(entry.id) || entry.readyAtUtcTicks <= 0) continue;
                    _cooldownReadyAtTicks[entry.id] = entry.readyAtUtcTicks;
                }
            }
        }

        static void IndexByPill<TRow>(IReadOnlyList<TRow> rows, Func<TRow, string> pillIdOf, Dictionary<string, List<TRow>> index)
            where TRow : class
        {
            if (rows == null || index == null) return;

            for (int i = 0; i < rows.Count; i++)
            {
                TRow row = rows[i];
                if (row == null) continue;

                string pillId = pillIdOf(row);
                if (string.IsNullOrEmpty(pillId)) continue;

                if (!index.TryGetValue(pillId, out List<TRow> list))
                {
                    list = new List<TRow>();
                    index[pillId] = list;
                }
                list.Add(row);
            }
        }

        /// <summary>某味丹药的效果列表（子表顺序；未配置返回空列表）。</summary>
        public IReadOnlyList<PillEffectRow> EffectsOf(string pillId)
            => _effectsByPill.TryGetValue(pillId, out List<PillEffectRow> rows) ? rows : Array.Empty<PillEffectRow>();

        /// <summary>某味丹药的材料列表（子表顺序；同材料多行时由 Craft 合并计算）。</summary>
        public IReadOnlyList<PillIngredientRow> IngredientsOf(string pillId)
            => _ingredientsByPill.TryGetValue(pillId, out List<PillIngredientRow> rows) ? rows : Array.Empty<PillIngredientRow>();

        /// <summary>
        /// 炼丹灵石动态定价来源（GameSession 注入 GetPerSecRate，M1 QuestSystem.RateResolver 同款）：
        /// costTimeSeconds &gt; 0 的丹药按「当前灵石秒产 × 秒数」计价；未注入或秒产为 0 时回退固定 cost。
        /// </summary>
        public Func<string, BigNumber> PriceResolver { get; set; }

        /// <summary>服用冷却的计时源（测试可替换，默认系统时钟）。</summary>
        public Func<long> TicksSource { get; set; }

        public int Count(string pillId) => _inventory.Get(pillId);

        /// <summary>当前炼制一次的灵石花费（动态定价实时计算，UI 显示与扣费用同一个口径）。</summary>
        public BigNumber GetCraftCost(string pillId)
            => _configs.Pills.TryGet(pillId, out PillRow pill) ? ComputeCost(pill) : BigNumber.Zero;

        BigNumber ComputeCost(PillRow pill)
        {
            if (pill.costTimeSeconds > 0 && PriceResolver != null)
            {
                BigNumber stoneRate = PriceResolver(CurrencyIds.SpiritStone);
                if (!stoneRate.IsZero) return stoneRate * new BigNumber(pill.costTimeSeconds);
            }
            return new BigNumber(pill.cost);
        }

        /// <summary>服用冷却剩余秒数（0 = 可服用）；冷却只在成功服用后起算。</summary>
        public double CooldownRemaining(string pillId)
        {
            if (!_configs.Pills.TryGet(pillId, out PillRow pill) || pill.cooldownSeconds <= 0) return 0;
            if (!_cooldownReadyAtTicks.TryGetValue(pillId, out long readyAt)) return 0;

            double remaining = (readyAt - NowTicks) / (double)TimeSpan.TicksPerSecond;
            return remaining > 0 ? remaining : 0;
        }

        long NowTicks => TicksSource != null ? TicksSource() : DateTime.UtcNow.Ticks;

        /// <summary>炼制：扣灵石与全部材料、进背包。背包满、灵石或任一材料不足返回 false。</summary>
        public bool Craft(string pillId)
        {
            if (!_configs.Pills.TryGet(pillId, out PillRow pill)) return false;

            int maxCarry = pill.maxCarry > 0 ? pill.maxCarry : int.MaxValue;
            if (_inventory.Get(pillId) >= maxCarry) return false;

            // 材料先查库存：任一不足直接拒绝，不碰灵石（零净变化）
            List<KeyValuePair<string, int>> materials = AggregateMaterials(pillId);
            for (int i = 0; i < materials.Count; i++)
            {
                if (_inventory.Get(materials[i].Key) < materials[i].Value) return false;
            }

            BigNumber cost = ComputeCost(pill);
            if (!_currencies.TrySpend(CurrencyIds.SpiritStone, cost)) return false;

            // 灵石已扣，材料必须跟着扣成功；万一失败（并发/越界）回滚灵石与已扣材料，保证失败路径零净变化
            if (!TryConsumeMaterials(materials))
            {
                _currencies.Add(CurrencyIds.SpiritStone, cost);
                return false;
            }

            _inventory.TryAdd(pillId, 1, maxCarry);
            return true;
        }

        /// <summary>把同一种草药的重复行合并成「草药 → 总需求量」。</summary>
        List<KeyValuePair<string, int>> AggregateMaterials(string pillId)
        {
            var totals = new List<KeyValuePair<string, int>>();
            if (!_ingredientsByPill.TryGetValue(pillId, out List<PillIngredientRow> rows) || rows == null) return totals;

            for (int i = 0; i < rows.Count; i++)
            {
                PillIngredientRow row = rows[i];
                if (row == null || string.IsNullOrEmpty(row.herbId) || row.count <= 0) continue;

                int index = totals.FindIndex(pair => pair.Key == row.herbId);
                if (index >= 0)
                    totals[index] = new KeyValuePair<string, int>(row.herbId, totals[index].Value + row.count);
                else
                    totals.Add(new KeyValuePair<string, int>(row.herbId, row.count));
            }

            return totals;
        }

        bool TryConsumeMaterials(List<KeyValuePair<string, int>> materials)
        {
            var consumed = new List<KeyValuePair<string, int>>(materials.Count);

            for (int i = 0; i < materials.Count; i++)
            {
                if (_inventory.TryRemove(materials[i].Key, materials[i].Value))
                {
                    consumed.Add(materials[i]);
                    continue;
                }

                for (int j = consumed.Count - 1; j >= 0; j--)
                    _inventory.TryAdd(consumed[j].Key, consumed[j].Value);
                return false;
            }

            return true;
        }

        /// <summary>服用：冷却中返回 false；扣背包、起冷却、按效果子表挂限时加成（突破丹药只扣背包）。</summary>
        public bool Use(string pillId)
        {
            if (!_configs.Pills.TryGet(pillId, out PillRow pill)) return false;
            if (CooldownRemaining(pillId) > 0) return false;
            if (!_inventory.TryRemove(pillId, 1)) return false;

            if (pill.cooldownSeconds > 0)
            {
                long readyAt = NowTicks + (long)(pill.cooldownSeconds * TimeSpan.TicksPerSecond);
                _cooldownReadyAtTicks[pillId] = readyAt;
                PersistCooldown(pillId, readyAt);
            }

            if (pill.useKind == PillUseKinds.BreakthroughChance) return true;

            _buffs.Apply(pill, EffectsOf(pillId));
            return true;
        }

        /// <summary>冷却截止写穿到存档结构（绝对 UTC 时间戳，跨重启有效）。</summary>
        void PersistCooldown(string pillId, long readyAtUtcTicks)
        {
            if (_run.pillCooldowns == null) _run.pillCooldowns = new List<PillCooldownEntry>();

            foreach (PillCooldownEntry entry in _run.pillCooldowns)
            {
                if (entry != null && entry.id == pillId)
                {
                    entry.readyAtUtcTicks = readyAtUtcTicks;
                    return;
                }
            }

            _run.pillCooldowns.Add(new PillCooldownEntry { id = pillId, readyAtUtcTicks = readyAtUtcTicks });
        }
    }
}
