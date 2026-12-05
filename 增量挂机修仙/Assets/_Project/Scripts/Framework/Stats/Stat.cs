using System;
using System.Collections.Generic;
using Game.Framework.Numbers;

namespace Game.Framework.Stats
{
    /// <summary>
    /// 单条属性（如「每秒修为产出」）：
    /// 基础值 + 修饰器列表 → 最终值，带脏标记缓存。
    ///
    /// 为什么值类型是 BigNumber：
    /// 增量游戏后期数值会超过 double 的精度上限（1e30 之后整数位就开始丢），
    /// 属性是全局被引用最广的数据，一旦定型为 double 再改就要重写所有系统。
    /// 因此这里从第一行代码就用 BigNumber，代价只是修饰器系数仍用 double。
    /// </summary>
    public sealed class Stat
    {
        readonly List<StatModifier> _modifiers = new List<StatModifier>(8);

        BigNumber _baseValue;
        BigNumber _cachedValue;
        bool _dirty = true;

        public Stat(string id, BigNumber baseValue = default)
        {
            if (string.IsNullOrEmpty(id)) throw new ArgumentException("属性 ID 不能为空", nameof(id));
            Id = id;
            _baseValue = baseValue;
        }

        /// <summary>属性 ID，如 "CultivationPerSec"。日志与调试用。</summary>
        public string Id { get; }

        public int ModifierCount => _modifiers.Count;

        public IReadOnlyList<StatModifier> Modifiers => _modifiers;

        /// <summary>基础值。修改后自动标记为脏，下次读 Value 时重算。</summary>
        public BigNumber BaseValue
        {
            get => _baseValue;
            set
            {
                if (_baseValue == value) return;
                _baseValue = value;
                _dirty = true;
            }
        }

        /// <summary>最终值（基础值叠加所有修饰器）。缓存失效时才重算，可放心每帧读。</summary>
        public BigNumber Value
        {
            get
            {
                if (_dirty) Recalculate();
                return _cachedValue;
            }
        }

        /// <summary>注册修饰器。重复注册会叠加（调用方负责先按来源清理旧修饰器）。</summary>
        /// <remarks>
        /// 这里按值传参而不是 in：StatModifier 只有 24 字节，按值传递的开销可以忽略，
        /// 换来更好的兼容性（部分旧编译器/工具链不认 in 参数）。
        /// </remarks>
        public void AddModifier(StatModifier modifier)
        {
            _modifiers.Add(modifier);
            _dirty = true;
        }

        /// <summary>移除某来源的全部修饰器，返回移除个数。升级时「先清后加」用它。</summary>
        public int RemoveModifiersFromSource(string sourceId)
        {
            if (string.IsNullOrEmpty(sourceId) || _modifiers.Count == 0) return 0;

            int removed = 0;
            for (int i = _modifiers.Count - 1; i >= 0; i--)
            {
                if (string.Equals(_modifiers[i].SourceId, sourceId, StringComparison.Ordinal))
                {
                    _modifiers.RemoveAt(i);
                    removed++;
                }
            }

            if (removed > 0) _dirty = true;
            return removed;
        }

        public void ClearModifiers()
        {
            if (_modifiers.Count == 0) return;
            _modifiers.Clear();
            _dirty = true;
        }

        /// <summary>
        /// 按固定顺序结算：
        /// (基础 + Σ加值) × (1 + Σ百分比) × Π乘法 × Π最终乘法
        /// 顺序不能随意调换，否则数值曲线会被乘区顺序改变。
        /// </summary>
        void Recalculate()
        {
            BigNumber additive = _baseValue;
            double percentSum = 0.0;
            double multiplyProduct = 1.0;
            double finalProduct = 1.0;

            for (int i = 0; i < _modifiers.Count; i++)
            {
                StatModifier modifier = _modifiers[i];
                switch (modifier.Kind)
                {
                    case StatModifierKind.AddValue:
                        additive += modifier.Value; // double → BigNumber 隐式转换
                        break;
                    case StatModifierKind.AddPercent:
                        percentSum += modifier.Value;
                        break;
                    case StatModifierKind.Multiply:
                        multiplyProduct *= modifier.Value;
                        break;
                    case StatModifierKind.FinalMultiply:
                        finalProduct *= modifier.Value;
                        break;
                }
            }

            BigNumber result = additive * new BigNumber(1.0 + percentSum);

            // 系数为 1 时跳过，少一次大数乘法（热路径上值得）
            if (multiplyProduct != 1.0) result *= new BigNumber(multiplyProduct);
            if (finalProduct != 1.0) result *= new BigNumber(finalProduct);

            _cachedValue = result;
            _dirty = false;
        }

        public override string ToString() => $"{Id}={Value}（修饰器 {_modifiers.Count} 个）";
    }
}
