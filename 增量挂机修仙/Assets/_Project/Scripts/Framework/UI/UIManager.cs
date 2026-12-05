using System;
using System.Collections.Generic;
using Game.Framework.Core;

namespace Game.Framework.UI
{
    /// <summary>
    /// 面板栈管理：打开/关闭/返回，以及模态遮挡标记。
    ///
    /// 与 UI Toolkit 的关系：这个类只关心"谁在哪一层、谁挡住了谁"，
    /// 不引用 UIDocument / VisualElement。真正显示由各自面板实现负责，
    /// 这样逻辑可以脱离引擎单测，将来换渲染方式也不用重写。
    /// </summary>
    public sealed class UIManager
    {
        readonly Dictionary<string, UIPanel> _panels = new Dictionary<string, UIPanel>(16, StringComparer.Ordinal);
        readonly List<UIPanel> _stack = new List<UIPanel>(8);
        readonly HashSet<string> _modalPanels = new HashSet<string>(StringComparer.Ordinal);
        readonly IEventBus _events;

        public UIManager(IEventBus events = null)
        {
            _events = events;
        }

        /// <summary>当前打开的面板栈（栈顶 = 最后打开）。</summary>
        public IReadOnlyList<UIPanel> Stack => _stack;

        public int OpenCount => _stack.Count;

        /// <summary>栈顶是否有模态面板（挡住下层点击）。</summary>
        public bool IsBlockedByModal
            => _stack.Count > 0 && _modalPanels.Contains(_stack[_stack.Count - 1].Id);

        public UIPanel Top => _stack.Count > 0 ? _stack[_stack.Count - 1] : null;

        public void Register(UIPanel panel)
        {
            if (panel == null) throw new ArgumentNullException(nameof(panel));
            if (_panels.ContainsKey(panel.Id))
                throw new InvalidOperationException($"面板 {panel.Id} 重复注册");

            _panels.Add(panel.Id, panel);
        }

        public bool IsOpen(string panelId)
            => !string.IsNullOrEmpty(panelId) && _panels.TryGetValue(panelId, out var panel) && panel.IsVisible;

        /// <summary>面板是否已注册。导航按钮点击前用它兜底，避免点到未注册的面板直接抛异常。</summary>
        public bool IsRegistered(string panelId)
            => !string.IsNullOrEmpty(panelId) && _panels.ContainsKey(panelId);

        /// <summary>打开面板。已打开时不做任何事（幂等），避免连点重复创建绑定。</summary>
        public void Open(string panelId, bool modal = false)
        {
            UIPanel panel = RequirePanel(panelId);
            if (panel.IsVisible) return;

            if (modal) _modalPanels.Add(panelId);

            _stack.Add(panel);
            panel.ShowInternal();
            _events?.Publish(new PanelStateChanged(panelId, true));
        }

        /// <summary>关闭指定面板（不必是栈顶）。未打开时返回 false。</summary>
        public bool Close(string panelId)
        {
            if (string.IsNullOrEmpty(panelId)) return false;
            if (!_panels.TryGetValue(panelId, out var panel)) return false;
            if (!panel.IsVisible) return false;

            _stack.Remove(panel);
            _modalPanels.Remove(panelId);
            panel.HideInternal();
            _events?.Publish(new PanelStateChanged(panelId, false));
            return true;
        }

        /// <summary>关闭栈顶（返回键行为）。没有可关的返回 false。</summary>
        public bool CloseTop()
        {
            if (_stack.Count == 0) return false;
            return Close(_stack[_stack.Count - 1].Id);
        }

        /// <summary>全部关闭（切场景、重置流程时用）。</summary>
        public void CloseAll()
        {
            for (int i = _stack.Count - 1; i >= 0; i--) Close(_stack[i].Id);
            _stack.Clear();
            _modalPanels.Clear();
        }

        UIPanel RequirePanel(string panelId)
        {
            if (string.IsNullOrEmpty(panelId)) throw new ArgumentException("面板 ID 不能为空", nameof(panelId));
            if (_panels.TryGetValue(panelId, out var panel)) return panel;
            throw new KeyNotFoundException($"未注册的面板：{panelId}");
        }
    }
}
