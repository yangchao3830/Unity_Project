using System;

namespace Game.Framework.Core
{
    /// <summary>
    /// 强类型事件总线接口。
    /// 用泛型类型做事件标识，杜绝字符串键拼错、以及 Publish(object) 带来的装箱。
    /// </summary>
    public interface IEventBus
    {
        /// <summary>订阅事件，返回的句柄 Dispose 即退订（UI 面板在 OnClose 里 Dispose 即可）。</summary>
        IDisposable Subscribe<T>(Action<T> handler);

        /// <summary>发布事件，同步调用所有订阅者。</summary>
        void Publish<T>(T evt);

        /// <summary>手动退订。派发过程中调用会延后到本轮结束生效。</summary>
        void Unsubscribe<T>(Action<T> handler);

        /// <summary>清空所有订阅（退出游戏、场景重载时用）。</summary>
        void Clear();
    }
}
