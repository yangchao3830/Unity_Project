using System;
using Game.Framework.Numbers;
using NUnit.Framework;

namespace Game.Framework.Tests
{
    /// <summary>
    /// BigNumber 核心运算测试。任何人改动 Numbers 目录都必须先让这些用例全绿。
    /// 约定：方法名用英文（保持工具链一致），注释说明该用例在守什么底线。
    /// </summary>
    public class BigNumberTests
    {
        const double Tolerance = 1e-9;

        /// <summary>按相对误差比较，避免浮点尾数差异导致误报。</summary>
        static void AssertValue(BigNumber actual, double expected, double tolerance = Tolerance)
        {
            double got = actual.ToDouble();
            double rel = Math.Abs(expected) > 1e-12
                ? Math.Abs(got - expected) / Math.Abs(expected)
                : Math.Abs(got - expected);
            Assert.That(rel, Is.LessThan(tolerance), $"期望 {expected:E3}，实际 {got:E3}（{actual}）");
        }

        [Test]
        public void ZeroAndOne_AreRepresentedCorrectly()
        {
            // 零必须是 (0,0)，否则加法/比较的零值分支会失效
            Assert.That(BigNumber.Zero.IsZero, Is.True);
            Assert.That(BigNumber.One.Mantissa, Is.EqualTo(1.0).Within(1e-12));
            Assert.That(BigNumber.One.Exponent, Is.EqualTo(0));
            Assert.That(default(BigNumber).IsZero, Is.True);
        }

        [Test]
        public void Constructor_NormalizesAutomatically()
        {
            // 构造后必须满足 1 <= |尾数| < 10，所有运算都依赖这个前提
            var small = new BigNumber(0.5, 0);
            Assert.That(small.Mantissa, Is.EqualTo(5.0).Within(1e-12));
            Assert.That(small.Exponent, Is.EqualTo(-1));

            var large = new BigNumber(1234.0, 0);
            Assert.That(large.Mantissa, Is.EqualTo(1.234).Within(1e-12));
            Assert.That(large.Exponent, Is.EqualTo(3));

            var negative = new BigNumber(-0.0025, 0);
            Assert.That(negative.Mantissa, Is.EqualTo(-2.5).Within(1e-12));
            Assert.That(negative.Exponent, Is.EqualTo(-3));
        }

        [Test]
        public void Add_SameMagnitude()
        {
            var a = new BigNumber(1.0, 8);
            var b = new BigNumber(2.0, 8);
            AssertValue(a + b, 3e8);
        }

        [Test]
        public void Add_DifferentMagnitudes()
        {
            // 跨数量级相加不能丢大数部分
            var a = new BigNumber(1.0, 8);
            var b = new BigNumber(1.0, 2);
            AssertValue(a + b, 1e8 + 1e2);
        }

        [Test]
        public void Add_TinyValueIsIgnored()
        {
            // 指数差超过 17 时小数项对 double 尾数无贡献，应直接丢弃且不报错
            var a = new BigNumber(1.0, 8);
            var b = new BigNumber(1.0, -20);
            Assert.That(a + b, Is.EqualTo(a));
        }

        [Test]
        public void Subtract_Self_ReturnsZero()
        {
            var a = new BigNumber(7.5, 12);
            Assert.That(a - a, Is.EqualTo(BigNumber.Zero));
        }

        [Test]
        public void Multiply_IsCorrect()
        {
            var a = new BigNumber(2.0, 5);
            var b = new BigNumber(3.0, 6);
            AssertValue(a * b, 6e11);
        }

        [Test]
        public void Multiply_SaturateInsteadOfOverflow()
        {
            // 指数超出上限时饱和，绝不能产生 Infinity（会污染存档）
            var a = new BigNumber(9.0, 200);
            var result = a * a;
            Assert.That(result.Exponent, Is.EqualTo(BigNumber.MaxExponent));
            Assert.That(double.IsInfinity(result.ToDouble()), Is.False);
        }

        [Test]
        public void Divide_IsCorrect()
        {
            var a = new BigNumber(1.0, 8);
            var b = new BigNumber(2.0, 0);
            AssertValue(a / b, 5e7);
        }

        [Test]
        public void Divide_ByZero_Throws()
        {
            Assert.Throws<DivideByZeroException>(() => { var _ = BigNumber.One / BigNumber.Zero; });
        }

        [Test]
        public void Compare_OrdersValues()
        {
            var million = new BigNumber(1.0, 6);
            var billion = new BigNumber(1.0, 9);

            Assert.That(million < billion, Is.True);
            Assert.That(billion > million, Is.True);
            Assert.That(million >= new BigNumber(1.0, 6), Is.True);
            Assert.That(million <= new BigNumber(1.0, 6), Is.True);
            Assert.That(million == new BigNumber(1.0, 6), Is.True);
            Assert.That(million != billion, Is.True);
        }

        [Test]
        public void Compare_NegativeNumbers()
        {
            // 负数时指数大的反而更小，比较逻辑必须翻转
            var minusBillion = new BigNumber(-1.0, 9);
            var minusMillion = new BigNumber(-1.0, 6);

            Assert.That(minusBillion < minusMillion, Is.True);
            Assert.That(minusMillion > minusBillion, Is.True);
            Assert.That(minusMillion < BigNumber.Zero, Is.True);
            Assert.That(minusMillion < 1, Is.True);
        }

        [Test]
        public void Sqrt_IsCorrect()
        {
            var a = new BigNumber(1.0, 8);
            AssertValue(BigNumber.Sqrt(a), 1e4);
        }

        [Test]
        public void Pow_WithIntegerExponent()
        {
            var a = new BigNumber(2.0, 3);
            AssertValue(BigNumber.Pow(a, 3), 8e9);
        }

        [Test]
        public void Pow_NegativeBaseWithEvenRoot_Throws()
        {
            var a = new BigNumber(-2.0, 3);
            Assert.Throws<ArgumentException>(() => BigNumber.Pow(a, 0.5));
        }

        [Test]
        public void ExponentOutOfRange_SaturatesOrZeroes()
        {
            var over = new BigNumber(1.0, 400);
            Assert.That(over.Exponent, Is.EqualTo(BigNumber.MaxExponent));
            Assert.That(double.IsInfinity(over.ToDouble()), Is.False);

            // 下溢归零，保证不会出现无法表示的极小值
            var under = new BigNumber(1.0, -400);
            Assert.That(under.IsZero, Is.True);
        }

        [Test]
        public void ImplicitConversion_WithInteger()
        {
            BigNumber fromInt = 12345;
            AssertValue(fromInt, 12345);

            BigNumber five = 5;
            Assert.That(BigNumber.One * five == 5, Is.True);
        }

        [Test]
        public void EqualValues_HaveSameHash()
        {
            // 缓存/字典键会用到 GetHashCode，相等值必须一致
            var a = new BigNumber(3.0, 7);
            var b = new BigNumber(3.0, 7);
            Assert.That(a.GetHashCode(), Is.EqualTo(b.GetHashCode()));
            Assert.That(a.Equals(b), Is.True);
        }

        [Test]
        public void LargeMagnitude_Add_IsPrecise()
        {
            // 1e100 + 1e99 = 1.1e100，验证大指数下尾数仍然准确
            var result = new BigNumber(1.0, 100) + new BigNumber(1.0, 99);
            Assert.That(result.Exponent, Is.EqualTo(100));
            Assert.That(result.Mantissa, Is.EqualTo(1.1).Within(1e-9));
        }
    }
}
