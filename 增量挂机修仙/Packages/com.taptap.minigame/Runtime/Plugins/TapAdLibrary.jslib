// 仅提供 WebGL 宿主探测：TapTap 小游戏宿主注入 tap 全局对象（微信等其他宿主没有），
// 供 PlatformFactory 运行时判断是否激活 TapPlatform。
// 广告的创建/加载/展示/事件路由由包内预编译 DLL（TapSDKManagerHandler + MiniHost.jslib + ad.js）完成，
// 无需在此桥接。
var TapAdLibrary = {
    TapAd_IsTapTapHost: function () {
        try {
            return (typeof tap !== 'undefined' && typeof tj !== 'undefined') ? 1 : 0;
        } catch (e) {
            return 0;
        }
    }
};

mergeInto(LibraryManager.library, TapAdLibrary);
