using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.UI
{
    /// <summary>
    /// 屏幕点击 / 暴击特效（主界面专用，UI Toolkit 元素池，零 GC 循环）。
    /// 普通点击 → 点击位置一圈淡金涟漪 + 少量小光点；
    /// 暴击 → 点击处涟漪升级为金色粗环，并在人物中心叠加金色冲击环 + 光晕 + 径向火花 + 轻震屏 + 飘字放大弹出；
    /// 灵石暴击用蓝环叠加，双暴同时出现金蓝双环。
    /// 层级：插在 #app-scrim 之后、#screen 之前——特效盖住人物与背景，但不遮挡飘字与底部面板。
    /// 参数走 TapCritVfxTuning 档案（Apply 幂等）；档案缺失时用代码默认值兜底（= 交付定档）。
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    [DisallowMultipleComponent]
    public sealed class TapCritVfx : MonoBehaviour
    {
        [Tooltip("参数档案；空 = 用代码内默认值（交付定档）")]
        [SerializeField] TapCritVfxTuning tuning;

        [Tooltip("启动后延迟多少秒再预建元素池（首次点击会立即补建，降低启动耗时）")]
        [SerializeField] float warmupDelay = 0.5f;

        const string LayerName = "tap-crit-vfx";
        const string FigureName = "meditation-figure";

        UIDocument _doc;
        VisualElement _root;
        VisualElement _layer;
        VisualElement _shakeRoot;
        VisualElement _figure;
        Button _tapButton;
        VisualElement _cultGroup;
        VisualElement _stoneGroup;

        TapCritVfxTuning.Resolved _resolved = new TapCritVfxTuning.Resolved();
        TapCritVfxTuning _fallback;
        bool _initialized;
        float _warmupElapsed;

        Vector2 _lastTapPanelPos;
        bool _hasTapPos;
        float _lastRippleTime = -99f;

        // ---- 震屏状态 ----
        float _shakeLeft, _shakeElapsed, _shakeSeed;
        // 设置页「暴击震屏」总闸：与档案作者开关叠加，运行时不写回 ScriptableObject。
        bool _shakeEnabledBySettings = true;
        bool _shakeEnabledByProfile = true;

        // ---- 元素池 ----
        readonly List<RingFx> _rings = new List<RingFx>();
        readonly List<GlowFx> _glows = new List<GlowFx>();
        readonly List<SparkFx> _sparks = new List<SparkFx>();
        readonly List<LabelPop> _pops = new List<LabelPop>();
        int _aliveRings, _aliveGlows, _aliveSparks, _alivePops;

        class RingFx
        {
            public VisualElement el;
            public bool alive;
            public float t, duration, peak;
        }

        class GlowFx
        {
            public VisualElement el;
            public bool alive;
            public float t, duration, peak;
        }

        class SparkFx
        {
            public VisualElement el;
            public bool alive;
            public float t, duration, peak, size;
            public Vector2 from, dir;
            public float dist;
        }

        class LabelPop
        {
            public VisualElement el;
            public bool alive;
            public float t, duration, peak;
        }

        // ---------------- 初始化（幂等，root 可用前每帧重试） ----------------

        bool TryInitialize()
        {
            if (_doc == null) _doc = GetComponent<UIDocument>();
            if (_doc == null) return false;
            _root = _doc.rootVisualElement;
            if (_root == null) return false;

            // 震屏作用在 app-root：整个界面一起抖，特效层是它的子元素所以同步移动。
            _shakeRoot = _root.Q("app-root") ?? _root;
            var screen = _root.Q("screen");
            _figure = _root.Q(FigureName);

            _layer = _shakeRoot.Q(LayerName);
            if (_layer == null)
            {
                _layer = new VisualElement { name = LayerName, pickingMode = PickingMode.Ignore };
                _layer.AddToClassList("tap-crit-layer");
                int index = screen != null ? _shakeRoot.IndexOf(screen) : -1;
                if (index >= 0) _shakeRoot.Insert(index, _layer);
                else _shakeRoot.Add(_layer);
            }

            if (_fallback == null) _fallback = ScriptableObject.CreateInstance<TapCritVfxTuning>();
            (tuning != null ? tuning : _fallback).Resolve(_resolved);
            _shakeEnabledByProfile = _resolved.shakeEnabled;
            _resolved.shakeEnabled = _shakeEnabledByProfile && _shakeEnabledBySettings;
            EnsurePools();
            ApplyLabelTypography();
            _initialized = true;
            return true;
        }

        void Update()
        {
            if (!_initialized)
            {
                _warmupElapsed += Time.unscaledDeltaTime;
                if (_warmupElapsed < warmupDelay) return;
                if (!TryInitialize()) return;
            }

            if (_aliveRings == 0 && _aliveGlows == 0 && _aliveSparks == 0 &&
                _alivePops == 0 && _shakeLeft <= 0f)
                return;

            float dt = Time.unscaledDeltaTime;
            TickRings(dt);
            TickGlows(dt);
            TickSparks(dt);
            TickPops(dt);
            TickShake(dt);
        }

        // ---------------- 参数应用（面板/预设/恢复出厂统一走这里，幂等） ----------------

        /// <summary>应用参数档案；profile 为空时回退到代码默认（交付定档）。改档案后调用即可即时生效。</summary>
        public void Apply(TapCritVfxTuning profile)
        {
            tuning = profile;
            if (_fallback == null) _fallback = ScriptableObject.CreateInstance<TapCritVfxTuning>();
            (profile != null ? profile : _fallback).Resolve(_resolved);
            _shakeEnabledByProfile = _resolved.shakeEnabled;
            _resolved.shakeEnabled = _shakeEnabledByProfile && _shakeEnabledBySettings;
            if (!_shakeEnabledBySettings && _shakeRoot != null) _shakeRoot.style.translate = Translate.None();
            if (!_resolved.tapEnabled && !_resolved.critEnabled) ClearAll();
            ApplyLabelTypography();
            if (_initialized) EnsurePools();
        }

        /// <summary>设置页「暴击震屏」开关：关闭时立刻撤销位移，避免残留偏移；档案开关仍然保留。</summary>
        public void SetShakeEnabled(bool on)
        {
            _shakeEnabledBySettings = on;
            _resolved.shakeEnabled = _shakeEnabledByProfile && on;
            if (!on && _shakeRoot != null)
            {
                _shakeLeft = 0f;
                _shakeRoot.style.translate = Translate.None();
            }
        }

        /// <summary>当前生效的快照（自检/面板展示用，勿改）。</summary>
        public TapCritVfxTuning.Resolved ResolvedForInspection => _resolved;

        /// <summary>绑定点击区与飘字组（controller 在 QueryElements 里调用一次）。组 = 数值 + 单位的容器，整体缩放才不散架。</summary>
        public void Bind(Button tapButton, VisualElement cultGroup, VisualElement stoneGroup)
        {
            UnbindTap();
            _tapButton = tapButton;
            _cultGroup = cultGroup;
            _stoneGroup = stoneGroup;
            ApplyLabelTypography();
            if (_tapButton != null)
                _tapButton.RegisterCallback<PointerDownEvent>(OnTapPointerDown, TrickleDown.TrickleDown);
        }

        /// <summary>飘字驻留时长（秒）：controller 用它决定何时隐藏，避免两处各写一个 0.9 而不同步。</summary>
        public float LabelHoldSeconds => _initialized && _resolved.labelHoldSeconds > 0f ? _resolved.labelHoldSeconds : 0.9f;

        /// <summary>粒子汇聚点相对飘字中心的抬升距离（像素）：随字号推导，字号调大后金蓝尘才不会穿进字形。</summary>
        public float LabelAnchorOffsetPx => _initialized && _resolved.labelAnchorOffset > 0f ? _resolved.labelAnchorOffset : 50f;

        void UnbindTap()
        {
            if (_tapButton != null)
                _tapButton.UnregisterCallback<PointerDownEvent>(OnTapPointerDown, TrickleDown.TrickleDown);
            _tapButton = null;
        }

        void OnTapPointerDown(PointerDownEvent evt)
        {
            // evt.position 是 panel 坐标；用 panel 坐标记录，播放时再换算到特效层局部坐标。
            _lastTapPanelPos = new Vector2(evt.position.x, evt.position.y);
            _hasTapPos = true;
        }

        // ---------------- 播放入口（controller 调用） ----------------

        /// <summary>
        /// 点击打坐完成后调用。cultCrit / stoneCrit 来自 GameSession（UI 不掷骰，只表现）。
        /// 普通点击只在点击位置出小涟漪；任意暴击都会在人物中心爆发并震屏。
        /// panelPos：涟漪落点（panel 坐标）。手点传 null = 用最近一次真实点击位置；
        /// 自动打坐传打坐点击区中心，避免沿用手点留下的陈旧位置。
        /// </summary>
        public void PlayTap(bool cultCrit, bool stoneCrit, Vector2? panelPos = null)
        {
            if (!_initialized && !TryInitialize()) return;
            if (!_resolved.tapEnabled && !_resolved.critEnabled) return;

            float now = Time.unscaledTime;
            Vector2 tapPanel = panelPos.HasValue
                ? panelPos.Value
                : (_hasTapPos
                    ? _lastTapPanelPos
                    : (_tapButton != null ? (Vector2)_tapButton.worldBound.center : (Vector2)_layer.worldBound.center));
            Vector2 tapLocal = ToLayer(tapPanel);
            bool anyCrit = cultCrit || stoneCrit;

            if (_resolved.tapEnabled)
            {
                if (anyCrit)
                {
                    // 暴击时点击处也升级：金色粗环 + 少量火花（不受节流，保证暴击反馈完整）
                    PlayRing(tapLocal, _resolved.tapRadius * 1.35f, _resolved.tapWidth * 2.5f,
                        _resolved.critColor, _resolved.tapSeconds * 0.9f, _resolved.tapBrightness * 1.2f);
                    PlaySparks(tapLocal, Mathf.Max(2, _resolved.tapSparkCount),
                        _resolved.critSparkSize * 0.55f, _resolved.tapSeconds * 0.9f,
                        _resolved.tapRadius * 1.2f, _resolved.critColor);
                }
                else if (now - _lastRippleTime >= _resolved.minInterval)
                {
                    // 普通点击：一圈淡金细环 + 两三点微光，克制、不抢暴击的戏
                    _lastRippleTime = now;
                    PlayRing(tapLocal, _resolved.tapRadius, _resolved.tapWidth,
                        _resolved.tapColor, _resolved.tapSeconds, _resolved.tapBrightness);
                    PlaySparks(tapLocal, _resolved.tapSparkCount,
                        _resolved.critSparkSize * 0.45f, _resolved.tapSeconds * 0.8f,
                        _resolved.tapRadius * 0.9f, _resolved.tapColor);
                }
            }

            if (!anyCrit || !_resolved.critEnabled) return;

            Vector2 centerPanel = _figure != null ? (Vector2)_figure.worldBound.center : (Vector2)_layer.worldBound.center;
            Vector2 center = ToLayer(centerPanel);

            if (cultCrit)
            {
                PlayBurst(center, _resolved.critColor, _resolved.critRadius, _resolved.critRingWidth,
                    _resolved.critSeconds, _resolved.critBrightness, _resolved.critSparkCount);
            }

            if (stoneCrit)
            {
                // 双暴：金环 + 蓝环叠加（蓝环略小，层次分明）；单纯灵石暴击时蓝环做主环
                float radius = cultCrit ? _resolved.critRadius * 0.78f : _resolved.critRadius;
                float width = cultCrit ? _resolved.critRingWidth * 0.8f : _resolved.critRingWidth;
                PlayBurst(center, _resolved.stoneCritColor, radius, width,
                    _resolved.critSeconds * 0.85f, _resolved.critBrightness, cultCrit ? 0 : _resolved.critSparkCount);
            }

            KickShake();

            if (_resolved.labelEnabled)
            {
                // 每次点击都回弹；暴击只是把峰值换大，区别从「有没有动画」变成「动画有多大」
                // 灵石无产出时 controller 已把整组藏起来，这里按可见性跳过，避免空组抢动画槽
                if (IsShown(_cultGroup))
                    PlayLabelFx(_cultGroup, cultCrit ? _resolved.labelPopScale : _resolved.labelEnterScale);
                if (IsShown(_stoneGroup))
                    PlayLabelFx(_stoneGroup, stoneCrit ? _resolved.labelPopScale : _resolved.labelEnterScale);
            }
        }

        static bool IsShown(VisualElement el)
        {
            // 用内联样式判断，不用 resolvedStyle：controller 刚写的 visibility 要等样式解析才反映到 resolvedStyle，
            // 首次点击时读 resolvedStyle 会拿到旧的 Hidden 而漏掉动画。
            return el != null && el.style.visibility.value != Visibility.Hidden;
        }

        void PlayBurst(Vector2 center, Color color, float radius, float width, float seconds, float brightness, int sparkCount)
        {
            PlayRing(center, radius, width, color, seconds, brightness);
            if (_resolved.critGlowRadius > 0f)
                PlayGlow(center, _resolved.critGlowRadius, _resolved.critGlowSeconds, color, brightness);
            PlaySparks(center, sparkCount, _resolved.critSparkSize, _resolved.critSparkSeconds,
                _resolved.critSparkDistance, color);
        }

        Vector2 ToLayer(Vector2 panelPos)
        {
            return panelPos - (Vector2)_layer.worldBound.position;
        }

        // ---------------- 池管理 ----------------

        void EnsurePools()
        {
            int want = _resolved.poolRings;
            while (_rings.Count < want) _rings.Add(new RingFx { el = NewFxElement("tap-crit-ring") });
            want = _resolved.poolGlows;
            while (_glows.Count < want) _glows.Add(new GlowFx { el = NewFxElement("tap-crit-glow") });
            want = _resolved.poolSparks;
            while (_sparks.Count < want) _sparks.Add(new SparkFx { el = NewFxElement("tap-crit-spark") });
            while (_pops.Count < 2) _pops.Add(new LabelPop());
        }

        VisualElement NewFxElement(string className)
        {
            var el = new VisualElement { pickingMode = PickingMode.Ignore };
            el.AddToClassList(className);
            el.style.display = DisplayStyle.None;
            _layer.Add(el);
            return el;
        }

        RingFx ClaimRing()
        {
            for (int i = 0; i < _rings.Count; i++)
                if (!_rings[i].alive) return _rings[i];
            return null;
        }

        GlowFx ClaimGlow()
        {
            for (int i = 0; i < _glows.Count; i++)
                if (!_glows[i].alive) return _glows[i];
            return null;
        }

        SparkFx ClaimSpark()
        {
            for (int i = 0; i < _sparks.Count; i++)
                if (!_sparks[i].alive) return _sparks[i];
            return null;
        }

        // ---------------- 播放实现 ----------------

        void PlayRing(Vector2 center, float radius, float width, Color color, float seconds, float brightness)
        {
            if (radius <= 0f) return;
            var m = ClaimRing();
            if (m == null) return; // 池满：连点过密时丢弃，不抢占正在播的环

            m.alive = true;
            m.t = 0f;
            m.duration = Mathf.Max(0.05f, seconds);
            m.peak = brightness;
            _aliveRings++;

            var s = m.el.style;
            float d = radius * 2f;
            s.width = d;
            s.height = d;
            s.left = center.x - radius;
            s.top = center.y - radius;
            s.borderTopLeftRadius = radius;
            s.borderTopRightRadius = radius;
            s.borderBottomLeftRadius = radius;
            s.borderBottomRightRadius = radius;
            s.borderTopWidth = width;
            s.borderRightWidth = width;
            s.borderBottomWidth = width;
            s.borderLeftWidth = width;
            s.borderTopColor = color;
            s.borderRightColor = color;
            s.borderBottomColor = color;
            s.borderLeftColor = color;
            s.scale = new Scale(new Vector3(0.15f, 0.15f, 1f));
            s.opacity = 0f;
            s.display = DisplayStyle.Flex;
        }

        void PlayGlow(Vector2 center, float radius, float seconds, Color color, float brightness)
        {
            if (radius <= 0f) return;
            var m = ClaimGlow();
            if (m == null) return;

            m.alive = true;
            m.t = 0f;
            m.duration = Mathf.Max(0.05f, seconds);
            m.peak = brightness;
            _aliveGlows++;

            var s = m.el.style;
            float d = radius * 2f;
            s.width = d;
            s.height = d;
            s.left = center.x - radius;
            s.top = center.y - radius;
            s.unityBackgroundImageTintColor = color;
            s.scale = new Scale(new Vector3(0.5f, 0.5f, 1f));
            s.opacity = 0f;
            s.display = DisplayStyle.Flex;
        }

        void PlaySparks(Vector2 center, int count, float size, float seconds, float distance, Color color)
        {
            if (count <= 0 || distance <= 0f) return;
            float baseAngle = Random.value * Mathf.PI * 2f;
            for (int i = 0; i < count; i++)
            {
                var m = ClaimSpark();
                if (m == null) return;

                float angle = baseAngle + (Mathf.PI * 2f) * i / count + Random.Range(-0.22f, 0.22f);
                m.alive = true;
                m.t = 0f;
                m.duration = Mathf.Max(0.08f, seconds * Random.Range(0.8f, 1.2f));
                m.peak = 0.95f;
                m.size = size * Random.Range(0.7f, 1.25f);
                m.from = center;
                m.dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                m.dist = distance * Random.Range(0.65f, 1.1f);
                _aliveSparks++;

                var s = m.el.style;
                s.width = m.size;
                s.height = m.size;
                s.unityBackgroundImageTintColor = color;
                s.left = center.x - m.size * 0.5f;
                s.top = center.y - m.size * 0.5f;
                s.scale = new Scale(Vector3.one);
                s.opacity = 0f;
                s.display = DisplayStyle.Flex;
            }
        }

        /// <summary>
        /// 飘字字号由档案驱动（面板滑条即时生效），USS 只保留默认值。
        /// 只写字号与描边宽度，不动文本：连点高频时改文本会触发重排。
        /// </summary>
        void ApplyLabelTypography()
        {
            ApplyGroupTypography(_cultGroup);
            ApplyGroupTypography(_stoneGroup);
        }

        void ApplyGroupTypography(VisualElement group)
        {
            if (group == null) return;
            float size = _resolved.labelFontSize > 0f ? _resolved.labelFontSize : 56f;
            float unitSize = _resolved.labelUnitFontSize > 0f ? _resolved.labelUnitFontSize : size * 0.43f;

            var value = group.Q<Label>(className: "tap-value");
            if (value != null)
            {
                value.style.fontSize = size;
                value.style.unityTextOutlineWidth = Mathf.Max(2f, size * 0.055f);
            }
            var unit = group.Q<Label>(className: "tap-unit");
            if (unit != null) unit.style.fontSize = unitSize;
        }

        void PlayLabelFx(VisualElement el, float peak)
        {
            if (el == null || _resolved.labelHoldSeconds <= 0f) return;

            LabelPop slot = null;
            for (int i = 0; i < _pops.Count; i++)
                if (_pops[i].el == el && _pops[i].alive) { slot = _pops[i]; break; }
            if (slot == null)
            {
                for (int i = 0; i < _pops.Count; i++)
                    if (!_pops[i].alive) { slot = _pops[i]; break; }
            }
            if (slot == null) return;

            bool wasAlive = slot.alive;
            slot.el = el;
            slot.alive = true;
            slot.t = 0f;
            slot.duration = _resolved.labelHoldSeconds;
            slot.peak = peak;
            if (!wasAlive) _alivePops++;

            // 起播归位：连点时从头再来，不被上一轮的半透明/位移残值拖住
            var s = el.style;
            s.scale = new Scale(new Vector3(0.82f, 0.82f, 1f));
            s.translate = new Translate(0f, _resolved.labelRisePx * 0.6f);
            s.opacity = 1f;
        }

        void KickShake()
        {
            if (!_resolved.shakeEnabled || _shakeRoot == null) return;
            _shakeLeft = _resolved.shakeSeconds;
            _shakeElapsed = 0f;
            _shakeSeed = Random.value * 10f;
        }

        // ---------------- 每帧驱动 ----------------

        void TickRings(float dt)
        {
            float ease = _resolved.ringEase;
            for (int i = 0; i < _rings.Count; i++)
            {
                var m = _rings[i];
                if (!m.alive) continue;

                float k = Mathf.Clamp01(m.t / m.duration);
                float p = 1f - Mathf.Pow(1f - k, ease);
                float sc = Mathf.Lerp(0.15f, 1f, p);
                m.el.style.scale = new Scale(new Vector3(sc, sc, 1f));
                m.el.style.opacity = m.peak * Mathf.Pow(1f - k, 1.6f);

                m.t += dt;
                if (m.t >= m.duration) RecycleRing(m);
            }
        }

        void TickGlows(float dt)
        {
            for (int i = 0; i < _glows.Count; i++)
            {
                var m = _glows[i];
                if (!m.alive) continue;

                float k = Mathf.Clamp01(m.t / m.duration);
                float p = 1f - Mathf.Pow(1f - k, 2f);
                float sc = Mathf.Lerp(0.5f, 1.15f, p);
                m.el.style.scale = new Scale(new Vector3(sc, sc, 1f));
                m.el.style.opacity = m.peak * Mathf.Pow(1f - k, 1.8f);

                m.t += dt;
                if (m.t >= m.duration) RecycleGlow(m);
            }
        }

        void TickSparks(float dt)
        {
            float ease = _resolved.sparkEase;
            for (int i = 0; i < _sparks.Count; i++)
            {
                var m = _sparks[i];
                if (!m.alive) continue;

                float k = Mathf.Clamp01(m.t / m.duration);
                float p = 1f - Mathf.Pow(1f - k, ease);
                float x = m.from.x + m.dir.x * m.dist * p;
                float y = m.from.y + m.dir.y * m.dist * p;
                float sc = Mathf.Lerp(1f, 0.35f, p);
                var s = m.el.style;
                s.left = x - m.size * 0.5f;
                s.top = y - m.size * 0.5f;
                s.scale = new Scale(new Vector3(sc, sc, 1f));
                s.opacity = m.peak * Mathf.Pow(1f - k, 1.3f);

                m.t += dt;
                if (m.t >= m.duration) RecycleSpark(m);
            }
        }

        void TickPops(float dt)
        {
            float enter = Mathf.Max(0.01f, _resolved.labelEnterSeconds);
            float rise = _resolved.labelRisePx;
            float hold = _resolved.labelHoldSeconds > 0f ? _resolved.labelHoldSeconds : 0.9f;
            float fade = Mathf.Min(_resolved.labelFadeSeconds, hold * 0.8f);

            for (int i = 0; i < _pops.Count; i++)
            {
                var m = _pops[i];
                if (!m.alive) continue;

                float total = m.duration > 0f ? m.duration : hold;
                float fadeStart = Mathf.Max(0f, total - fade);

                // 入场：0.82 抬到 1（outCubic），再叠正弦过冲；峰值普通点击小、暴击大
                float ke = Mathf.Clamp01(m.t / enter);
                float pc = 1f - Mathf.Pow(1f - ke, 3f);
                float sc = Mathf.Lerp(0.82f, 1f, pc) + (m.peak - 1f) * Mathf.Sin(ke * Mathf.PI);

                // 上浮：从下方 0.6 倍起点升到目标高度（ease-out），铺满整个驻留时长
                float pt = 1f - Mathf.Pow(1f - Mathf.Clamp01(m.t / total), 2f);
                float ty = Mathf.Lerp(rise * 0.6f, -rise, pt);

                // 淡出只在末段：前段全不透明，数字读得清
                float fo = fade > 0f ? Mathf.Clamp01((m.t - fadeStart) / fade) : 0f;

                if (m.el != null)
                {
                    var s = m.el.style;
                    s.scale = new Scale(new Vector3(sc, sc, 1f));
                    s.translate = new Translate(0f, ty);
                    s.opacity = 1f - fo;
                }

                m.t += dt;
                if (m.t >= total)
                {
                    // 结束时保持透明归零（等 controller 隐藏），下次起播会重新置 1
                    if (m.el != null)
                    {
                        var s = m.el.style;
                        s.scale = new Scale(Vector3.one);
                        s.translate = Translate.None();
                        s.opacity = 0f;
                    }
                    m.alive = false;
                    _alivePops--;
                }
            }
        }

        void TickShake(float dt)
        {
            if (_shakeLeft <= 0f) return;

            _shakeElapsed += dt;
            float k = Mathf.Clamp01(_shakeElapsed / Mathf.Max(0.001f, _resolved.shakeSeconds));
            if (k >= 1f)
            {
                _shakeLeft = 0f;
                if (_shakeRoot != null) _shakeRoot.style.translate = Translate.None();
                return;
            }

            float amp = _resolved.shakeStrength * (1f - k);
            float w = _resolved.shakeFrequency * Mathf.PI * 2f;
            float x = Mathf.Sin(_shakeElapsed * w + _shakeSeed) * amp;
            float y = Mathf.Sin(_shakeElapsed * w * 0.86f + _shakeSeed * 1.7f + 1.1f) * amp * 0.55f;
            _shakeRoot.style.translate = new Translate { x = x, y = y };
        }

        void RecycleRing(RingFx m)
        {
            m.alive = false;
            _aliveRings--;
            m.el.style.display = DisplayStyle.None;
            m.el.style.opacity = 0f;
        }

        void RecycleGlow(GlowFx m)
        {
            m.alive = false;
            _aliveGlows--;
            m.el.style.display = DisplayStyle.None;
            m.el.style.opacity = 0f;
        }

        void RecycleSpark(SparkFx m)
        {
            m.alive = false;
            _aliveSparks--;
            m.el.style.display = DisplayStyle.None;
            m.el.style.opacity = 0f;
        }

        void ClearAll()
        {
            for (int i = 0; i < _rings.Count; i++) if (_rings[i].alive) RecycleRing(_rings[i]);
            for (int i = 0; i < _glows.Count; i++) if (_glows[i].alive) RecycleGlow(_glows[i]);
            for (int i = 0; i < _sparks.Count; i++) if (_sparks[i].alive) RecycleSpark(_sparks[i]);
            for (int i = 0; i < _pops.Count; i++)
            {
                var m = _pops[i];
                if (!m.alive) continue;
                if (m.el != null)
                {
                    m.el.style.scale = new Scale(Vector3.one);
                    m.el.style.translate = Translate.None();
                    m.el.style.opacity = 1f;
                }
                m.alive = false;
            }
            _alivePops = 0;
            _shakeLeft = 0f;
            if (_shakeRoot != null) _shakeRoot.style.translate = Translate.None();
            _lastRippleTime = -99f;
        }

        /// <summary>停用/切场景时清空所有在播特效（不会残留半透明的环与偏移）。</summary>
        public void CancelAll()
        {
            if (_initialized) ClearAll();
        }

        void OnDisable()
        {
            CancelAll();
            UnbindTap();
        }

        void OnDestroy()
        {
            if (_fallback != null) Destroy(_fallback);
        }
    }
}
