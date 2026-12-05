using System;

namespace Game.Framework.Platform
{
    /// <summary>平台能力。业务代码通过 Supports 判断，不允许出现 if (平台 == Tap) 这类硬编码。</summary>
    [Flags]
    public enum PlatformFeature
    {
        None = 0,
        Login = 1 << 0,
        RewardedAd = 1 << 1,
        Share = 1 << 2,
        Vibration = 1 << 3,
        ServerTime = 1 << 4,
        CloudSave = 1 << 5
    }

    /// <summary>激励视频播放结果。</summary>
    public enum AdResult
    {
        /// <summary>看完，可以发奖励。</summary>
        Completed = 0,

        /// <summary>玩家中途关闭，不发奖励。</summary>
        Skipped = 1,

        /// <summary>加载/播放失败。</summary>
        Failed = 2,

        /// <summary>当前平台不支持广告（编辑器、未接 SDK）。</summary>
        NotAvailable = 3
    }

    /// <summary>
    /// 平台能力抽象：广告、登录、分享、震动、服务器时间、云存档。
    ///
    /// 设计原则：
    /// 1. 每个能力都必须允许"不存在"——Tap/微信/抖音的 SDK 能力并不一致，
    ///    业务侧只问 Supports，拿到 false 就走降级逻辑；
    /// 2. 所有回调都要在"不支持"时也回调一次，避免业务侧永久等待；
    /// 3. 时间源优先用服务器时间，取不到就让调用方回退到本地时间（并做好防改表）。
    /// </summary>
    public interface IPlatformService
    {
        /// <summary>平台名，用于日志与埋点（Editor / TapTap / WeChat / Douyin）。</summary>
        string Name { get; }

        bool Supports(PlatformFeature feature);

        /// <summary>登录。成功回调返回平台侧用户 ID（编辑器下为 "editor_user"）。</summary>
        void Login(Action<string> onSuccess, Action<string> onError);

        /// <summary>播放激励视频。不支持时立刻回调 NotAvailable。</summary>
        void ShowRewardedAd(string placement, Action<AdResult> onComplete);

        /// <summary>分享。回调参数表示是否成功。</summary>
        void Share(string title, string description, Action<bool> onComplete);

        /// <summary>震动。不支持的平台上静默忽略，绝不抛异常。</summary>
        void Vibrate(int milliseconds);

        /// <summary>取服务器时间（Unix 秒）。不支持时返回 false，调用方回退本地时间。</summary>
        bool TryGetServerUtcSeconds(out long seconds);
    }
}
