using System;
using System;
using System.Collections.Generic;
using Game.Data;
using Game.Framework.Numbers;
using Game.Framework.Systems;

namespace Game.Core
{
    /// <summary>
    /// 丹药：炼制（灵石 → 背包）与服用（背包 → 限时加成）。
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

        public PillSystem(GameConfigs configs, RunData run, InventorySystem inventory, CurrencySystem currencies, BuffSystem buffs)
        {
            _configs = configs ?? throw new ArgumentNullException(nameof(configs));
            _run = run ?? throw new ArgumentNullException(nameof(run));
            _inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));
            _currencies = currencies ?? throw new ArgumentNullException(nameof(currencies));
            _buffs = buffs ?? throw new ArgumentNullException(nameof(buffs));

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

        /// <summary>服用冷却剩余秒数（0 = 可服用）；冷却只在成功服用后起算，运行时状态不写存档。</summary>
        public double CooldownRemaining(string pillId)
        {
            if (!_configs.Pills.TryGet(pillId, out PillRow pill) || pill.cooldownSeconds <= 0) return 0;
            if (!_cooldownReadyAtTicks.TryGetValue(pillId, out long readyAt)) return 0;

            double remaining = (readyAt - NowTicks) / (double)TimeSpan.TicksPerSecond;
            return remaining > 0 ? remaining : 0;
        }

        long NowTicks => TicksSource != null ? TicksSource() : DateTime.UtcNow.Ticks;

        /// <summary>炼制：扣灵石与草药、进背包。背包满、灵石或草药不足返回 false。</summary>
        public bool Craft(string pillId)
        {
            if (!_configs.Pills.TryGet(pillId, out PillRow pill)) return false;

            int maxCarry = pill.maxCarry > 0 ? pill.maxCarry : int.MaxValue;
            if (_inventory.Get(pillId) >= maxCarry) return false;

            // 配方带草药：先查库存，不足直接拒绝，不碰灵石（零净变化）
            bool needsHerb = !string.IsNullOrEmpty(pill.herbId) && pill.herbCount > 0;
            if (needsHerb && _inventory.Get(pill.herbId) < pill.herbCount) return false;

            if (!_currencies.TrySpend(CurrencyIds.SpiritStone, ComputeCost(pill))) return false;

            // 灵石已扣，草药必须跟着扣成功；万一失败（并发/越界）回滚灵石，保证失败路径零净变化
            if (needsHerb && !_inventory.TryRemove(pill.herbId, pill.herbCount))
            {
                _currencies.Add(CurrencyIds.SpiritStone, ComputeCost(pill));
                return false;
            }

            _inventory.TryAdd(pillId, 1, maxCarry);
            return true;
        }

        /// <summary>服用：冷却中返回 false；扣背包、起冷却、挂限时加成（突破丹药只扣背包）。</summary>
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

            _buffs.Apply(pill);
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
