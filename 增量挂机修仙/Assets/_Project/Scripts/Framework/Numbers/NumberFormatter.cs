using System;
using System.Globalization;

namespace Game.Framework.Numbers
{
    /// <summary>数字显示风格。</summary>
    public enum NumberFormat
    {
        /// <summary>中文单位：1.23万 / 4.56亿 / 7.89兆，超出最高单位后转科学计数法。</summary>
        Chinese = 0,

        /// <summary>科学计数法：1.23e8。</summary>
        Scientific = 1,

        /// <summary>纯数字：123456.78（数值极大时会很长，仅用于调试/明细）。</summary>
        Plain = 2
    }

    /// <summary>
    /// 大数格式化。所有输出不产生中间字符串拼接爆炸，单次调用只会产生 1~2 个字符串，
    /// 适合在 UI 刷新里反复调用（避免每帧拼接造成 WebGL 上的 GC 抖动）。
    /// </summary>
    public static class NumberFormatter
    {
        /// <summary>中文数量级，每 4 个数量级升一级。</summary>
        static readonly string[] ChineseUnits = { "", "万", "亿", "兆", "京", "垓" };

        const int UnitStep = 4;
        const int MaxChineseExponent = UnitStep * 6; // Units 覆盖到 1e20

        public static string Format(BigNumber value, int decimals = 2)
            => Format(value, NumberFormat.Chinese, decimals);

        public static string Format(BigNumber value, NumberFormat format, int decimals = 2)
        {
            if (decimals < 0) decimals = 0;
            if (value.IsZero) return "0";

            bool negative = value.IsNegative;
            BigNumber abs = value.Abs();

            string body;
            switch (format)
            {
                case NumberFormat.Scientific:
                    body = ScientificBody(abs, decimals);
                    break;
                case NumberFormat.Plain:
                    body = PlainBody(abs, decimals);
                    break;
                default:
                    body = ChineseBody(abs, decimals);
                    break;
            }

            return negative ? "-" + body : body;
        }

        /// <summary>每秒产出类数值，如 “1.23万/秒”。</summary>
        public static string FormatPerSecond(BigNumber perSecond, int decimals = 2)
            => Format(perSecond, decimals) + "/秒";

        static string ChineseBody(BigNumber abs, int decimals)
        {
            // 一万以下直接显示原数
            if (abs.Exponent < UnitStep) return PlainBody(abs, decimals);

            int unitIndex = abs.Exponent / UnitStep;
            if (unitIndex >= ChineseUnits.Length) return ScientificBody(abs, decimals);

            BigNumber scaled = abs / BigNumber.FromPow10(unitIndex * UnitStep);

            // 四舍五入后可能正好进位到下一档（如 9999.999 → 10000）
            if (scaled.ToDouble() >= 10000.0 && unitIndex + 1 < ChineseUnits.Length)
            {
                unitIndex++;
                scaled = abs / BigNumber.FromPow10(unitIndex * UnitStep);
            }

            return Fixed(scaled.ToDouble(), decimals) + ChineseUnits[unitIndex];
        }

        static string ScientificBody(BigNumber abs, int decimals)
        {
            double mantissa = abs.Mantissa;
            int exponent = abs.Exponent;

            // 四舍五入可能把 9.999 变成 10.0
            double rounded = Math.Round(mantissa, decimals, MidpointRounding.AwayFromZero);
            if (rounded >= 10.0)
            {
                mantissa /= 10.0;
                exponent++;
            }

            return Fixed(mantissa, decimals) + "e" + exponent.ToString(CultureInfo.InvariantCulture);
        }

        static string PlainBody(BigNumber abs, int decimals)
        {
            if (abs.Exponent >= 0) return Fixed(abs.ToDouble(), decimals);

            // 小于 1 的数：保证能看到有效位
            int effectiveDecimals = Math.Min(8, -abs.Exponent + decimals);
            return Fixed(abs.ToDouble(), Math.Max(effectiveDecimals, 0));
        }

        /// <summary>定点格式化并去掉尾部多余的 0。</summary>
        static string Fixed(double value, int decimals)
        {
            string text = value.ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            if (text.IndexOf('.') >= 0)
            {
                text = text.TrimEnd('0');
                if (text.EndsWith(".", StringComparison.Ordinal)) text = text.Substring(0, text.Length - 1);
            }
            return text.Length == 0 ? "0" : text;
        }
    }
}
