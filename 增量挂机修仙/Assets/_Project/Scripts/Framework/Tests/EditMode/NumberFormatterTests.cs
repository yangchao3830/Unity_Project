using Game.Framework.Numbers;
using NUnit.Framework;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 数字显示格式测试。显示规则一旦确定会被所有 UI 引用，改动需同步 UI 说明文档。
    /// 约定：方法名用英文，注释说明该规则保护什么体验。
    /// </summary>
    public class NumberFormatterTests
    {
        [Test]
        public void Zero_FormatsAsZero()
        {
            // 零不能显示成 "0.00" 或空串
            Assert.That(NumberFormatter.Format(BigNumber.Zero), Is.EqualTo("0"));
        }

        [Test]
        public void BelowTenThousand_ShowsRawNumber()
        {
            // 一万以下玩家能直接读懂，不套单位
            Assert.That(NumberFormatter.Format((BigNumber)9999), Is.EqualTo("9999"));
            Assert.That(NumberFormatter.Format((BigNumber)1234), Is.EqualTo("1234"));
        }

        [Test]
        public void ChineseUnits_Progression()
        {
            // 每 4 个数量级进一档：万(1e4) 亿(1e8) 兆(1e12) 京(1e16) 垓(1e20)
            Assert.That(NumberFormatter.Format((BigNumber)10000), Is.EqualTo("1万"));
            Assert.That(NumberFormatter.Format((BigNumber)12345), Is.EqualTo("1.23万"));
            Assert.That(NumberFormatter.Format(new BigNumber(1.0, 8)), Is.EqualTo("1亿"));
            Assert.That(NumberFormatter.Format(new BigNumber(1.5, 12)), Is.EqualTo("1.5兆"));
            Assert.That(NumberFormatter.Format(new BigNumber(1.0, 20)), Is.EqualTo("1垓"));
        }

        [Test]
        public void BeyondHighestUnit_UsesScientific()
        {
            // 超过最高单位后转科学计数法，避免出现 "10000垓" 这种难读写法
            Assert.That(NumberFormatter.Format(new BigNumber(1.0, 24)), Is.EqualTo("1e24"));
            Assert.That(NumberFormatter.Format(new BigNumber(1.0, 100)), Is.EqualTo("1e100"));
        }

        [Test]
        public void Scientific_Format()
        {
            Assert.That(NumberFormatter.Format(new BigNumber(1.23, 8), NumberFormat.Scientific), Is.EqualTo("1.23e8"));
        }

        [Test]
        public void Negative_HasMinusSign()
        {
            Assert.That(NumberFormatter.Format((BigNumber)(-12345)), Is.EqualTo("-1.23万"));
        }

        [Test]
        public void SmallDecimals_KeepSignificantDigits()
        {
            // 小于 1 的数要保留有效位，不能被截成 0
            Assert.That(NumberFormatter.Format((BigNumber)0.5), Is.EqualTo("0.5"));
            Assert.That(NumberFormatter.Format(new BigNumber(1.23, -3)), Is.EqualTo("0.00123"));
        }

        [Test]
        public void DecimalsCanBeSpecified()
        {
            Assert.That(NumberFormatter.Format((BigNumber)12345, 0), Is.EqualTo("1万"));
            Assert.That(NumberFormatter.Format((BigNumber)12345, 3), Is.EqualTo("1.235万"));
        }

        [Test]
        public void Plain_Format()
        {
            // 明细/调试用，不带单位
            Assert.That(NumberFormatter.Format((BigNumber)12345, NumberFormat.Plain), Is.EqualTo("12345"));
        }

        [Test]
        public void PerSecond_Suffix()
        {
            Assert.That(NumberFormatter.FormatPerSecond(new BigNumber(1.2, 4)), Is.EqualTo("1.2万/秒"));
        }

        [Test]
        public void PerSecond_RoundedToInteger_UsesHalfUp()
        {
            // 顶栏灵石加成按整数显示：0.5 必须进位，不能依赖 F0 的偶数舍入
            Assert.That(NumberFormatter.FormatPerSecond(new BigNumber(2.5).Rounded(), 0), Is.EqualTo("3/秒"));
            Assert.That(NumberFormatter.FormatPerSecond(new BigNumber(2.4).Rounded(), 0), Is.EqualTo("2/秒"));
            Assert.That(NumberFormatter.FormatPerSecond(new BigNumber(0.5).Rounded(), 0), Is.EqualTo("1/秒"));
            Assert.That(NumberFormatter.FormatPerSecond(new BigNumber(0.4).Rounded(), 0), Is.EqualTo("0/秒"));
        }
    }
}
