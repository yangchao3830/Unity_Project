using UnityEngine;

namespace Game.Framework.Platform
{
    /// <summary>
    /// 平台实现的创建入口。业务代码只拿 IPlatformService，不关心具体平台。
    ///
    /// 判定顺序：
    /// 1. 编译宏 TAPTAP_BUILD && 非编辑器（构建脚本显式注入时强制 TapTap）
    /// 2. WebGL 运行时宿主探测：TapTap 小游戏宿主注入 tap 全局对象 → TapPlatform（微信等宿主不受影响）
    /// 3. 其余（编辑器 / 桌面 / 未识别宿主）→ EditorPlatform
    ///
    /// 新平台（微信/抖音）接入时，在这里加一个分支 + 一个实现类即可。
    /// </summary>
    public static class PlatformFactory
    {
        public static IPlatformService Create()
        {
#if TAPTAP_BUILD && !UNITY_EDITOR
            // 构建脚本显式注入宏：强制走 TapTap
            return new TapPlatform();
#elif UNITY_WEBGL && !UNITY_EDITOR
            // WebGL 运行时探测宿主：TapTap 小游戏宿主注入 tap 全局对象（jslib 探测，见 TapAdLibrary.jslib），
            // 微信等其他小程序宿主探测为 false，不会误激活 TapTap 专用实现
            if (TapTapMiniGame.TapAdNative.IsTapTapHost()) return new TapPlatform();
            Debug.LogWarning("[Platform] WebGL 运行时未检测到 TapTap 宿主，回退 EditorPlatform");
            return new EditorPlatform();
#else
            if (Application.isEditor) return new EditorPlatform();

            // 非编辑器、未接 SDK 时也先给编辑器实现，保证回调不会悬空
            Debug.LogWarning("[Platform] 未匹配到平台实现，回退到 EditorPlatform");
            return new EditorPlatform();
#endif
        }
    }
}
