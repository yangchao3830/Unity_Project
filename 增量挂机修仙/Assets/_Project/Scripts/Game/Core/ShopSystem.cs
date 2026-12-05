using System;
using Game.Data;
using Game.Framework.Numbers;
using Game.Framework.Systems;

namespace Game.Core
{
    /// <summary>
    /// 坊市：买丹药（灵石 → 背包）与卖丹药（背包 → 灵石）。
    /// 卖出按炼制价的固定比例回收，避免"买进卖出"套利。
    /// </summary>
    public sealed class ShopSystem
    {
        /// <summary>卖出回收比例（炼制价的 30%）。</summary>
        public const double SellRatio = 0.3;

        readonly GameConfigs _configs;
        readonly InventorySystem _inventory;
        readonly CurrencySystem _currencies;

        public ShopSystem(GameConfigs configs, InventorySystem inventory, CurrencySystem currencies)
        {
            _configs = configs ?? throw new ArgumentNullException(nameof(configs));
            _inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));
            _currencies = currencies ?? throw new ArgumentNullException(nameof(currencies));
        }

        /// <summary>买入：扣灵石、进背包。</summary>
        public bool Buy(string shopItemId)
        {
            if (!_configs.ShopItems.TryGet(shopItemId, out ShopItemRow item)) return false;
            if (!_configs.Pills.TryGet(item.itemId, out PillRow pill)) return false;

            int maxCarry = pill.maxCarry > 0 ? pill.maxCarry : int.MaxValue;
            if (_inventory.Get(item.itemId) + item.amount > maxCarry) return false;

            if (!_currencies.TrySpend(CurrencyIds.SpiritStone, GetPrice(item))) return false;

            _inventory.TryAdd(item.itemId, item.amount, maxCarry);
            return true;
        }

        /// <summary>
        /// 坊市售价来源（GameSession 注入丹药炼制价，批次④-N5）：
        /// priceRatio &gt; 0 的商品 = 当前炼制价 × 倍率（严格 4 倍应急价）；未注入或炼制价为 0 回退固定 cost。
        /// </summary>
        public Func<string, BigNumber> CostResolver { get; set; }

        /// <summary>商品当前售价（UI 显示与扣费同一口径）。</summary>
        public BigNumber GetPrice(ShopItemRow item)
        {
            if (item == null) return BigNumber.Zero;

            if (item.priceRatio > 0 && CostResolver != null)
            {
                BigNumber craftCost = CostResolver(item.itemId);
                if (!craftCost.IsZero) return craftCost * new BigNumber(item.priceRatio);
            }

            return new BigNumber(item.cost);
        }

        /// <summary>卖出：按丹药炼制价 30% 回收灵石。</summary>
        public bool Sell(string pillId, int count = 1)
        {
            if (count <= 0) return false;
            if (!_configs.Pills.TryGet(pillId, out PillRow pill)) return false;
            if (!_inventory.TryRemove(pillId, count)) return false;

            BigNumber income = new BigNumber(pill.cost * SellRatio * count).Rounded();
            _currencies.Add(CurrencyIds.SpiritStone, income);
            return true;
        }

        /// <summary>卖出一次能拿到的灵石（UI 显示用，与 Sell 实发同口径）。</summary>
        public BigNumber GetSellValue(string pillId, int count = 1)
        {
            if (!_configs.Pills.TryGet(pillId, out PillRow pill)) return BigNumber.Zero;
            return new BigNumber(pill.cost * SellRatio * count).Rounded();
        }
    }
}
