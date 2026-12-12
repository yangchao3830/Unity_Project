using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.UI
{
    /// <summary>
    /// 人物周身修为金尘/灵石蓝尘粒子（UI Toolkit 视觉元素池，主界面专用）。
    /// 层级：光环层之后、人物立绘之前 → 粒子在人物身后飘升，永不遮挡人物。
    /// 三态：常态（周身升起飘向头顶上方消散）→ 点击汇聚（密度爆发，金粒先飞向修为飘字、
    /// 蓝粒飞向灵石飘字，到达后不停留直接转段飞向顶部徽章）→ 到达回调 SettleParticleArrived
    /// 由 controller 逐粒释放 pending（数字累计）并脉冲徽章。停手 settleDelay 秒后爆发窗口
    /// 结束：在飞的汇聚粒子立即提前转段飞入，新粒子恢复常态轨迹。
    /// 参数走 MeditationMoteTuning 档案（Apply 幂等）；档案缺失时用字段默认值兜底。
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class MeditationMoteVfx : MonoBehaviour
    {
        [Tooltip("参数档案；空 = 用代码内默认值（交付定档）")]
        [SerializeField] MeditationMoteTuning tuning;

        [Tooltip("启动后延迟多少秒再开始生成粒子（留给首帧初始化，降低启动耗时）")]
        [SerializeField] float startDelay = 1.5f;

        [Tooltip("开启后三层生成速率/寿命由当前大境界档位决定，上面的密度滑条仅作手动覆盖用")]
        [SerializeField] bool realmRateMode = true;

        [Tooltip("境界档位档案；空 = 用代码内默认 8 档")]
        [SerializeField] MeditationMoteRealmTiers realmTiers;

        float _startElapsed;
        int _realmOrder;                    // 0 = 未设置（退回档案密度）
        MeditationMoteRealmTiers _defaultTiers;
        readonly int[] _aliveByLayer = new int[3];
        readonly int[] _quota = new int[3];

        const float CenterX = 540f;      // 设计坐标 1080 宽的中轴（头顶汇聚中心）
        const int LayerGold = 0;         // 金尘（修为）
        const int LayerStone = 2;        // 灵石尘

        UIDocument _doc;
        VisualElement _root;
        VisualElement _container;
        MeditationMoteTuning.Resolved _resolved = new MeditationMoteTuning.Resolved();
        MeditationMoteTuning _fallback;
        readonly List<Mote> _pool = new List<Mote>();
        readonly float[] _spawnTimer = { 0.4f, 0.9f, 1.3f };
        bool _initialized;
        // 设置页「粒子特效」总闸：与档案开关叠加，运行时不写回 ScriptableObject。
        bool _particlesEnabledBySettings = true;
        bool _particlesEnabledByProfile = true;

        // ---- 点击汇聚状态 ----
        Vector2 _goldTarget, _blueTarget;   // 汇聚中转点：修为/灵石飘字上方（面板坐标）
        Vector2 _goldBadge, _blueBadge;     // 顶部徽章中心（面板坐标）
        bool _hasTargets, _hasBadges;
        float _tapWindowLeft;               // >0 = 点击窗口内（爆发 + 汇聚转徽章）
        bool _converging;

        /// <summary>结算粒子到达顶部徽章。remaining = 到达后同层还在飞的结算粒数（controller 据此均分释放 pending）。</summary>
        public event System.Action<int, int> SettleParticleArrived;

        class Mote
        {
            public VisualElement el;
            public bool alive;
            public int layer;
            public float x0, y0, x1, y1;
            public float duration, t;
            public float baseSize, peakAlpha, wobbleAmp, wobblePhase;
            public bool settle;          // 徽章段（到达即回调累计）
            public bool toBadge;         // 汇聚段粒子：到达文字位置后要转段飞徽章
            public float arcAmp;         // 徽章段微弧线幅度（0 = 直线）
        }

        void Update()
        {
            if (!_initialized && !TryInitialize()) return;

            // 启动耗时优化：首帧先让场景/字体/布局完成，延迟数秒再开始创建粒子元素，
            // 避免把 UI 元素构建挤进初始化完成耗时。
            if (_startElapsed < startDelay)
            {
                _startElapsed += Time.unscaledDeltaTime;
                return;
            }

            if (_resolved.enabled)
            {
                float dt = Time.deltaTime;

                // 爆发窗口：倒计时归零 → 停止汇聚，在飞粒子提前转段直飞徽章
                if (_tapWindowLeft > 0f)
                {
                    _tapWindowLeft -= dt;
                    if (_tapWindowLeft <= 0f)
                    {
                        _tapWindowLeft = 0f;
                        EndConvergeWindow();
                    }
                }

                float burst = _converging ? _resolved.tapBurstDensity : 1f;
                for (int layer = 0; layer < 3; layer++)
                {
                    _spawnTimer[layer] -= dt;
                    if (_spawnTimer[layer] <= 0f)
                    {
                        TrySpawn(layer);
                        _spawnTimer[layer] = _resolved.interval[layer] / burst;
                    }
                }
                Tick(dt);
            }
        }

        // ---------------- 初始化（幂等，root 可用前每帧重试） ----------------

        bool TryInitialize()
        {
            if (_doc == null) _doc = GetComponent<UIDocument>();
            if (_doc == null) return false;
            var root = _doc.rootVisualElement;
            if (root == null) return false;

            _root = root;
            _container = root.Q<VisualElement>("meditation-motes");
            if (_container == null)
            {
                // UXML 缺容器时兜底：插到人物层之前（保证在人物身后渲染）
                _container = new VisualElement { name = "meditation-motes", pickingMode = PickingMode.Ignore };
                _container.AddToClassList("meditation-motes");
                var figure = root.Q<VisualElement>("meditation-figure");
                if (figure?.parent != null)
                    figure.parent.Insert(figure.parent.IndexOf(figure), _container);
                else
                {
                    var vfx = root.Q<VisualElement>("meditation-vfx");
                    if (vfx?.parent != null) vfx.parent.Insert(vfx.parent.IndexOf(vfx) + 1, _container);
                    else root.Add(_container);
                }
            }

            _pool.Clear();
            if (_fallback == null) _fallback = ScriptableObject.CreateInstance<MeditationMoteTuning>();
            RefreshResolved();
            EnsurePool(_resolved.maxAlive);
            _initialized = true;
            return true;
        }

        // ---------------- 参数应用（面板/预设/恢复出厂统一走这里，幂等） ----------------

        /// <summary>应用参数档案；profile 为空时回退到代码默认（交付定档）。改档案后调用即可即时上屏。</summary>
        public void Apply(MeditationMoteTuning profile)
        {
            tuning = profile;
            if (_fallback == null) _fallback = ScriptableObject.CreateInstance<MeditationMoteTuning>();
            RefreshResolved();
        }

        /// <summary>设置页「粒子特效」总闸：关闭时立即回收在飞粒子，档案开关仍然保留。</summary>
        public void SetParticlesEnabled(bool on)
        {
            _particlesEnabledBySettings = on;
            _resolved.enabled = _particlesEnabledByProfile && on;
            if (!on)
            {
                ClearAlive();
                _converging = false;
                _tapWindowLeft = 0f;
            }
        }

        /// <summary>当前生效的快照（自检/面板展示用，勿改）。</summary>
        public MeditationMoteTuning.Resolved ResolvedForInspection => _resolved;

        /// <summary>设置当前大境界序号（1 起）；只有变化时才重算快照，供 controller 每帧调用也安全。</summary>
        public void SetRealmOrder(int order)
        {
            if (!realmRateMode) return;
            if (_realmOrder == order) return;
            _realmOrder = Mathf.Clamp(order, 1, MeditationMoteRealmTiers.TierCount);
            RefreshResolved();
        }

        /// <summary>把档案 + 当前境界档位重新解析成运行时快照（单一应用路径）。</summary>
        void RefreshResolved()
        {
            var profile = tuning != null ? tuning : _fallback;
            if (profile == null) return;
            if (realmRateMode && _realmOrder > 0)
            {
                if (_defaultTiers == null) _defaultTiers = ScriptableObject.CreateInstance<MeditationMoteRealmTiers>();
                var tiers = realmTiers != null ? realmTiers : _defaultTiers;
                var tier = tiers.Get(_realmOrder);
                profile.ResolveForRealm(_resolved, tier.goldPerSecond, tier.stonePerSecond,
                    tier.goldPerSecond * tiers.sparkleRatio, tier.lifetimeScale);
            }
            else profile.Resolve(_resolved);

            _particlesEnabledByProfile = _resolved.enabled;
            _resolved.enabled = _particlesEnabledByProfile && _particlesEnabledBySettings;

            if (!_resolved.enabled) { ClearAlive(); _converging = false; _tapWindowLeft = 0f; }
            UpdateQuotas();
            if (_initialized) EnsurePool(_resolved.maxAlive);
        }

        /// <summary>按目标同屏占比分配槽位，避免生成最快的金尘把星尘/蓝尘饿死。</summary>
        void UpdateQuotas()
        {
            // 常态 24 槽：金尘 60% / 星尘 12% / 蓝尘 28%；爆发期按 3 倍池同比放大
            int total = _converging ? _resolved.maxAlive * 3 : _resolved.maxAlive;
            _quota[0] = Mathf.Max(1, Mathf.RoundToInt(total * 0.60f));
            _quota[1] = Mathf.Max(1, Mathf.RoundToInt(total * 0.12f));
            _quota[2] = Mathf.Max(1, Mathf.RoundToInt(total * 0.28f));
        }

        // ---------------- 点击汇聚（controller 调用） ----------------

        /// <summary>点击打坐时调用：记录汇聚中转点（修为/灵石飘字上方），开启/刷新爆发窗口。
        /// 窗口内生成的金/蓝粒子走两段式：文字位置 → 直接转段飞入顶部徽章（到达即累计）。</summary>
        public void NotifyTap(Vector2 goldTarget, Vector2 blueTarget)
        {
            _goldTarget = goldTarget;
            _blueTarget = blueTarget;
            _hasTargets = true;
            _tapWindowLeft = _resolved.settleDelay;
            if (!_converging)
            {
                _converging = true;
                // 点击期爆发密度会让常驻粒子寿命内占满基础池，预留两段式飞行余量
                EnsurePool(_resolved.maxAlive * 2 + 24);
                UpdateQuotas();
            }
        }

        /// <summary>设置顶部徽章位置（转段飞入目标，面板坐标）。Refresh 时更新即可。</summary>
        public void SetBadgeTargets(Vector2 goldBadge, Vector2 blueBadge)
        {
            _goldBadge = goldBadge;
            _blueBadge = blueBadge;
            _hasBadges = true;
        }

        /// <summary>爆发窗口结束：在飞的汇聚粒子立即提前转段直飞徽章（不等待，节奏紧凑）。</summary>
        void EndConvergeWindow()
        {
            _converging = false;
            UpdateQuotas();
            if (!_hasBadges) return;
            for (int i = 0; i < _pool.Count; i++)
            {
                var m = _pool[i];
                if (m.alive && m.toBadge && !m.settle) ConvertToBadge(m);
            }
        }

        /// <summary>汇聚段 → 徽章段：从当前位置直飞对应徽章，到达即回调累计。</summary>
        void ConvertToBadge(Mote m)
        {
            if (!_hasBadges) { m.toBadge = false; return; }
            Vector2 badge = m.layer == LayerGold ? _goldBadge : _blueBadge;
            m.settle = true;
            m.x0 = m.x1; // 汇聚段终点即当前位置
            m.y0 = m.y1;
            m.x1 = badge.x + Random.Range(-14f, 14f);
            m.y1 = badge.y + Random.Range(-10f, 10f);
            m.duration = 0.5f + Random.Range(0f, 0.25f);
            m.t = 0f;
            float dist = Vector2.Distance(new Vector2(m.x0, m.y0), new Vector2(m.x1, m.y1));
            m.baseSize = Mathf.Max(m.baseSize, _resolved.baseSize[m.layer] * 0.8f);
            m.peakAlpha = Mathf.Min(1f, m.peakAlpha * 1.25f);
            // 微弧线：垂直于连线方向的正弦偏移，像被"吸"进徽章
            m.arcAmp = dist * 0.10f;
        }

        void EnsurePool(int minCount)
        {
            while (_pool.Count < minCount)
            {
                var el = new VisualElement();
                el.AddToClassList("meditation-mote");
                el.pickingMode = PickingMode.Ignore;
                el.style.display = DisplayStyle.None;
                _container.Add(el);
                _pool.Add(new Mote { el = el });
            }
        }

        /// <summary>回收爆发期多出来的空闲槽位；在飞的粒子保留，等自然回收后池容量回落。</summary>
        void ShrinkPool(int target)
        {
            for (int i = _pool.Count - 1; i >= target; i--)
            {
                var m = _pool[i];
                if (m.alive) continue;
                m.el.RemoveFromHierarchy();
                _pool.RemoveAt(i);
            }
        }

        // ---------------- 粒子生命周期 ----------------

        Mote ClaimFree()
        {
            for (int i = 0; i < _pool.Count; i++)
                if (!_pool[i].alive) return _pool[i];
            return null;
        }

        void TrySpawn(int layer)
        {
            if (!_resolved.enabled) return;
            if (layer == 1 && !_resolved.sparklesEnabled) return;
            if (layer == 2 && !_resolved.stoneEnabled) return;
            if (_aliveByLayer[layer] >= _quota[layer]) return;
            var r = _resolved;
            Mote m = ClaimFree();
            if (m == null) return;

            m.layer = layer;
            m.alive = true;
            _aliveByLayer[layer]++;
            m.t = 0f;
            m.settle = false;

            // 生成：左右带各 50%，手部高度以上（spawnY 区间）
            bool left = Random.value < 0.5f;
            m.x0 = left ? Random.Range(r.spawnLMin, r.spawnLMax) : Random.Range(r.spawnRMin, r.spawnRMax);
            m.y0 = Random.Range(r.spawnYMin, r.spawnYMax);

            if (_converging && _hasTargets && (layer == LayerGold || layer == LayerStone))
            {
                // 点击汇聚：金粒先飞向修为飘字上方、蓝粒飞向灵石飘字上方（到达后转段飞徽章）
                Vector2 tgt = layer == LayerGold ? _goldTarget : _blueTarget;
                m.x1 = tgt.x + Random.Range(-26f, 26f);
                m.y1 = tgt.y + Random.Range(-16f, 16f);
                m.duration = r.baseDuration[layer] * 0.55f * Random.Range(0.9f, 1.1f);
                m.wobbleAmp = m.baseSize * r.sway * 0.5f;
                m.toBadge = true;
            }
            else
            {
                // 常态：终点头顶上方一段，向中轴按 converge 收拢
                m.x1 = Mathf.Lerp(m.x0, CenterX, r.converge) + Random.Range(-60f, 60f);
                m.y1 = r.headTopY - r.vanishAboveHead + Random.Range(-25f, 25f);
                m.duration = r.baseDuration[layer] * Random.Range(0.85f, 1.15f);
                m.wobbleAmp = m.baseSize * r.sway;
                m.toBadge = false;
            }

            m.baseSize = r.baseSize[layer] * Random.Range(0.8f, 1.25f);
            m.peakAlpha = r.peakAlpha[layer] * Random.Range(0.8f, 1.15f);
            m.wobblePhase = Random.value * Mathf.PI * 2f;

            var el = m.el;
            el.style.width = m.baseSize;
            el.style.height = m.baseSize;
            el.style.unityBackgroundImageTintColor = r.color[layer];
            el.style.display = DisplayStyle.Flex;
        }

        void Tick(float dt)
        {
            var r = _resolved;
            float fadeIn = Mathf.Max(0.001f, r.fadeIn);
            float fadeOut = Mathf.Max(0.001f, r.fadeOut);
            for (int i = 0; i < _pool.Count; i++)
            {
                var m = _pool[i];
                if (!m.alive) continue;
                m.t += dt / m.duration;
                if (m.t >= 1f)
                {
                    if (m.toBadge && !m.settle)
                    {
                        ConvertToBadge(m); // 汇聚段走完：不停留，直接转段飞徽章
                    }
                    else
                    {
                        Recycle(m);
                        continue;
                    }
                }

                float p, x, y, fade, scale;
                if (m.settle)
                {
                    p = 1f - Mathf.Pow(1f - m.t, 2.2f); // 徽章段加速冲向目标
                    x = Mathf.Lerp(m.x0, m.x1, p);
                    y = Mathf.Lerp(m.y0, m.y1, p);
                    if (m.arcAmp > 0f)
                    {
                        float arc = Mathf.Sin(m.t * Mathf.PI) * m.arcAmp * (m.x1 >= m.x0 ? -1f : 1f);
                        float dx = m.x1 - m.x0, dy = m.y1 - m.y0;
                        float len = Mathf.Max(1f, Mathf.Sqrt(dx * dx + dy * dy));
                        x += -dy / len * arc;
                        y += dx / len * arc;
                    }
                    fade = Mathf.Min(1f, m.t / 0.18f) * Mathf.Min(1f, (1f - m.t) / 0.22f);
                    scale = 0.9f + 0.25f * Mathf.Sin(m.t * Mathf.PI);
                }
                else
                {
                    p = 1f - Mathf.Pow(1f - m.t, 1.6f); // 轻微 easeOut，末端减速消散
                    float env = Mathf.Sin(Mathf.Clamp01(p) * Mathf.PI); // 摆动包络：两端归零
                    x = Mathf.Lerp(m.x0, m.x1, p)
                      + Mathf.Sin(m.t * r.wobbleCycles * Mathf.PI * 2f + m.wobblePhase) * m.wobbleAmp * env;
                    y = Mathf.Lerp(m.y0, m.y1, p);
                    fade = Mathf.Min(1f, m.t / fadeIn) * Mathf.Min(1f, (1f - m.t) / fadeOut);
                    scale = 0.55f + 0.45f * Mathf.Sin(m.t * Mathf.PI); // 单峰：出生小 → 中段最亮 → 消散小
                }

                var s = m.el.style;
                s.left = x;
                s.top = y;
                s.opacity = m.peakAlpha * fade;
                s.scale = new Scale(new Vector3(scale, scale, 1f));
            }
            // 爆发窗口结束后逐步回收多余空闲槽位，严格守住常态 24 的预算
            if (!_converging && _pool.Count > _resolved.maxAlive) ShrinkPool(_resolved.maxAlive);
        }

        int CountOtherAliveSettle(int layer, Mote self)
        {
            int n = 0;
            for (int i = 0; i < _pool.Count; i++)
            {
                var m = _pool[i];
                if (m != self && m.alive && m.settle && m.layer == layer) n++;
            }
            return n;
        }

        void Recycle(Mote m)
        {
            bool wasSettle = m.settle;
            int layer = m.layer;
            m.alive = false;
            if (layer >= 0 && layer < 3) _aliveByLayer[layer]--;
            m.settle = false;
            m.toBadge = false;
            m.el.style.display = DisplayStyle.None;
            m.el.style.opacity = 0f;
            if (wasSettle) SettleParticleArrived?.Invoke(layer, CountOtherAliveSettle(layer, m));
        }

        void ClearAlive()
        {
            for (int i = 0; i < _pool.Count; i++)
                if (_pool[i].alive) Recycle(_pool[i]);
        }

        /// <summary>停用即放弃未完成的结算（controller 侧清 pending 立即入账显示）。</summary>
        public void CancelConverge()
        {
            _converging = false;
            _tapWindowLeft = 0f;
            if (_initialized) ClearAlive();
        }

        void OnDisable()
        {
            if (_initialized) ClearAlive();
        }

        void OnDestroy()
        {
            if (_fallback != null) Destroy(_fallback);
            if (_defaultTiers != null) Destroy(_defaultTiers);
        }
    }
}
