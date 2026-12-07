using System;
using UnityEngine;
#if UNITY_WEBGL && !UNITY_EDITOR
using TapTapMiniGame;
#endif

namespace Game.Framework.Platform
{
    /// <summary>
    /// 系统安全区（顶部摄像头/状态栏、底部手势条）留白来源。
    ///
    /// WebGL 小游戏容器的关键限制：浏览器不会把刘海信息透给 Unity，Screen.safeArea 恒等于全屏，
    /// 所以只读 Screen.safeArea 时真机顶部 UI 一定会被摄像头挖孔盖住。TapTap 小游戏必须读宿主 SDK 的
    /// WindowInfo.safeArea（逻辑像素，屏幕坐标系），取不到时再回退 Screen.safeArea。
    /// </summary>
    public static class SafeAreaProvider
    {
        /// <summary>
        /// 读取安全区留白。top/bottom/screenHeight 单位一致（逻辑像素，screenHeight 为可用窗口高度）；
        /// 返回 false 表示两种来源都不可用，调用方应保持原样。
        /// </summary>
        public static bool TryGetInsets(out float top, out float bottom, out float screenHeight, out string source)
        {
            top = 0f;
            bottom = 0f;
            screenHeight = 0f;
            source = "none";

#if UNITY_WEBGL && !UNITY_EDITOR
            try
            {
                var info = Tap.GetWindowInfo();
                var safeArea = info != null ? info.safeArea : null;
                if (info != null && safeArea != null && safeArea.width > 0d && safeArea.height > 0d)
                {
                    // safeArea 是屏幕坐标；窗口不一定从屏幕顶部开始（宿主自带顶栏），
                    // 用 screenTop + windowHeight 裁到画布可见区域再算留白。
                    double screenH = info.screenHeight > 0d ? info.screenHeight : info.windowHeight;
                    double windowH = info.windowHeight > 0d ? info.windowHeight : screenH;
                    double screenTop = info.screenTop;
                    if (windowH > 0d && screenH > 0d)
                    {
                        top = (float)Math.Max(0d, safeArea.top - screenTop);
                        bottom = (float)Math.Max(0d, screenTop + windowH - safeArea.bottom);
                        screenHeight = (float)windowH;
                        source = "tap";
                        return true;
                    }
                }
            }
            catch (Exception e)
            {
                // 非 TapTap 宿主（微信等）或 SDK 未初始化；回退 Screen.safeArea 即可
                Debug.LogWarning($"[SafeArea] Tap.GetWindowInfo 读取失败，回退 Screen.safeArea：{e.Message}");
            }
#endif

            var screenSafeArea = Screen.safeArea;
            if (screenSafeArea.width > 0f && screenSafeArea.height > 0f && Screen.height > 0f)
            {
                top = Screen.height - (screenSafeArea.y + screenSafeArea.height);
                bottom = screenSafeArea.y;
                screenHeight = Screen.height;
                source = "screen";
                return true;
            }

            return false;
        }
    }
}
