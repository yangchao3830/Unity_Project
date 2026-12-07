using System.Collections.Generic;
using Game.Framework.Platform;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.UI
{
    /// <summary>
    /// 安全区适配：把系统状态栏/刘海（顶部）与手势条（底部）内缩换算成设计像素，
    /// 分别叠加到 .screen（主界面）、.overlay-panel（二级面板）、.battle-root（战斗面板）
    /// 的上下 padding——顶部 UI 下移、底部 UI 上移；各面板的背景图/压暗层不受
    /// padding 影响（绝对定位），仍满屏铺满。
    /// 数据来源见 SafeAreaProvider：TapTap 小游戏读宿主 SDK（Screen.safeArea 在 WebGL 容器里恒为全屏，
    /// 只靠它会漏掉真机顶部摄像头），其余环境回退 Screen.safeArea，再用 fallbackInsets 手动兜底。
    /// 注意：Tuanjie 对未解析样式/零布局元素 resolvedStyle 返回 0 而非 NaN，
    /// 基准 padding 必须等元素布局就绪后捕获；面板多为预创建+隐藏（layout 0），
    /// 显示瞬间靠元素自身 GeometryChangedEvent 补齐基准与应用。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SafeAreaFitter : MonoBehaviour
    {
        [SerializeField] string[] targetClasses = { "screen", "overlay-panel", "battle-root" };
        [Tooltip("手动追加留白（设计像素：x=顶部, y=底部），叠加在系统安全区之上；系统上报不可靠时兜底")]
        [SerializeField] Vector2 fallbackInsets = Vector2.zero;
        [Tooltip("首次生效时输出 safeArea 原始值与换算结果")]
        [SerializeField] bool logOnce = true;
        [Tooltip("启动后轮询安全区的时长（秒）：宿主 SDK 可能比 UI 晚就绪，等到真实值再应用一次")]
        [SerializeField] float startupProbeSeconds = 3f;

        class Target
        {
            public VisualElement Element;
            public EventCallback<GeometryChangedEvent> Handler;
            public float BaseTop = float.NaN;
            public float BaseBottom = float.NaN;
        }

        VisualElement _root;
        bool _rootHooked;
        readonly Dictionary<VisualElement, Target> _targets = new Dictionary<VisualElement, Target>();
        float _lastTop, _lastBottom;
        bool _logged;
        bool _hasInsets;

        // 原始读数缓存：用于判断宿主安全区是否变化（启动轮询期间生效）
        string _lastSource = "none";
        float _lastRawTop = float.NaN;
        float _lastRawBottom = float.NaN;
        float _lastRawScreenH = float.NaN;

        float _probeTimer;
        float _probeUntil;

        void OnEnable()
        {
            AcquireRoot();
            Apply();
            _probeTimer = 0f;
            _probeUntil = Time.unscaledTime + Mathf.Max(0f, startupProbeSeconds);
        }

        void OnDisable()
        {
            if (_root != null && _rootHooked)
                _root.UnregisterCallback<GeometryChangedEvent>(OnRootGeometryChanged);
            foreach (var target in _targets.Values)
            {
                if (target.Handler != null)
                    target.Element.UnregisterCallback(target.Handler);
            }
            _targets.Clear();
            _root = null;
            _rootHooked = false;
        }

        void Update()
        {
            // 宿主 SDK（TapTap WindowInfo）常在首帧之后才给出真实 safeArea：
            // 启动后短时间内低频重读，值变了就再应用一次，随后交给布局事件。
            if (Time.unscaledTime >= _probeUntil) return;
            _probeTimer -= Time.unscaledDeltaTime;
            if (_probeTimer > 0f) return;
            _probeTimer = 0.25f;

            if (!AcquireRoot()) return;
            if (SafeAreaProvider.TryGetInsets(out float rawTop, out float rawBottom, out float rawScreenH, out string source)
                && (source != _lastSource
                    || !Mathf.Approximately(rawTop, _lastRawTop)
                    || !Mathf.Approximately(rawBottom, _lastRawBottom)
                    || !Mathf.Approximately(rawScreenH, _lastRawScreenH)))
            {
                Apply();
            }
        }

        void OnRootGeometryChanged(GeometryChangedEvent evt) => Apply();

        /// <summary>立即按当前系统安全区 + fallbackInsets 重新计算并应用（也可外部调用测试）。</summary>
        public void Apply()
        {
            if (!AcquireRoot()) return;

            bool hasSource = SafeAreaProvider.TryGetInsets(out float rawTop, out float rawBottom,
                out float rawScreenH, out string source);
            bool sourceChanged = source != _lastSource
                || !Mathf.Approximately(rawTop, _lastRawTop)
                || !Mathf.Approximately(rawBottom, _lastRawBottom)
                || !Mathf.Approximately(rawScreenH, _lastRawScreenH);
            _lastSource = source;
            _lastRawTop = rawTop;
            _lastRawBottom = rawBottom;
            _lastRawScreenH = rawScreenH;

            float topDesign = 0f, bottomDesign = 0f;
            float panelHeight = _root.layout.height;
            if (!(panelHeight > 0f)) panelHeight = _root.resolvedStyle.height;
            // 按面板高度比例换算：不依赖 PanelSettings 的缩放模式与设备像素比，
            // 保证真机上的视觉留白占比与系统安全区一致。
            if (hasSource && panelHeight > 0f && rawScreenH > 0f)
            {
                topDesign = rawTop * panelHeight / rawScreenH;
                bottomDesign = rawBottom * panelHeight / rawScreenH;
            }
            topDesign += fallbackInsets.x;
            bottomDesign += fallbackInsets.y;

            if (logOnce && (!_logged || sourceChanged))
            {
                _logged = true;
                Debug.Log($"[SafeArea] source={source} screenH={rawScreenH:F0} panelH={panelHeight:F0} " +
                          $"raw(top={rawTop:F1}, bottom={rawBottom:F1}) " +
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

        /// <summary>UIDocument 的根元素可能在 Awake 阶段尚未克隆完成，这里按需重试并只挂一次布局回调。</summary>
        bool AcquireRoot()
        {
            if (_root != null) return true;
            var document = GetComponent<UIDocument>();
            if (document == null) document = GetComponentInParent<UIDocument>();
            _root = document != null ? document.rootVisualElement : null;
            if (_root == null) return false;
            if (!_rootHooked)
            {
                _root.RegisterCallback<GeometryChangedEvent>(OnRootGeometryChanged);
                _rootHooked = true;
            }
            return true;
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
