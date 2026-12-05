using System;
using System.Collections.Generic;

namespace Game.Framework.UI
{
    /// <summary>
    /// 面板基类。负责生命周期与订阅清理，子类只管"打开时做什么、关闭时做什么"。
    ///
    /// 关键约束：面板里订阅的事件/定时刷新，一律通过 Track() 登记，
    /// 关闭时自动 Dispose。这样即使漏写退订，也不会在面板反复开关后回调堆积
    /// （WebGL 上这类泄漏表现为越玩越卡）。
    /// </summary>
    public abstract class UIPanel
    {
        readonly List<IDisposable> _tracked = new List<IDisposable>(8);

        protected UIPanel(string id)
        {
            if (string.IsNullOrEmpty(id)) throw new ArgumentException("面板 ID 不能为空", nameof(id));
            Id = id;
        }

        public string Id { get; }

        public bool IsVisible { get; private set; }

        /// <summary>登记一个生命周期跟随面板的资源（事件订阅、绑定句柄等）。</summary>
        protected void Track(IDisposable subscription)
        {
            if (subscription != null) _tracked.Add(subscription);
        }

        /// <summary>由 UIManager 调用，业务侧不要直接调。</summary>
        public void ShowInternal()
        {
            if (IsVisible) return;
            IsVisible = true;
            OnOpen();
        }

        /// <summary>由 UIManager 调用，业务侧不要直接调。</summary>
        public void HideInternal()
        {
            if (!IsVisible) return;
            IsVisible = false;
            OnClose();
            ReleaseTracked();
        }

        /// <summary>打开时执行：创建绑定、请求数据、播放动画。</summary>
        protected abstract void OnOpen();

        /// <summary>关闭时执行：只做与"可见"相关的清理，资源释放交给 Track。</summary>
        protected abstract void OnClose();

        void ReleaseTracked()
        {
            for (int i = 0; i < _tracked.Count; i++)
            {
                try { _tracked[i]?.Dispose(); }
                catch { /* 单个订阅释放失败不能影响面板关闭 */ }
            }
            _tracked.Clear();
        }
    }

    /// <summary>面板打开/关闭事件，供埋点、音效、红点系统使用。</summary>
    public readonly struct PanelStateChanged
    {
        public readonly string PanelId;
        public readonly bool IsOpen;

        public PanelStateChanged(string panelId, bool isOpen)
        {
            PanelId = panelId;
            IsOpen = isOpen;
        }
    }
}
