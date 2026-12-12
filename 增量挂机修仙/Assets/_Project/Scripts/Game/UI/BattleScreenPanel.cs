using System;
using System.Collections.Generic;
using Game.Battle;
using Game.Framework.Numbers;
using Game.Framework.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.UI
{
    /// <summary>
    /// Boss 战全屏界面（设计稿 3.3）。
    ///
    /// 重要：界面只是"演"——胜负在进入前已经由 BattleSystem 算完（纯计算），
    /// 这里只负责把结果播出来，播放时间与真实战斗时长无关（真实击杀 60 秒不可能真让玩家等）。
    ///
    /// 播放时长 = min(击杀用时, 5 秒)：赢的画面一定要赢，输的画面播到限时结束。
    /// </summary>
    public sealed class BattleScreenPanel : UIPanel
    {
        const float MaxPlaybackSeconds = 5f;
        const float FloatSpawnInterval = 0.35f;
        const float FloatLifetime = 1.1f;

        readonly VisualElement _root;
        readonly VisualElement _hpFill;
        readonly VisualElement _damageLayer;
        readonly VisualElement _portrait;
        readonly Label _bossName;
        readonly Label _hpText;
        readonly Label _timer;
        readonly Label _dps;

        readonly List<FloatingLabel> _floats = new List<FloatingLabel>();

        BattleOutcome _outcome;
        float _elapsed;
        float _playbackDuration;
        float _spawnTimer;
        int _floatIndex;
        bool _playing;

        // 挨打反馈：伤害节拍触发的后仰抖动（幅度随时间衰减归零）
        const float HitShakeSeconds = 0.24f;
        float _hitTimer;
        Vector2 _hitKick;

        public BattleScreenPanel(string id, VisualElement root) : base(id)
        {
            _root = root ?? throw new ArgumentNullException(nameof(root));
            _root.style.display = DisplayStyle.None;

            _hpFill = root.Q<VisualElement>("battle-hp-fill");
            _damageLayer = root.Q<VisualElement>("battle-damage-layer");
            _portrait = root.Q<VisualElement>("battle-boss-portrait");
            _bossName = root.Q<Label>("battle-boss-name");
            _hpText = root.Q<Label>("battle-hp-text");
            _timer = root.Q<Label>("battle-timer");
            _dps = root.Q<Label>("battle-dps");

            var boost = root.Q<Button>("battle-boost");
            if (boost != null) boost.clicked += OnBoostClicked;

            var exit = root.Q<Button>("battle-exit");
            if (exit != null) exit.clicked += () => CancelRequested?.Invoke();
        }

        /// <summary>播放结束（无论胜负）。</summary>
        public event Action Finished;

        /// <summary>玩家主动退出（设计稿：不惩罚，Boss 重置）。</summary>
        public event Action CancelRequested;

        /// <summary>开始播放一场已结算的战斗。</summary>
        public void Begin(BattleOutcome outcome)
        {
            _outcome = outcome;
            _elapsed = 0f;
            _spawnTimer = 0f;
            _hitTimer = 0f;
            if (_portrait != null) _portrait.transform.position = Vector3.zero;

            double killTime = double.IsInfinity(outcome.TimeToKill) ? outcome.TimeLimit : outcome.TimeToKill;
            _playbackDuration = (float)Math.Max(1.0, Math.Min(MaxPlaybackSeconds, killTime));

            if (_bossName != null) _bossName.text = outcome.BossName;
            if (_dps != null) _dps.text = "DPS " + NumberFormatter.Format(outcome.PlayerDps, 0) + "/s";
            ApplyPortrait(outcome.BossId);
            if (_hv()) UpdateHud(1f);

            GameAudio.BattleBgm();
            ClearFloats();
            _playing = true;
        }

        bool _hv() => _hpFill != null;

        /// <summary>
        /// Boss 立绘：秘境 boss_secret_01..07 挂 boss-portrait-secret-N 类换底图；
        /// 镇妖塔 tower_N 用一张基础怪图按塔层运行时染色（TowerBossPortrait）；
        /// 其他战斗没有立绘素材，整块隐藏不占位。
        /// </summary>
        void ApplyPortrait(string bossId)
        {
            if (_portrait == null) return;

            if (!string.IsNullOrEmpty(bossId) && bossId.StartsWith("tower_")
                && int.TryParse(bossId.Substring("tower_".Length), out int towerFloor) && towerFloor > 0)
            {
                // 必须先摘掉上一场秘境留下的 boss-portrait-secret-N：USS 里 secret-2..7 定义在
                // .boss-portrait-tower 之后，同优先级会盖住塔图，TowerBossPortrait 也会把它当染色源图
                for (int i = 1; i <= 7; i++)
                    _portrait.EnableInClassList("boss-portrait-secret-" + i, false);

                TowerBossPortrait.Apply(_portrait, towerFloor);
                return;
            }

            TowerBossPortrait.Clear(_portrait);

            int tier = 0;
            if (!string.IsNullOrEmpty(bossId) && bossId.StartsWith("boss_secret_")
                && int.TryParse(bossId.Substring("boss_secret_".Length), out int parsed)
                && parsed >= 1 && parsed <= 7)
            {
                tier = parsed;
            }

            for (int i = 1; i <= 7; i++)
                _portrait.EnableInClassList("boss-portrait-secret-" + i, i == tier);

            _portrait.style.display = tier > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>由主界面每帧调用。</summary>
        public void Tick(float deltaTime)
        {
            if (!_playing || !IsVisible) return;

            _elapsed += deltaTime;
            _spawnTimer += deltaTime;

            // 挨打动画：后仰 + 衰减抖动（节拍 0.35s > 时长 0.24s，不会叠加触发）
            if (_hitTimer > 0f)
            {
                _hitTimer = Mathf.Max(0f, _hitTimer - deltaTime);
                float t = 1f - _hitTimer / HitShakeSeconds;
                float decay = 1f - t;
                float x = _hitKick.x * decay + Mathf.Sin(t * Mathf.PI * 3f) * 5f * decay;
                float y = _hitKick.y * decay;
                if (_portrait != null) _portrait.transform.position = new Vector3(x, y, 0f);
                if (_hitTimer == 0f && _portrait != null) _portrait.transform.position = Vector3.zero;
            }

            float progress = Mathf.Clamp01(_elapsed / _playbackDuration);

            // 胜利：血量平稳掉到 0；失败：掉到限时点就停住（还差一截）
            float hpRemaining = _outcome.Victory ? 1f - progress : 1f - progress * 0.6f;

            UpdateHud(hpRemaining);
            UpdateFloats(deltaTime);

            if (_spawnTimer >= FloatSpawnInterval)
            {
                _spawnTimer = 0f;
                SpawnDamageFloat();
            }

            if (progress >= 1f)
            {
                _playing = false;
                // 战败演出结束 = 玩家被 Boss 磨死，播失败落音（胜利走正常结算，由结算弹窗播胜利音）
                if (!_outcome.Victory) GameAudio.PlaySfx(SfxId.BattleDefeat);
                Finished?.Invoke();
            }
        }

        protected override void OnOpen() => _root.style.display = DisplayStyle.Flex;

        protected override void OnClose()
        {
            _root.style.display = DisplayStyle.None;
            _playing = false;
            _hitTimer = 0f;
            if (_portrait != null) _portrait.transform.position = Vector3.zero;
            ClearFloats();
            // 战斗界面关闭即离开秘境/镇妖塔战斗，切回洞府 BGM
            GameAudio.MainBgm();
        }

        void UpdateHud(float hpRemaining)
        {
            if (_hpFill != null) _hpFill.style.width = Length.Percent(hpRemaining * 100f);

            if (_hpText != null)
            {
                BigNumber current = _outcome.BossHp * hpRemaining;
                _hpText.text = NumberFormatter.Format(current, 0) + " / " + NumberFormatter.Format(_outcome.BossHp, 0);
            }

            if (_timer != null)
            {
                double remaining = Math.Max(0, _outcome.TimeLimit * (1.0 - _elapsed / _playbackDuration));
                _timer.text = $"{remaining:F0}s / {_outcome.TimeLimit:F0}s";
            }
        }

        void SpawnDamageFloat()
        {
            if (_damageLayer == null || _outcome.PlayerDps.IsZero) return;

            TriggerHitReaction();

            // 演出节拍音：每击播挥砍声，隔击叠怪物闷哼，避免双层全叠糊在一起
            GameAudio.Attack();
            if (_floatIndex % 2 == 0) GameAudio.MonsterHurt();

            // 分三列错开，避免数字叠在一起看不清
            int lane = _floatIndex % 3;
            _floatIndex++;

            var label = new Label("-" + NumberFormatter.Format(_outcome.PlayerDps, 0));
            label.AddToClassList("damage-float");
            label.style.left = Length.Percent(16f + lane * 24f);
            label.style.top = Length.Percent(UnityEngine.Random.Range(10f, 30f));

            _damageLayer.Add(label);
            _floats.Add(new FloatingLabel { Label = label, Life = FloatLifetime });
        }

        void UpdateFloats(float deltaTime)
        {
            for (int i = _floats.Count - 1; i >= 0; i--)
            {
                FloatingLabel floating = _floats[i];
                floating.Life -= deltaTime;

                if (floating.Label != null)
                {
                    // 简易上浮：靠 top 百分比递减模拟
                    float top = floating.Label.style.top.value.value;
                    floating.Label.style.top = Length.Percent(Mathf.Max(5f, top - deltaTime * 18f));
                    floating.Label.style.opacity = Mathf.Clamp01(floating.Life / FloatLifetime);
                }

                if (floating.Life <= 0f)
                {
                    floating.Label?.RemoveFromHierarchy();
                    _floats.RemoveAt(i);
                }
            }
        }

        void ClearFloats()
        {
            for (int i = 0; i < _floats.Count; i++) _floats[i].Label?.RemoveFromHierarchy();
            _floats.Clear();

            // 只清飘字等动态子元素，保留 UXML 里的常驻子元素（battle-boss-portrait 立绘），
            // 否则每次 Begin/OnClose 会把立绘一起 Clear 掉
            if (_damageLayer != null)
            {
                for (int i = _damageLayer.childCount - 1; i >= 0; i--)
                {
                    var child = _damageLayer[i];
                    if (child != null && child.name != "battle-boss-portrait")
                        child.RemoveFromHierarchy();
                }
            }
        }

        /// <summary>挨打反馈：立绘后仰抖动，随伤害节拍触发（纯 transform，无动画资产）。</summary>
        void TriggerHitReaction()
        {
            if (_portrait == null) return;
            _hitTimer = HitShakeSeconds;
            _hitKick = new Vector2(
                UnityEngine.Random.Range(6f, 12f) * (UnityEngine.Random.value < 0.5f ? -1f : 1f),
                UnityEngine.Random.Range(2f, 5f));
        }

        void OnBoostClicked()
        {
            // 催动法宝的加成逻辑属于 G7/法宝系统；当前只做视觉反馈，不改变已算好的结果
            if (_bossName != null) _bossName.text = _outcome.BossName + "（法宝催动！）";
        }

        struct FloatingLabel
        {
            public Label Label;
            public float Life;
        }
    }
}
