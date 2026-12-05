using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.UI
{
    /// <summary>
    /// 安全区适配：把系统状态栏/刘海（顶部）与手势条（底部）内缩换算成设计像素，
    /// 分别叠加到 .screen（主界面）、.overlay-panel（二级面板）、.battle-root（战斗面板）
    /// 的上下 padding——顶部 UI 下移、底部 UI 上移；各面板的背景图/压暗层不受
    /// padding 影响（绝对定位），仍满屏铺满。
    /// 读 Screen.safeArea；若运行环境（小游戏容器等）上报不可靠（恒为全屏），
    /// 用 fallbackInsets 手动兜底。启动日志输出一次换算结果，便于真机调试确认。
    /// 注意：Tuanjie 对未解析样式/零布局元素 resolvedStyle 返回 0 而非 NaN，
    /// 基准 padding 必须等元素布局就绪后捕获；面板多为预创建+隐藏（layout 0），
    /// 显示瞬间靠元素自身 GeometryChangedEvent 补齐基准与应用。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SafeAreaFitter : MonoBehaviour
    {
        [SerializeField] string[] targetClasses = { "screen", "overlay-panel", "battle-root" };
        [Tooltip("手动追加留白（设计像素：x=顶部, y=底部），叠加在 Screen.safeArea 之上；上报不可靠时可兜底")]
        [SerializeField] Vector2 fallbackInsets = Vector2.zero;
        [Tooltip("首次生效时输出 safeArea 原始值与换算结果")]
        [SerializeField] bool logOnce = true;

        class Target
        {
            public VisualElement Element;
            public EventCallback<GeometryChangedEvent> Handler;
            public float BaseTop = float.NaN;
            public float BaseBottom = float.NaN;
        }

        VisualElement _root;
        readonly Dictionary<VisualElement, Target> _targets = new Dictionary<VisualElement, Target>();
        float _lastTop, _lastBottom;
        bool _logged;
        bool _hasInsets;

        void OnEnable()
        {
            var document = GetComponent<UIDocument>();
            if (document == null) document = GetComponentInParent<UIDocument>();
            _root = document != null ? document.rootVisualElement : null;
            if (_root == null) return;
            _root.RegisterCallback<GeometryChangedEvent>(OnRootGeometryChanged);
            Apply();
        }

        void OnDisable()
        {
            if (_root != null)
                _root.UnregisterCallback<GeometryChangedEvent>(OnRootGeometryChanged);
            foreach (var target in _targets.Values)
            {
                if (target.Handler != null)
                    target.Element.UnregisterCallback(target.Handler);
            }
            _targets.Clear();
        }

        void OnRootGeometryChanged(GeometryChangedEvent evt) => Apply();

        /// <summary>立即按当前 Screen.safeArea + fallbackInsets 重新计算并应用（也可外部调用测试）。</summary>
        public void Apply()
        {
            if (_root == null) return;

            float topDesign = 0f, bottomDesign = 0f;
            var sa = Screen.safeArea;
            if (sa.width > 0f && sa.height > 0f && Screen.width > 0f && Screen.height > 0f)
            {
                float topDevice = Screen.height - (sa.y + sa.height);
                float bottomDevice = sa.y;
                float panelWidth = _root.layout.width;
                float deviceToDesign = panelWidth > 0f ? panelWidth / Screen.width : 1f;
                topDesign = topDevice * deviceToDesign;
                bottomDesign = bottomDevice * deviceToDesign;
            }
            topDesign += fallbackInsets.x;
            bottomDesign += fallbackInsets.y;

            if (!_logged && logOnce)
            {
                _logged = true;
                Debug.Log($"[SafeArea] screen={Screen.width}x{Screen.height} safeArea={sa} " +
                          $"=> top={topDesign:F0}px bottom={bottomDesign:F0}px (设计像素)");
            }

            _lastTop = topDesign;
            _lastBottom = bottomDesign;
            _hasInsets = true;

            CollectTargets();
            foreach (var target in _targets.Values)
            {
                TryCaptureBase(target);
                ApplyTo(target);
            }
        }

        void OnTargetGeometryChanged(Target target)
        {
            // 预创建的隐藏面板显示瞬间布局从 0 变满：此刻补基准并应用当前留白
            if (!_hasInsets) return;
            TryCaptureBase(target);
            ApplyTo(target);
        }

        void TryCaptureBase(Target target)
        {
            if (!float.IsNaN(target.BaseTop)) return;
            var el = target.Element;
            if (!(el.layout.width > 0f) || !(el.layout.height > 0f)) return; // 未布局（含隐藏）不取，防 0 锁死
            target.BaseTop = el.resolvedStyle.paddingTop;
            target.BaseBottom = el.resolvedStyle.paddingBottom;
        }

        void ApplyTo(Target target)
        {
            if (float.IsNaN(target.BaseTop)) return; // 基准未就绪，等元素的布局事件
            target.Element.style.paddingTop = target.BaseTop + _lastTop;
            target.Element.style.paddingBottom = target.BaseBottom + _lastBottom;
        }

        /// <summary>面板可能延迟创建（战斗面板等），每次应用时增量收集；基准只在元素布局就绪后捕获一次。
        /// 贴底抽屉面板（.panel-bottom-sheet 内）位于屏幕中部，顶部安全区留白不适用，直接跳过。</summary>
        void CollectTargets()
        {
            foreach (var cls in targetClasses)
            {
                _root.Query<VisualElement>(className: cls).ForEach(el =>
                {
                    if (el == null || _targets.ContainsKey(el)) return;
                    var parent = el.parent;
                    if (parent != null && parent.ClassListContains("panel-bottom-sheet")) return;
                    var target = new Target { Element = el };
                    target.Handler = evt => OnTargetGeometryChanged(target);
                    el.RegisterCallback(target.Handler);
                    _targets.Add(el, target);
                });
            }
        }
    }
}
