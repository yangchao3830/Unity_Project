using System;
using Game.Framework.Numbers;
using Game.Framework.Systems;

namespace Game.Core
{
    /// <summary>
    /// 修为/灵石产出：每个 Tick 把「每秒产出 × 步长」四舍五入取整后加到货币上（余数累积，长期速率不变）。
    ///
    /// 注意这里只做累加，不做任何"每秒一次"的定时器 —— 固定步长由 TickSystem 保证，
    /// 离线结算复用同一套秒产定义（见 GameSession.ApplyOffline）。
    /// </summary>
    public sealed class CultivationSystem
    {
        readonly CurrencySystem _currencies;
        readonly GameStats _stats;

        /// <summary>小数余数累积器：每步只发放整数，余数攒到能进位再发（长期速率不变）。</summary>
        BigNumber _cultivationCarry;
        BigNumber _stoneCarry;

        public CultivationSystem(CurrencySystem currencies, GameStats stats)
        {
            _currencies = currencies ?? throw new ArgumentNullException(nameof(currencies));
            _stats = stats ?? throw new ArgumentNullException(nameof(stats));
        }

        /// <summary>推进一个固定步长。</summary>
        public void Tick(double deltaSeconds)
        {
            if (deltaSeconds <= 0) return;

            BigNumber cultivationGain = _stats.CultivationPerSec * deltaSeconds;
            if (!cultivationGain.IsZero)
            {
                // 修为与灵石一样：增量四舍五入取整后发放（固定步长下单步取整会舍掉小额产出，先累积余数）
                BigNumber total = _cultivationCarry + cultivationGain;
                BigNumber granted = total.Rounded();
                _cultivationCarry = total - granted;
                if (!granted.IsZero) _currencies.Add(CurrencyIds.Cultivation, granted);
            }

            BigNumber stoneGain = _stats.SpiritStonePerSec * deltaSeconds;
            if (!stoneGain.IsZero)
            {
                BigNumber total = _stoneCarry + stoneGain;
                BigNumber granted = total.Rounded();
                _stoneCarry = total - granted;
                if (!granted.IsZero) _currencies.Add(CurrencyIds.SpiritStone, granted);
            }
        }
    }
}
