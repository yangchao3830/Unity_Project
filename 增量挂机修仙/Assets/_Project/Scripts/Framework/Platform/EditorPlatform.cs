using System;
using UnityEngine;

namespace Game.Framework.Platform
{
    /// <summary>
    /// 编辑器 / 桌面端实现：除震动外全部降级，但**每个回调都会触发**，
    /// 保证在编辑器里跑完整流程（领奖励、读云档）不会卡在等待状态。
    /// </summary>
    public sealed class EditorPlatform : IPlatformService
    {
        public string Name => "Editor";

        public bool Supports(PlatformFeature feature) =>
            // 编辑器里只假装支持震动（打日志），其余都不支持
            feature == PlatformFeature.Vibration;

        public void Login(Action<string> onSuccess, Action<string> onError)
        {
            Debug.Log("[Platform] Editor 登录：使用本地测试账号");
            onSuccess?.Invoke("editor_user");
        }

        public void ShowRewardedAd(string placement, Action<AdResult> onComplete)
        {
            Debug.Log($"[Platform] Editor 无广告 SDK（{placement}），按不可用处理；调试可用 OfflineAdStub 发奖励");
            onComplete?.Invoke(AdResult.NotAvailable);
        }

        public void Share(string title, string description, Action<bool> onComplete)
        {
            Debug.Log($"[Platform] Editor 分享：{title} - {description}");
            onComplete?.Invoke(false);
        }

        public void Vibrate(int milliseconds)
        {
            Debug.Log($"[Platform] Editor 震动 {milliseconds}ms（无实际效果）");
        }

        public bool TryGetServerUtcSeconds(out long seconds)
        {
            seconds = 0;
            return false; // 编辑器没有服务器时间，调用方回退本地时间
        }
    }
}
