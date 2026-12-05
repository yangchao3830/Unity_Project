// 官方文档的广告入口 API（Tap.CreateRewardedVideoAd / TapRewardedVideoAd / TapCreateRewardedVideoAdParam 等）
// 已由预编译 DLL 提供（minihost-plugin.taptap.runtime/editor，Tap 继承 TapBase 获得），
// 事件路由经 moduleHelper → SendMessage("TapSDKManagerHandler") → DLL 内部分发，无需源码封装。
// 此文件只保留 WebGL 运行时宿主探测：PlatformFactory 据此判断是否激活 TapPlatform
// （TapTap 宿主注入 tap 全局对象，微信等其他小程序宿主没有，不会误激活）。
// 参考：https://developer.taptap.cn/minigameapidoc/dev/engine/unity-adaptation/unity-ad/
#if (UNITY_WEBGL || UNITY_MINIGAME || WEIXINMINIGAME) && !(UNITY_EDITOR && TAP_DEBUG_ENABLE)
using System.Runtime.InteropServices;

namespace TapTapMiniGame
{
    /// <summary>jslib 宿主探测（仅 WebGL 有效；编辑器/桌面调用抛异常，由 IsTapTapHost 捕获降级）。</summary>
    public static class TapAdNative
    {
        [DllImport("__Internal")] public static extern int TapAd_IsTapTapHost();

        /// <summary>当前 WebGL 宿主是否为 TapTap 小游戏。</summary>
        public static bool IsTapTapHost()
        {
            try { return TapAd_IsTapTapHost() == 1; }
            catch (System.Exception e)
            {
                UnityEngine.Debug.LogWarning($"[TapAd] 宿主探测失败: {e.Message}");
                return false;
            }
        }
    }
}
#endif
