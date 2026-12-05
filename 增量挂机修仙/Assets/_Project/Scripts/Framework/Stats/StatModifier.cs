using System;

namespace Game.Framework.Stats
{
    /// <summary>
    /// 修饰器类型。作用顺序固定为：
    /// (基础值 + Σ加值) × (1 + Σ百分比) × Π乘法 × Π最终乘法
    /// </summary>
    public enum StatModifierKind
    {
        /// <summary>加法区：直接加到基础值上。适合「+100 修为/秒」这类固定值来源。</summary>
        AddValue = 0,

        /// <summary>加法百分比区：多个来源先求和再乘。适合「聚灵阵每级 +10%」这类叠加。</summary>
        AddPercent = 1,

        /// <summary>乘法区：各来源相乘。适合「境界倍率」这类质变加成。</summary>
        Multiply = 2,

        /// <summary>最终乘法区：最后乘，用于全局特权/天赋，保证不被其它乘区稀释。</summary>
        FinalMultiply = 3
    }

    /// <summary>
    /// 属性修饰器。带来源 ID 是为了能「整体移除」——比如功法升到 6 级时，
    /// 直接移除所有来源为 "功法:聚灵阵" 的修饰器再按新等级重新注册，
    /// 不需要记住之前注册了几个。
    /// </summary>
    public readonly struct StatModifier
    {
        public readonly StatModifierKind Kind;

        /// <summary>系数。AddValue 时是绝对值，其余三档是无量纲系数。</summary>
        public readonly double Value;

        /// <summary>来源标识，用于按来源批量移除。空串表示匿名来源（不可批量移除）。</summary>
        public readonly string SourceId;

        public StatModifier(StatModifierKind kind, double value, string sourceId = "")
        {
            // NaN / Infinity 一旦进入属性系统，会沿着倍率一路污染到存档，必须在这里拦住
            if (double.IsNaN(value) || double.IsInfinity(value))
                throw new ArgumentException($"属性修饰器系数非法：{value}", nameof(value));

            Kind = kind;
            Value = value;
            SourceId = sourceId ?? string.Empty;
        }

        public static StatModifier Add(double value, string sourceId = "")
            => new StatModifier(StatModifierKind.AddValue, value, sourceId);

        public static StatModifier AddPercent(double value, string sourceId = "")
            => new StatModifier(StatModifierKind.AddPercent, value, sourceId);

        public static StatModifier Multiply(double value, string sourceId = "")
            => new StatModifier(StatModifierKind.Multiply, value, sourceId);

        public static StatModifier FinalMultiply(double value, string sourceId = "")
            => new StatModifier(StatModifierKind.FinalMultiply, value, sourceId);

        public override string ToString() => $"{Kind}({Value}) 来源:{SourceId}";
    }
}
