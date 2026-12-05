using System;
using System.Collections.Generic;
using Game.Framework.Core;
using Game.Framework.Numbers;

namespace Game.Framework.Systems
{
    /// <summary>货币变化事件。UI 收到后只刷新对应那一项，不做全量重绘。</summary>
    public readonly struct CurrencyChanged
    {
        public readonly string CurrencyId;
        public readonly BigNumber Amount;
        public readonly BigNumber Delta;

        public CurrencyChanged(string currencyId, BigNumber amount, BigNumber delta)
        {
            CurrencyId = currencyId;
            Amount = amount;
            Delta = delta;
        }
    }

    /// <summary>
    /// 通用货币系统：管任意种货币的增减与事件广播。
    ///
    /// 约定：
    /// 1. 金额一律 BigNumber，早期不这么做后期必返工；
    /// 2. 扣费只有 TrySpend（不足返回 false）和 Spend（不足抛异常）两条路，
    ///    不允许传负数 Add —— 负数是"扣钱"，必须走扣费接口才能做余额校验；
    /// 3. 余额不允许为负。
    /// </summary>
    public sealed class CurrencySystem
    {
        readonly Dictionary<string, BigNumber> _balances = new Dictionary<string, BigNumber>(8, StringComparer.Ordinal);
        readonly IEventBus _events;

        public CurrencySystem(IEventBus events = null)
        {
            _events = events;
        }

        /// <summary>取余额，未初始化时返回 0（新货币不用先注册）。</summary>
        public BigNumber Get(string currencyId)
        {
            ValidateId(currencyId);
            return _balances.TryGetValue(currencyId, out var amount) ? amount : BigNumber.Zero;
        }

        public bool Has(string currencyId) => _balances.ContainsKey(currencyId);

        /// <summary>直接设置余额（读档用）。</summary>
        public void Set(string currencyId, BigNumber amount)
        {
            ValidateId(currencyId);
            if (amount.IsNegative) throw new ArgumentOutOfRangeException(nameof(amount), "货币余额不能为负");

            BigNumber previous = Get(currencyId);
            _balances[currencyId] = amount;
            PublishIfChanged(currencyId, previous, amount);
        }

        /// <summary>增加货币。只接受非负数，扣费请用 TrySpend / Spend。</summary>
        public void Add(string currencyId, BigNumber amount)
        {
            ValidateId(currencyId);
            if (amount.IsNegative) throw new ArgumentOutOfRangeException(nameof(amount), "增加货币请传非负数，扣费请用 TrySpend/Spend");

            BigNumber previous = Get(currencyId);
            BigNumber next = previous + amount;
            _balances[currencyId] = next;
            PublishIfChanged(currencyId, previous, next);
        }

        /// <summary>余额是否足够。</summary>
        public bool CanAfford(string currencyId, BigNumber amount)
        {
            ValidateId(currencyId);
            if (amount.IsNegative) throw new ArgumentOutOfRangeException(nameof(amount));
            return Get(currencyId) >= amount;
        }

        /// <summary>尝试扣费：余额不足返回 false 且不扣钱（升级按钮的常规路径）。</summary>
        public bool TrySpend(string currencyId, BigNumber amount)
        {
            ValidateId(currencyId);
            if (amount.IsNegative) throw new ArgumentOutOfRangeException(nameof(amount));
            if (!CanAfford(currencyId, amount)) return false;

            BigNumber previous = Get(currencyId);
            BigNumber next = previous - amount;
            _balances[currencyId] = next;
            PublishIfChanged(currencyId, previous, next);
            return true;
        }

        /// <summary>强制扣费：余额不足抛异常（用于"逻辑上一定够"的场景，暴露数值错误）。</summary>
        public void Spend(string currencyId, BigNumber amount)
        {
            if (!TrySpend(currencyId, amount))
                throw new InvalidOperationException($"余额不足，无法扣除 {amount}（{currencyId}）");
        }

        public IReadOnlyDictionary<string, BigNumber> Balances => _balances;

        public void Clear() => _balances.Clear();

        void PublishIfChanged(string currencyId, BigNumber previous, BigNumber next)
        {
            if (previous == next) return;
            _events?.Publish(new CurrencyChanged(currencyId, next, next - previous));
        }

        static void ValidateId(string currencyId)
        {
            if (string.IsNullOrEmpty(currencyId)) throw new ArgumentException("货币 ID 不能为空", nameof(currencyId));
        }
    }
}
