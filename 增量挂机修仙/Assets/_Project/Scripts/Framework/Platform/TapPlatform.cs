using System;
using UnityEngine;
#if UNITY_WEBGL && !UNITY_EDITOR
using TapTapMiniGame;
#endif

namespace Game.Framework.Platform
{
    /// <summary>
    /// TapTap 小游戏实现。激活方式见 PlatformFactory（TAPTAP_BUILD 宏或运行时宿主探测）。
    ///
    /// 激励视频按官方文档 API 实现（2026-11-30 接入，底层为 com.taptap.minigame 包预编译 DLL：
    /// TapSDKManagerHandler + TapRewardedVideoAd/TapBaseAd）：
    /// CreateRewardedVideoAd → OnLoad/OnError/OnClose 注册 → Load → Load 成功后 Show →
    /// OnClose(result.isEnded) 决定发奖。播放完成后 SDK 自动加载下一条。
    ///
    /// 使用前必须把 RewardedVideoAdUnitId 填成 TapTap 开发者后台创建的真实广告位 ID，
    /// 否则广告功能走降级（Supports(RewardedAd)=false，ShowRewardedAd 回调 NotAvailable）。
    /// </summary>
    public sealed class TapPlatform : IPlatformService
    {
        /// <summary>激励视频广告位 ID（TapTap 开发者后台 → 变现能力 → 创建激励视频广告位）。</summary>
        public const string RewardedVideoAdUnitId = ""; // TODO: 填入真实广告位 ID 后广告功能生效

        public string Name => "TapTap";

        public bool Supports(PlatformFeature feature)
        {
            if (feature == PlatformFeature.RewardedAd)
                return !string.IsNullOrEmpty(RewardedVideoAdUnitId);
            // 登录/分享仍未接入 SDK，按缺失处理
            return false;
        }

        public void Login(Action<string> onSuccess, Action<string> onError)
        {
            Debug.LogWarning("[Platform] TapTap 登录 SDK 未接入，回调失败占位");
            onError?.Invoke("TapTap SDK 未接入");
        }

        public void Share(string title, string description, Action<bool> onComplete)
        {
            Debug.LogWarning("[Platform] TapTap 分享 SDK 未接入");
            onComplete?.Invoke(false);
        }

        public void Vibrate(int milliseconds)
        {
            // 真机接 SDK 后改为调用 JS；当前静默忽略
        }

        public bool TryGetServerUtcSeconds(out long seconds)
        {
            seconds = 0;
            return false; // Tap 小游戏无自建服务器，防改表靠本地时间 + 单调时钟
        }

        public void ShowRewardedAd(string placement, Action<AdResult> onComplete)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            ShowRewardedAdNative(placement, onComplete);
#else
            Debug.LogWarning($"[Platform] TapTap 激励视频仅在 TapTap 小游戏运行时可用（{placement}）");
            onComplete?.Invoke(AdResult.NotAvailable);
#endif
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        // 官方最佳实践：一个广告位只建一个实例并复用，播放完自动加载下一条；
        // static 保证场景重载（MainScreenController 重建）后不重复创建
        static TapRewardedVideoAd _ad;
        static Action<AdResult> _pending; // 非 null 表示一次"请求→播放→结算"进行中
        static bool _loaded;
        static bool _showing;

        void ShowRewardedAdNative(string placement, Action<AdResult> onComplete)
        {
            if (string.IsNullOrEmpty(RewardedVideoAdUnitId))
            {
                Debug.LogWarning($"[Platform] 未配置激励视频广告位 ID（TapPlatform.RewardedVideoAdUnitId），{placement} 走降级");
                onComplete?.Invoke(AdResult.NotAvailable);
                return;
            }
            if (_pending != null)
            {
                Debug.LogWarning("[Platform] 激励视频正在加载/播放中，忽略重复请求");
                onComplete?.Invoke(AdResult.NotAvailable);
                return;
            }

            try
            {
                if (_ad == null)
                {
                    _ad = Tap.CreateRewardedVideoAd(new TapCreateRewardedVideoAdParam { adUnitId = RewardedVideoAdUnitId });
                    _ad.OnLoad(_ =>
                    {
                        _loaded = true;
                        // 官方要求：必须 Load 成功后才能 Show（Show 成功回调无意义，OnClose 才是终点）
                        if (_pending != null && !_showing)
                        {
                            _showing = true;
                            _ad.Show(_ => { }, err => { Debug.LogWarning("[Platform] 激励视频展示失败"); Finish(AdResult.Failed); });
                        }
                    });
                    _ad.OnError(e =>
                    {
                        Debug.LogWarning($"[Platform] 激励视频错误: {e?.errMsg}");
                        _loaded = false;
                        _showing = false;
                        Finish(AdResult.Failed);
                    });
                    _ad.OnClose(res =>
                    {
                        _showing = false;
                        _loaded = false; // 播放完 SDK 自动加载下一条，OnLoad 会再次置位
                        Finish(res != null && res.isEnded ? AdResult.Completed : AdResult.Skipped);
                    });
                }

                _pending = onComplete;
                if (_loaded && !_showing)
                {
                    _showing = true;
                    _ad.Show(_ => { }, err => { Debug.LogWarning("[Platform] 激励视频展示失败"); Finish(AdResult.Failed); });
                }
                else
                {
                    // 成功回调与 OnLoad 事件都会触发 Show，_showing 标记去重
                    _ad.Load(_ => { }, err => { Debug.LogWarning("[Platform] 激励视频加载失败"); _loaded = false; Finish(AdResult.Failed); });
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Platform] 激励视频创建/加载异常: {e.Message}");
                _pending = null;
                onComplete?.Invoke(AdResult.Failed);
            }
        }

        static void Finish(AdResult result)
        {
            var callback = _pending;
            _pending = null;
            callback?.Invoke(result);
        }
#endif
    }
}
