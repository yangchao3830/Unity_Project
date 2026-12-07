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
        Label _cultLabel;
        Label _stoneLabel;

        TapCritVfxTuning.Resolved _resolved = new TapCritVfxTuning.Resolved();
        TapCritVfxTuning _fallback;
        bool _initialized;
        float _warmupElapsed;

        Vector2 _lastTapPanelPos;
        bool _hasTapPos;
        float _lastRippleTime = -99f;

        // ---- 震屏状态 ----
        float _shakeLeft, _shakeElapsed, _shakeSeed;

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
            public Label label;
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
            EnsurePools();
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
            if (!_resolved.tapEnabled && !_resolved.critEnabled) ClearAll();
            if (_initialized) EnsurePools();
        }

        /// <summary>当前生效的快照（自检/面板展示用，勿改）。</summary>
        public TapCritVfxTuning.Resolved ResolvedForInspection => _resolved;

        /// <summary>绑定点击区与飘字标签（controller 在 QueryElements 里调用一次）。</summary>
        public void Bind(Button tapButton, Label cultLabel, Label stoneLabel)
        {
            UnbindTap();
            _tapButton = tapButton;
            _cultLabel = cultLabel;
            _stoneLabel = stoneLabel;
            if (_tapButton != null)
                _tapButton.RegisterCallback<PointerDownEvent>(OnTapPointerDown, TrickleDown.TrickleDown);
        }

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
        /// </summary>
        public void PlayTap(bool cultCrit, bool stoneCrit)
        {
            if (!_initialized && !TryInitialize()) return;
            if (!_resolved.tapEnabled && !_resolved.critEnabled) return;

            float now = Time.unscaledTime;
            Vector2 tapPanel = _hasTapPos
                ? _lastTapPanelPos
                : (_tapButton != null ? (Vector2)_tapButton.worldBound.center : (Vector2)_layer.worldBound.center);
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

            if (_resolved.labelPopEnabled)
            {
                if (cultCrit) PlayLabelPop(_cultLabel, _resolved.labelPopScale, _resolved.labelPopSeconds);
                if (stoneCrit) PlayLabelPop(_stoneLabel, _resolved.labelPopScale, _resolved.labelPopSeconds);
            }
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

        void PlayLabelPop(Label label, float peak, float seconds)
        {
            if (label == null) return;
            LabelPop slot = null;
            for (int i = 0; i < _pops.Count; i++)
                if (_pops[i].label == label && _pops[i].alive) { slot = _pops[i]; break; }
            if (slot == null)
            {
                for (int i = 0; i < _pops.Count; i++)
                    if (!_pops[i].alive) { slot = _pops[i]; break; }
            }
            if (slot == null) return;

            bool wasAlive = slot.alive;
            slot.label = label;
            slot.alive = true;
            slot.t = 0f;
            slot.duration = Mathf.Max(0.05f, seconds);
            slot.peak = peak;
            if (!wasAlive) _alivePops++;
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
            for (int i = 0; i < _pops.Count; i++)
            {
                var m = _pops[i];
                if (!m.alive) continue;

                float k = Mathf.Clamp01(m.t / m.duration);
                // 单峰：0→1→0 的放大包络，结束严格回到 1（不影响布局）
                float sc = 1f + (m.peak - 1f) * Mathf.Sin(k * Mathf.PI);
                if (m.label != null)
                    m.label.style.scale = new Scale(new Vector3(sc, sc, 1f));

                m.t += dt;
                if (m.t >= m.duration)
                {
                    if (m.label != null) m.label.style.scale = new Scale(Vector3.one);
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
                if (m.label != null) m.label.style.scale = new Scale(Vector3.one);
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
