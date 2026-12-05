using System;
using Game.Framework.Numbers;

namespace Game.Framework.Time
{
    /// <summary>离线结算结果。UI 结算弹窗直接读这里，不用自己算。</summary>
    public readonly struct OfflineResult
    {
        /// <summary>真实离线秒数（未截断）。</summary>
        public readonly double RawSeconds;

        /// <summary>实际参与结算的秒数（截断到上限后）。</summary>
        public readonly double EffectiveSeconds;

        /// <summary>离线期间获得的总量。</summary>
        public readonly BigNumber Gain;

        /// <summary>是否因为超过上限被截断（UI 提示"已达离线收益上限"用）。</summary>
        public readonly bool WasCapped;

        public OfflineResult(double rawSeconds, double effectiveSeconds, BigNumber gain, bool wasCapped)
        {
            RawSeconds = rawSeconds;
            EffectiveSeconds = effectiveSeconds;
            Gain = gain;
            WasCapped = wasCapped;
        }

        public static OfflineResult Empty => new OfflineResult(0, 0, BigNumber.Zero, false);
    }

    /// <summary>
    /// 离线收益计算。
    ///
    /// 关键约定：
    /// 1. 离线时间上限由调用方传入（来自配置表，默认 8 小时），代码里不写死；
    /// 2. 时间倒流（玩家改表往回拨）按 0 处理，不给收益也不报错；
    /// 3. 用分段积分而不是"当前秒产 × 时长"，因为离线期间加速 buff 会到期、
    ///    多段收益不同；分段粒度默认 60 秒，8 小时最多 480 段，开销可忽略。
    /// </summary>
    public static class OfflineCalculator
    {
        /// <summary>默认离线上限 8 小时。仅作兜底，实际值必须来自配置。</summary>
        public const double DefaultCapSeconds = 8 * 3600;

        /// <summary>默认分段粒度（秒）。粒度越细越准，但计算次数越多。</summary>
        public const double DefaultStepSeconds = 60;

        /// <summary>
        /// 计算离线收益。
        /// </summary>
        /// <param name="lastSavedUnixSeconds">存档里记录的离线时间点（Unix 秒）。</param>
        /// <param name="nowUnixSeconds">当前时间（Unix 秒）。</param>
        /// <param name="capSeconds">离线上限秒数，小于等于 0 表示不限制。</param>
        /// <param name="rateAt">给定「离线第几秒」返回该时刻的每秒产出，允许随时间变化。</param>
        /// <param name="stepSeconds">分段粒度。</param>
        public static OfflineResult Calculate(
            long lastSavedUnixSeconds,
            long nowUnixSeconds,
            double capSeconds,
            Func<double, BigNumber> rateAt,
            double stepSeconds = DefaultStepSeconds)
        {
            double raw = nowUnixSeconds - lastSavedUnixSeconds;

            // 时间倒流：玩家改表或时区异常，一律按 0 收益处理
            if (raw <= 0) return OfflineResult.Empty;

            double effective = capSeconds > 0 ? Math.Min(raw, capSeconds) : raw;
            bool wasCapped = effective < raw - 1e-6;

            BigNumber gain = Integrate(effective, rateAt, stepSeconds);
            return new OfflineResult(raw, effective, gain, wasCapped);
        }

        /// <summary>
        /// 分段积分：Σ(该段秒产 × 该段时长)。
        /// 与在线 Tick 用同一套「秒产」定义，保证在线/离线结果一致。
        /// </summary>
        public static BigNumber Integrate(double seconds, Func<double, BigNumber> rateAt, double stepSeconds = DefaultStepSeconds)
        {
            if (seconds <= 0 || rateAt == null) return BigNumber.Zero;
            if (stepSeconds <= 0) stepSeconds = seconds;

            BigNumber total = BigNumber.Zero;
            double elapsed = 0;

            while (elapsed < seconds)
            {
                double step = Math.Min(stepSeconds, seconds - elapsed);
                total += rateAt(elapsed) * step;
                elapsed += step;
            }

            return total;
        }
    }
}
