using System;
using System.Globalization;

namespace Game.Framework.Numbers
{
    /// <summary>
    /// 大数：尾数(mantissa) + 指数(exponent)，值 = Mantissa * 10^Exponent。
    /// 归一化规则：非零时 1 &lt;= |Mantissa| &lt; 10；零表示为 Mantissa=0, Exponent=0。
    /// 指数范围 [-300, 300]，越界饱和或归零，保证 ToDouble() 不会溢出成 Infinity。
    /// 纯结构体、无分配，可在 Tick 循环里直接使用（WebGL 的 GC 压力敏感）。
    /// </summary>
    [Serializable]
    public readonly struct BigNumber : IEquatable<BigNumber>, IComparable<BigNumber>
    {
        public const int MaxExponent = 300;
        public const int MinExponent = -300;

        /// <summary>指数差超过这个值时，加法直接忽略小数一方（double 尾数已无法表达）。</summary>
        const int AddAlignLimit = 17;

        public static readonly BigNumber Zero = default;
        public static readonly BigNumber One = new BigNumber(1.0, 0);

        public readonly double Mantissa;
        public readonly int Exponent;

        public double Sign
        {
            get
            {
                if (Mantissa > 0.0) return 1.0;
                if (Mantissa < 0.0) return -1.0;
                return 0.0;
            }
        }

        public bool IsZero => Mantissa == 0.0;
        public bool IsNegative => Mantissa < 0.0;

        /// <summary>有效位数（十进制指数），比 1 大的数的位数约为 Exponent + 1。</summary>
        public double Log10 => IsZero ? double.NegativeInfinity : Exponent + Math.Log10(Math.Abs(Mantissa));

        public BigNumber(double mantissa, int exponent)
        {
            if (double.IsNaN(mantissa))
                throw new ArgumentException("NaN 不能用于 BigNumber", nameof(mantissa));
            if (double.IsInfinity(mantissa))
                throw new ArgumentException("Infinity 不能用于 BigNumber", nameof(mantissa));

            if (mantissa == 0.0)
            {
                Mantissa = 0.0;
                Exponent = 0;
                return;
            }

            double sign = mantissa < 0.0 ? -1.0 : 1.0;
            double abs = Math.Abs(mantissa);
            long exp = exponent;

            // 先用 log10 一次性对齐，避免 1e-300 这种值走几百次循环
            int mag = (int)Math.Floor(Math.Log10(abs));
            if (mag != 0)
            {
                abs /= Pow10(mag);
                exp += mag;
            }

            // 修正 log10 的浮点误差
            while (abs >= 10.0) { abs /= 10.0; exp++; }
            while (abs < 1.0) { abs *= 10.0; exp--; }

            if (exp > MaxExponent)
            {
                // 饱和：保持在可 double 化的上限
                Mantissa = sign * 9.999999999999;
                Exponent = MaxExponent;
                return;
            }

            if (exp < MinExponent)
            {
                // 下溢归零，避免产生无法用 double 表示的数
                Mantissa = 0.0;
                Exponent = 0;
                return;
            }

            // 只保留 13 位有效数字，减少链式运算的误差累积
            abs = Math.Round(abs, 12, MidpointRounding.AwayFromZero);
            if (abs >= 10.0) { abs /= 10.0; exp++; }

            Mantissa = sign * abs;
            Exponent = (int)exp;
        }

        public BigNumber(double value) : this(value, 0) { }

        public BigNumber(long value) : this((double)value, 0) { }

        /// <summary>构造 10^exponent。</summary>
        public static BigNumber FromPow10(int exponent) => new BigNumber(1.0, exponent);

        /// <summary>由 log10 值反推大数，用于开方/幂运算。</summary>
        public static BigNumber FromLog10(double log10)
        {
            if (double.IsNaN(log10)) throw new ArgumentException("NaN 不能用于 BigNumber", nameof(log10));
            if (log10 > MaxExponent + 1) return new BigNumber(9.999999999999, MaxExponent);
            if (log10 < MinExponent) return Zero;

            double e = Math.Floor(log10);
            double m = Math.Pow(10.0, log10 - e);
            return new BigNumber(m, (int)e);
        }

        static double Pow10(int exponent) => Math.Pow(10.0, exponent);

        public double ToDouble() => Mantissa * Pow10(Exponent);

        /// <summary>四舍五入到最近的整数；|值| ≥ 1e12 时小数点已移出 13 位有效数字范围，原样返回。</summary>
        public BigNumber Rounded()
        {
            if (Exponent < 12)
                return new BigNumber(Math.Round(ToDouble(), MidpointRounding.AwayFromZero));
            return this;
        }

        public BigNumber Abs() => Mantissa < 0.0 ? new BigNumber(-Mantissa, Exponent) : this;

        // ---------------- 四则运算 ----------------

        public static BigNumber operator +(BigNumber a, BigNumber b)
        {
            if (a.IsZero) return b;
            if (b.IsZero) return a;

            int e = Math.Max(a.Exponent, b.Exponent);
            int da = a.Exponent - e;
            int db = b.Exponent - e;

            // 量级相差过大时小数一方对结果无贡献
            if (da < -AddAlignLimit) return b;
            if (db < -AddAlignLimit) return a;

            double sum = a.Mantissa * Pow10(da) + b.Mantissa * Pow10(db);
            return new BigNumber(sum, e);
        }

        public static BigNumber operator -(BigNumber a, BigNumber b) => a + (-b);

        public static BigNumber operator -(BigNumber a) => a.IsZero ? Zero : new BigNumber(-a.Mantissa, a.Exponent);

        public static BigNumber operator *(BigNumber a, BigNumber b)
        {
            if (a.IsZero || b.IsZero) return Zero;
            return new BigNumber(a.Mantissa * b.Mantissa, a.Exponent + b.Exponent);
        }

        public static BigNumber operator /(BigNumber a, BigNumber b)
        {
            if (b.IsZero)
                throw new DivideByZeroException("BigNumber 除以零");
            if (a.IsZero) return Zero;
            return new BigNumber(a.Mantissa / b.Mantissa, a.Exponent - b.Exponent);
        }

        public static BigNumber operator *(BigNumber a, double b) => a * new BigNumber(b);
        public static BigNumber operator /(BigNumber a, double b) => a / new BigNumber(b);

        // ---------------- 幂与开方 ----------------

        public static BigNumber Pow(BigNumber a, double power)
        {
            if (power == 0.0) return One;
            if (a.IsZero)
            {
                if (power < 0.0) throw new DivideByZeroException("零不能取负数次幂");
                return Zero;
            }

            if (a.IsNegative)
            {
                // 只有整数次幂对负数有意义
                if (Math.Abs(power % 2.0) != 1.0)
                    throw new ArgumentException("负数只能取奇数整数次幂");
                BigNumber positive = Pow(a.Abs(), power);
                return -positive;
            }

            return FromLog10(a.Log10 * power);
        }

        public static BigNumber Sqrt(BigNumber a) => Pow(a, 0.5);

        public static BigNumber Max(BigNumber a, BigNumber b) => a >= b ? a : b;
        public static BigNumber Min(BigNumber a, BigNumber b) => a <= b ? a : b;

        // ---------------- 比较 ----------------

        public int CompareTo(BigNumber other)
        {
            double s1 = Sign;
            double s2 = other.Sign;
            if (s1 != s2) return s1 < s2 ? -1 : 1; // 负数 < 零 < 正数
            if (s1 == 0.0) return 0;

            if (Exponent != other.Exponent)
            {
                int byExp = Exponent < other.Exponent ? -1 : 1;
                // 归化后同符号时，指数大的绝对值大；负数则结论相反
                return s1 > 0.0 ? byExp : -byExp;
            }

            return Mantissa.CompareTo(other.Mantissa);
        }

        public bool Equals(BigNumber other) => Mantissa.Equals(other.Mantissa) && Exponent == other.Exponent;
        public override bool Equals(object obj) => obj is BigNumber other && Equals(other);
        public override int GetHashCode() => (Mantissa.GetHashCode() * 397) ^ Exponent;

        public static bool operator ==(BigNumber a, BigNumber b) => a.Equals(b);
        public static bool operator !=(BigNumber a, BigNumber b) => !a.Equals(b);
        public static bool operator <(BigNumber a, BigNumber b) => a.CompareTo(b) < 0;
        public static bool operator >(BigNumber a, BigNumber b) => a.CompareTo(b) > 0;
        public static bool operator <=(BigNumber a, BigNumber b) => a.CompareTo(b) <= 0;
        public static bool operator >=(BigNumber a, BigNumber b) => a.CompareTo(b) >= 0;

        // ---------------- 转换 ----------------

        public static implicit operator BigNumber(double value) => new BigNumber(value);
        public static implicit operator BigNumber(long value) => new BigNumber(value);
        public static implicit operator BigNumber(int value) => new BigNumber(value);
        public static explicit operator double(BigNumber value) => value.ToDouble();

        public override string ToString() => NumberFormatter.Format(this);
        public string ToString(NumberFormat format, int decimals = 2) => NumberFormatter.Format(this, format, decimals);
    }
}
