using System;

namespace Game.Framework.Time
{
    /// <summary>
    /// 时间源抽象。作用是把「时间从哪来」和「时间怎么用」解耦：
    /// 正式运行时用系统时间/平台时间，单测和数值模拟时用可控的假时间。
    /// </summary>
    public interface ITimeSource
    {
        /// <summary>Unix 秒（UTC）。用于离线收益计算，不受游戏暂停影响。</summary>
        long UnixSeconds { get; }

        /// <summary>会话内单调递增的未缩放秒数。用于 Tick 驱动，暂停/加速不影响它。</summary>
        double UnscaledSeconds { get; }

        /// <summary>
        /// 时间是否可信。系统时间可被玩家修改；平台提供服务器时间时为 true，
        /// 用于决定要不要做额外的防改表处理。
        /// </summary>
        bool IsTrustworthy { get; }
    }

    /// <summary>基于本机系统时间的实现。可被玩家改表，只能做软防护。</summary>
    public sealed class SystemTimeSource : ITimeSource
    {
        readonly DateTimeOffset _origin;

        public SystemTimeSource()
        {
            _origin = DateTimeOffset.UtcNow;
        }

        public long UnixSeconds => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        public double UnscaledSeconds => (DateTimeOffset.UtcNow - _origin).TotalSeconds;

        /// <summary>本机时间，天然不可信。</summary>
        public bool IsTrustworthy => false;
    }

    /// <summary>
    /// 手动拨动的假时间，用于单测与数值模拟器。
    /// 生产代码不应该出现它，只允许在测试/工具里 new。
    /// </summary>
    public sealed class ManualTimeSource : ITimeSource
    {
        public long UnixSeconds { get; set; }

        public double UnscaledSeconds { get; set; }

        public bool IsTrustworthy { get; set; }

        public void Advance(double seconds)
        {
            UnscaledSeconds += seconds;
            UnixSeconds += (long)Math.Round(seconds);
        }
    }
}
