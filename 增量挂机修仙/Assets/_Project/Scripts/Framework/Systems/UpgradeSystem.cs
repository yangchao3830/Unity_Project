using System;
using System.Collections.Generic;
using Game.Framework.Core;
using Game.Framework.Numbers;

namespace Game.Framework.Systems
{
    /// <summary>某条升级定义：花 baseCost × costGrowth^level 的货币升一级。</summary>
    public sealed class UpgradeDefinition
    {
        public UpgradeDefinition(
            string id,
            string currencyId,
            double baseCost,
            double costGrowth,
            int maxLevel = int.MaxValue,
            string displayName = null)
        {
            if (string.IsNullOrEmpty(id)) throw new ArgumentException("升级 ID 不能为空", nameof(id));
            if (string.IsNullOrEmpty(currencyId)) throw new ArgumentException("货币 ID 不能为空", nameof(currencyId));
            if (baseCost <= 0) throw new ArgumentOutOfRangeException(nameof(baseCost), "基础花费必须大于 0");
            if (costGrowth < 1) throw new ArgumentOutOfRangeException(nameof(costGrowth), "成长系数不能小于 1");
            if (maxLevel < 1) throw new ArgumentOutOfRangeException(nameof(maxLevel));

            Id = id;
            CurrencyId = currencyId;
            BaseCost = baseCost;
            CostGrowth = costGrowth;
            MaxLevel = maxLevel;
            DisplayName = displayName;
        }

        public string Id { get; }
        public string DisplayName { get; }
        public string CurrencyId { get; }
        public double BaseCost { get; }
        public double CostGrowth { get; }
        public int MaxLevel { get; }

        /// <summary>从 level 升到 level+1 的花费。用大数幂，后期等级高时不会溢出。</summary>
        public BigNumber GetCost(int level)
        {
            if (level < 0) throw new ArgumentOutOfRangeException(nameof(level));

            var cost = new BigNumber(BaseCost);
            if (level == 0) return cost;

            return cost * BigNumber.Pow(new BigNumber(CostGrowth), level);
        }
    }

    /// <summary>升级完成事件。业务侧收到后重新注册该来源的属性修饰器。</summary>
    public readonly struct UpgradeCompleted
    {
        public readonly string UpgradeId;
        public readonly int NewLevel;
        public readonly BigNumber Cost;
        public readonly string CurrencyId;

        public UpgradeCompleted(string upgradeId, int newLevel, BigNumber cost, string currencyId)
        {
            UpgradeId = upgradeId;
            NewLevel = newLevel;
            Cost = cost;
            CurrencyId = currencyId;
        }
    }

    /// <summary>
    /// 通用升级系统：等级、花费曲线、扣费、事件。
    /// 它不关心"升级之后加什么属性"——那是业务层监听 UpgradeCompleted 自己注册修饰器。
    /// 功法、法宝、洞府建筑、天赋全都复用这一套。
    /// </summary>
    public sealed class UpgradeSystem
    {
        readonly Dictionary<string, UpgradeDefinition> _definitions = new Dictionary<string, UpgradeDefinition>(8, StringComparer.Ordinal);
        readonly Dictionary<string, int> _levels = new Dictionary<string, int>(8, StringComparer.Ordinal);
        readonly IEventBus _events;
        readonly CurrencySystem _currencies;

        public UpgradeSystem(CurrencySystem currencies, IEventBus events = null)
        {
            _currencies = currencies ?? throw new ArgumentNullException(nameof(currencies));
            _events = events;
        }

        public void AddDefinition(UpgradeDefinition definition)
        {
            if (definition == null) throw new ArgumentNullException(nameof(definition));
            if (_definitions.ContainsKey(definition.Id))
                throw new InvalidOperationException($"升级定义 {definition.Id} 重复注册");

            _definitions.Add(definition.Id, definition);
        }

        public void AddDefinitions(IEnumerable<UpgradeDefinition> definitions)
        {
            if (definitions == null) throw new ArgumentNullException(nameof(definitions));
            foreach (var definition in definitions) AddDefinition(definition);
        }

        public UpgradeDefinition GetDefinition(string upgradeId) => _definitions[upgradeId];

        public bool HasDefinition(string upgradeId)
            => !string.IsNullOrEmpty(upgradeId) && _definitions.ContainsKey(upgradeId);

        /// <summary>所有已注册的升级项 ID。存档导出时遍历用。</summary>
        public IReadOnlyCollection<string> AllIds => _definitions.Keys;

        public int DefinitionCount => _definitions.Count;

        public int GetLevel(string upgradeId)
            => _levels.TryGetValue(upgradeId, out var level) ? level : 0;

        /// <summary>读档用：直接设置等级（不做扣费）。</summary>
        public void SetLevel(string upgradeId, int level)
        {
            UpgradeDefinition definition = RequireDefinition(upgradeId);
            if (level < 0) throw new ArgumentOutOfRangeException(nameof(level));
            _levels[upgradeId] = Math.Min(level, definition.MaxLevel);
        }

        public bool IsMaxLevel(string upgradeId)
        {
            UpgradeDefinition definition = RequireDefinition(upgradeId);
            return GetLevel(upgradeId) >= definition.MaxLevel;
        }

        /// <summary>下一级花费；已满级返回 0。</summary>
        public BigNumber GetNextCost(string upgradeId)
        {
            UpgradeDefinition definition = RequireDefinition(upgradeId);
            if (IsMaxLevel(upgradeId)) return BigNumber.Zero;
            return definition.GetCost(GetLevel(upgradeId));
        }

        /// <summary>当前能否升级（满级 / 货币不足都会返回 false）。</summary>
        public bool CanUpgrade(string upgradeId)
        {
            UpgradeDefinition definition = RequireDefinition(upgradeId);
            if (IsMaxLevel(upgradeId)) return false;
            return _currencies.CanAfford(definition.CurrencyId, definition.GetCost(GetLevel(upgradeId)));
        }

        /// <summary>尝试升级：成功返回 true，余额不足/满级返回 false 且不产生副作用。</summary>
        public bool TryUpgrade(string upgradeId, out int newLevel)
        {
            UpgradeDefinition definition = RequireDefinition(upgradeId);
            newLevel = GetLevel(upgradeId);

            if (IsMaxLevel(upgradeId)) return false;

            BigNumber cost = definition.GetCost(newLevel);
            if (!_currencies.TrySpend(definition.CurrencyId, cost)) return false;

            newLevel++;
            _levels[upgradeId] = newLevel;
            _events?.Publish(new UpgradeCompleted(upgradeId, newLevel, cost, definition.CurrencyId));
            return true;
        }

        public bool TryUpgrade(string upgradeId) => TryUpgrade(upgradeId, out _);

        UpgradeDefinition RequireDefinition(string upgradeId)
        {
            if (string.IsNullOrEmpty(upgradeId)) throw new ArgumentException("升级 ID 不能为空", nameof(upgradeId));
            if (_definitions.TryGetValue(upgradeId, out var definition)) return definition;
            throw new KeyNotFoundException($"未注册的升级项：{upgradeId}");
        }
    }
}
