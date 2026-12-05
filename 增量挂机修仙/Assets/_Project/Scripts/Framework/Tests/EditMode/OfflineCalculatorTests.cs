using Game.Framework.Numbers;
using Game.Framework.Time;
using NUnit.Framework;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 离线收益测试。守三件事：上限生效、时间倒流归零、收益随时间变化时分段积分正确。
    /// </summary>
    public class OfflineCalculatorTests
    {
        [Test]
        public void ZeroElapsed_ReturnsEmpty()
        {
            var result = OfflineCalculator.Calculate(1000, 1000, 8 * 3600, _ => new BigNumber(10));

            Assert.That(result.Gain.IsZero, Is.True);
            Assert.That(result.WasCapped, Is.False);
        }

        [Test]
        public void NegativeElapsed_ReturnsEmpty()
        {
            // 玩家把系统时间往回拨：不报错、不给收益
            var result = OfflineCalculator.Calculate(10000, 5000, 8 * 3600, _ => new BigNumber(10));

            Assert.That(result.Gain.IsZero, Is.True);
            Assert.That(result.EffectiveSeconds, Is.EqualTo(0));
        }

        [Test]
        public void OneHour_AtTenPerSecond()
        {
            var result = OfflineCalculator.Calculate(0, 3600, 8 * 3600, _ => new BigNumber(10));

            Assert.That(result.RawSeconds, Is.EqualTo(3600).Within(1e-6));
            Assert.That(result.EffectiveSeconds, Is.EqualTo(3600).Within(1e-6));
            Assert.That(result.Gain.ToDouble(), Is.EqualTo(36000).Within(1e-6));
            Assert.That(result.WasCapped, Is.False);
        }

        [Test]
        public void OverCap_IsTruncatedToEightHours()
        {
            // 离线 20 小时，上限 8 小时
            var result = OfflineCalculator.Calculate(0, 20 * 3600, 8 * 3600, _ => new BigNumber(10));

            Assert.That(result.EffectiveSeconds, Is.EqualTo(8 * 3600).Within(1e-6));
            Assert.That(result.Gain.ToDouble(), Is.EqualTo(8 * 3600 * 10).Within(1e-3));
            Assert.That(result.WasCapped, Is.True);
        }

        [Test]
        public void ZeroCap_MeansUnlimited()
        {
            var result = OfflineCalculator.Calculate(0, 24 * 3600, 0, _ => new BigNumber(1));

            Assert.That(result.EffectiveSeconds, Is.EqualTo(24 * 3600).Within(1e-6));
            Assert.That(result.WasCapped, Is.False);
        }

        [Test]
        public void RateChanges_AreIntegratedPerSegment()
        {
            // 前 120 秒每秒 1，之后每秒 2，共 240 秒 → 60*1*2 + 60*2*2 = 360
            double RateAt(double elapsed) => elapsed < 120 ? 1 : 2;

            var result = OfflineCalculator.Calculate(
                0, 240, 0,
                elapsed => new BigNumber(RateAt(elapsed)),
                stepSeconds: 60);

            Assert.That(result.Gain.ToDouble(), Is.EqualTo(360).Within(1e-6));
        }

        [Test]
        public void LargeMagnitude_StaysPrecise()
        {
            // 1e100/秒 × 3600 秒 = 3.6e103，不能被 double 吃掉
            var result = OfflineCalculator.Calculate(0, 3600, 0, _ => new BigNumber(1.0, 100));

            Assert.That(result.Gain.Exponent, Is.EqualTo(103));
            Assert.That(result.Gain.Mantissa, Is.EqualTo(3.6).Within(1e-9));
        }

        [Test]
        public void ManualTimeSource_DrivesOfflineCalculation()
        {
            // 用假时间验证「存档时间 → 当前时间」的完整链路
            var time = new ManualTimeSource { UnixSeconds = 1000 };
            time.Advance(7200);

            var result = OfflineCalculator.Calculate(1000, time.UnixSeconds, 8 * 3600, _ => new BigNumber(5));

            Assert.That(result.EffectiveSeconds, Is.EqualTo(7200).Within(1e-6));
            Assert.That(result.Gain.ToDouble(), Is.EqualTo(36000).Within(1e-6));
        }
    }
}
