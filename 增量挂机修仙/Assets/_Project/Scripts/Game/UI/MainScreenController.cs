using System;
using System.Collections.Generic;
using Game.Battle;
using Game.Core;
using Game.Data;
using Game.Framework.Numbers;
using Game.Framework.Platform;
using Game.Framework.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.UI
{
    /// <summary>
    /// Main screen controller (UI Toolkit, portrait 1080x1920).
    ///
    /// Layout matches the UI hierarchy doc:
    /// (1) realm name (2) cultivation bar (3) spirit stones (4) settings (5) quest / encounter on the left (6) cultivate in the center (7) secret realm / tower on the right (8) six bottom entries.
    /// Every entry opens a panel; implemented systems use UpgradePanel, unimplemented ones use SimplePanel as a placeholder.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class MainScreenController : MonoBehaviour
    {
        [SerializeField] GameBootstrap bootstrap;
        [SerializeField] VisualTreeAsset upgradePanelTemplate;
        [SerializeField] VisualTreeAsset upgradeRowTemplate;
        [SerializeField] VisualTreeAsset placeholderPanelTemplate;
        [SerializeField] VisualTreeAsset dialogPanelTemplate;
        [SerializeField] VisualTreeAsset battleScreenTemplate;
        [SerializeField] VisualTreeAsset ascensionPanelTemplate;
        [SerializeField] VisualTreeAsset actionRowTemplate;
        [SerializeField] VisualTreeAsset tabbedPanelTemplate;

        [Tooltip("设计系统样式表（DesignSystem.uss）。UXML 里已用 project://database 引用，这里是兜底。")]
        [SerializeField] StyleSheet designSystem;

        [Tooltip("UI 统一字体（思源黑体-Regular SDF Dynamic）")]
        [SerializeField] UnityEngine.TextCore.Text.FontAsset uiFont;

        const float RefreshInterval = 0.1f;
        const int Decimals = 2;

        UIDocument _document;
        GameSession _session;
        UIManager _ui;
        VisualElement _overlay;

        Button _realmButton;
        Label _stoneButton;
        Button _settingsButton;
        VisualElement _progressFill;
        Label _progressText;
        Label _cultivationLabel;
        Label _perSecondLabel;
        Label _stoneRateLabel;
        Label _powerLabel;
        Label _tapGainLabel;
        Label _tapStoneLabel;
        VisualElement _tapGainGroup;
        VisualElement _tapStoneGroup;
        float _tapGainShownAt = -99f;

        // Tap feedback -> particle convergence -> top settlement: pending = tap gain already booked but not yet flown into the top number (display-layer delay).
        MeditationMoteVfx _moteVfx;
        TapCritVfx _tapVfx;
        VisualElement _badgeCultivation;
        VisualElement _badgeStone;
        BigNumber _pendingCultivation = BigNumber.Zero;
        BigNumber _pendingStone = BigNumber.Zero;

        // Cultivate hint "+X cultivation" shows briefly after a tap and hides otherwise (keeps a placeholder so the button does not jump).
        // 驻留时长以特效档案为准（面板可调），档案缺失时回落到 0.9s。
        float TapFeedbackHoldSeconds => _tapVfx != null ? _tapVfx.LabelHoldSeconds : 0.9f;
        Label _comboLabel;
        Button _tapButton;
        Button _breakthroughButton;
        Button _adBonusButton;
        VisualElement _adTimerBar;
        Label _adTimerLabel;
        Button _autoButton;
        Button _ascensionNavButton;

        // Red-dot badges (quest claimable / encounter pending / secret realm available / tower available / ascension available).
        Label _dotQuest;
        Label _dotEncounter;
        Label _dotSecret;
        Label _dotTower;
        Label _dotAscension;
        float _badgeTimer;

        // Quest-achieved banner: light toast above the bottom bar, one at a time (further achievements rely on the quest red dot).
        VisualElement _questAchievedLayer;
        Button _questAchievedBanner;
        IVisualElementScheduledItem _questBannerHideTask;
        bool _questBannerVisible;
        const float QuestBannerVisibleSeconds = 2.6f;

        // Tutorial steps: 0 = tap, 1 = secret realm, 2 = cave, 3 = skill loadout, 4 = market,
        // 5 = pills, 6 = artifacts, 7 = realm, 8 = done.
        // Order follows the real economy: cultivation -> first secret run (the first spirit stones) -> invest -> consume.
        const int GuideStepTap = 0;
        const int GuideStepSecret = 1;
        const int GuideStepUpgrade = 2;
        const int GuideStepSkill = 3;
        const int GuideStepMarket = 4;
        const int GuideStepPill = 5;
        const int GuideStepArtifact = 6;
        const int GuideStepRealm = 7;
        const int GuideStepDone = 8;

        /// <summary>引导流程版本：v1 旧版 4 步，v2 六步，v3 当前 8 步（新增功法/坊市）。步号含义已变，老档不能按数字续走。</summary>
        const int GuideFlowVersion = 3;

        /// <summary>旧版 4 步流程的「已完成」步号，仅用于老档迁移判定。</summary>
        const int LegacyGuideDone = 4;

        VisualElement _guideLayer;
        VisualElement _guideRing;
        Label _guideTitle;
        Label _guideText;
        int _guideStep = GuideStepDone;

        /// <summary>Sub-realm tier seen at the previous Refresh (-1 = uninitialized). Qi Refining auto tier-ups are silent; the tier change advances the realm tutorial step.</summary>
        int _lastSeenSubLevel = -1;

        /// <summary>Realm order seen at the previous Refresh (-1 = uninitialized). An order change means a breakthrough happened; plays the breakthrough sound.</summary>
        int _lastSeenRealmOrder = -1;
        Button _navCaveButton;
        Button _navSkillButton;
        Button _navShopButton;
        Button _navSecretButton;
        Button _navPillButton;
        Button _navArtifactButton;
        VisualElement _progressWrap;
        VisualElement _meditationFigure;
        string _figureClass;

        // Bottom pop-up menu (six bottom entries): a persistent overlay panel with pop / switch / retract plus slide-up / slide-down animation.
        static readonly string[] SheetPanelIds = { "skill", "pill", "shop", "cave", "artifact", "ascension" };
        static readonly string[] NavModalPanelIds = { "quest", "encounter", "secret", "tower", "codex", "settings" };
        const float SheetEnterSeconds = 0.24f;
        const float SheetExitSeconds = 0.2f;
        const float SheetOffscreenY = 2200f;
        // 「看广告加成」按钮与设置按钮同一行、左右对称（位置由 layout 实测计算，这里只留文档说明）。
        readonly Dictionary<string, VisualElement> _sheetRoots = new Dictionary<string, VisualElement>();
        VisualElement _bottomBar;
        string _openSheetId;
        string _closingSheetId;
        IVisualElementScheduledItem _sheetCloseSchedule;

        /// <summary>Realm order -> cultivate art class name (highest available tier up to the order; Qi Refining uses the base default art and is not listed here).</summary>
        static readonly (int order, string figureClass)[] FigureByRealm =
        {
            (2, "meditation-figure-zhuji"),
            (3, "meditation-figure-jindan"),
            (4, "meditation-figure-yuanying"),
            (5, "meditation-figure-huashen"),
            (6, "meditation-figure-lianxu"),
            (7, "meditation-figure-heti"),
            (8, "meditation-figure-dacheng"),
        };

        readonly List<UpgradePanel> _upgradablePanels = new List<UpgradePanel>();
        SkillPanel _skillPanel;
        MarketPanel _marketPanel;
        ArtifactPanel _artifactPanel;
        readonly List<ActionListPanel> _actionPanels = new List<ActionListPanel>();
        readonly List<TabbedListPanel> _tabbedPanels = new List<TabbedListPanel>();
        QuestPanel _questPanel;
        DialogPanel _dialog;
        BattleScreenPanel _battle;
        AscensionPanel _ascension;
        BattleOutcome _pendingOutcome;
        bool _hasPendingOutcome;
        // Secret-realm and tribulation battles share the battle screen; different result popups play by type.
        bool _pendingOutcomeIsSecret;
        bool _pendingOutcomeIsTower;
        bool _towerLastFightWasAuto;
        BossRow _pendingSecretBoss;

        /// <summary>Encounter received but not yet shown (queued while a popup is occupied; never overwrite critical ones such as breakthrough confirmation).</summary>
        EncounterRow _queuedEncounter;
        IPlatformService _platform;

        float _refreshTimer;

        // Combo / crit (design 6: combo x12 · Crit!)
        // Crit is decided centrally by GameSession (every 10th tap); the UI only displays it.
        const float ComboWindow = 1.5f;
        int _comboCount;
        float _lastTapTime = -99f;

        void Awake()
        {
            _document = GetComponent<UIDocument>();
            if (bootstrap == null) bootstrap = FindObjectOfType<GameBootstrap>();
            if (GetComponent<MeditationStageFitter>() == null)
                gameObject.AddComponent<MeditationStageFitter>();
            if (GetComponent<SafeAreaFitter>() == null)
                gameObject.AddComponent<SafeAreaFitter>();
        }

        void Start()
        {
            if (bootstrap == null || !bootstrap.IsReady)
            {
                Debug.LogError("[UI] GameBootstrap 未就绪，主界面不初始化");
                return;
            }

            _session = bootstrap.Session;
            UIFonts.Initialize(uiFont);

            // 背景音乐与音效各走一路 AudioSource，按存档中的两个开关分别应用。
            GameAudio.SetBgmEnabled(_session.Save.settings.bgmOn);
            GameAudio.SetSfxEnabled(_session.Save.settings.sfxOn);
            _platform = PlatformFactory.Create();

            VisualElement root = _document.rootVisualElement;
            if (root == null)
            {
                Debug.LogError("[UI] UIDocument 没有 rootVisualElement，检查 visualTreeAsset / PanelSettings");
                return;
            }

            QueryElements(root);

            // 设置页开关在 VFX 组件就绪后统一下发，避免档案默认值盖掉存档选择。
            _tapVfx?.SetShakeEnabled(_session.Save.settings.vibrationOn);
            _moteVfx?.SetParticlesEnabled(_session.Save.settings.particlesOn);

            // UXML already references the stylesheet via project://database paths;
            // add it once more as a fallback (in case a UI file misses it); duplicates are skipped.
            if (designSystem != null && !root.styleSheets.Contains(designSystem))
                root.styleSheets.Add(designSystem);

            _ui = new UIManager(_session.Events);
            CreatePanels();
            // Secondary / battle panels are created at this point; apply safe-area padding again so they get it too.
            GetComponent<SafeAreaFitter>()?.Apply();
            BindNavigation();
            InstallButtonSfx(root);

            if (_session != null)
            {
                _session.Events.Subscribe<EncounterOffered>(OnEncounterOffered);
                _session.Events.Subscribe<QuestAchieved>(OnQuestAchieved);
                // 广告加成期间的自动打坐：与手点共用同一套飘字/特效反馈。
                _session.AutoTapped += OnAutoTapped;
                // Panel-stack backstop: every path that toggles a sheet (including DebugCloseAll) keeps the scrim and animation state in sync.
                _session.Events.Subscribe<PanelStateChanged>(OnPanelStateChanged);

                // Loading / init may already have auto-advanced and thrown an encounter before subscription; hook it once here.
                if (_session.Encounters.HasPending) _queuedEncounter = _session.Encounters.Pending;
            }

            // All panels and popups are instantiated; apply the font once (including dynamically created rows).
            UIFonts.Apply(root);

            Refresh();
            UpdateBadges();
            ShowOfflineSummaryIfAny();
            InitGuide();
        }

        // ---------------- Quest achieved banner ----------------

        /// <summary>
        /// 任务达成：弹一条轻横幅，点击直达任务面板。
        /// 只提示第一条——横幅占用期间的新达成交给任务入口红点，避免挂机批量达成时刷屏。
        /// </summary>
        void OnQuestAchieved(QuestAchieved evt)
        {
            if (_questAchievedLayer == null || _questAchievedBanner == null) return;
            if (evt.Row == null || string.IsNullOrEmpty(evt.Row.name)) return;
            if (_questBannerVisible) return;

            _questBannerVisible = true;
            _questAchievedBanner.text = "成就达成：" + evt.Row.name + "  ›";
            _questAchievedLayer.style.display = DisplayStyle.Flex;

            // 先透明再下一帧点亮：同一帧内改两次 opacity 不会播过渡动画。
            _questAchievedBanner.style.opacity = 0f;
            _questAchievedBanner.schedule.Execute(() =>
            {
                if (_questBannerVisible) _questAchievedBanner.style.opacity = 1f;
            }).StartingIn(16);

            StopQuestBannerHideTask();
            _questBannerHideTask = _questAchievedBanner.schedule
                .Execute(HideQuestAchievedBanner)
                .StartingIn((long)(QuestBannerVisibleSeconds * 1000f));
        }

        void OnQuestAchievedBannerClicked()
        {
            StopQuestBannerHideTask();
            HideQuestAchievedBanner();
            Open("quest");
        }

        void HideQuestAchievedBanner()
        {
            if (_questAchievedLayer == null || _questAchievedBanner == null) return;

            _questBannerVisible = false;
            _questAchievedBanner.style.opacity = 0f;
            // 等淡出结束再收起整层；期间若来了新达成（_questBannerVisible 重新为 true），这里不隐藏。
            _questAchievedBanner.schedule.Execute(() =>
            {
                if (!_questBannerVisible) _questAchievedLayer.style.display = DisplayStyle.None;
            }).StartingIn(200);
        }

        void StopQuestBannerHideTask()
        {
            if (_questBannerHideTask == null) return;
            _questBannerHideTask.Pause();
            _questBannerHideTask = null;
        }

        // ---------------- Offline reward popup ----------------

        /// <summary>
        /// Tell the player the offline settlement result at startup (design: offline popup).
        /// Gains are already booked in GameSession.ApplyOffline; this only displays them. Doubling via ad grants the extra reward.
        /// Do not disturb the player when offline time is under 1 minute.
        /// </summary>
        void ShowOfflineSummaryIfAny()
        {
            if (bootstrap == null || _session == null) return;

            Game.Framework.Time.OfflineResult gain = bootstrap.LastOfflineResult;
            if (gain.EffectiveSeconds < 60) return;

            Game.Framework.Time.OfflineResult stone = _session.LastOfflineStoneResult;
            double capHours = _session.Configs.Settings.offlineCapHours;

            string message =
                "离线 " + FormatDuration(gain.EffectiveSeconds) +
                (gain.WasCapped ? $"（已达 {capHours:0.#} 小时上限）" : "") + "\n" +
                "修为 +" + NumberFormatter.Format(gain.Gain, 1) + "\n" +
                "灵石 +" + NumberFormatter.Format(stone.Gain, 1);

            bool canDouble = _platform != null && _platform.Supports(PlatformFeature.RewardedAd);
            ShowDialog(
                "离线收益",
                message,
                "收下", null,
                null, null,
                canDouble ? "看广告翻倍" : null,
                canDouble ? (System.Action)(() => RequestOfflineDouble(gain.Gain)) : null,
                3f); // 不点确认 3 秒后自动收下（收益启动时已入账，弹窗只是通知）
        }

        void RequestOfflineDouble(BigNumber cultivationGain)
        {
            if (_platform == null) return;

            _platform.ShowRewardedAd("offline_double", result =>
            {
                if (result == AdResult.Completed)
                {
                    _session.Currencies.Add(CurrencyIds.Cultivation, cultivationGain);
                    ShowDialog("翻倍成功", "修为 +" + NumberFormatter.Format(cultivationGain, 1), "确定", null);
                    RefreshAll();
                }
                else
                {
                    ShowDialog("未获得翻倍", "需要完整看完广告才能翻倍。", "确定", null);
                }
            });
        }

        /// <summary>
        /// 广告加成入口：当前没有 TapTap 广告位 ID，点击直接发奖（不走激励视频 SDK）。
        /// 发奖内容不变：自动增长 / 点击获取 / 点击暴击 +30%，并在此后 30 分钟内自动打坐；重复点击累计时长。
        /// </summary>
        void ShowAdReward()
        {
            if (_session == null)
            {
                ShowDialog("广告加成", "游戏数据未就绪。", "知道了", null);
                return;
            }

            _session.GrantAdBonus();
            ShowDialog("广告加成",
                "看广告自动点击30%加成",
                "知道了", null, autoAcceptSeconds: 3f, variantClass: "ad-dialog");
            RefreshAll();
        }

        /// <summary>Remaining boost time as m:ss (still m:ss above one hour, e.g. 75:20).</summary>
        static string FormatAdBonusClock(double seconds)
        {
            int total = System.Math.Max(0, (int)seconds);
            return (total / 60) + ":" + (total % 60).ToString("00");
        }

        /// <summary>
        /// 入口文案固定为「看广告加成」不再被倒计时替换；加成生效时在底栏上方扩出倒计时窗口，
        /// 到期即收起（由 1 Hz 的 Refresh 驱动）。
        /// </summary>
        void RefreshAdBonusButton()
        {
            double remain = _session != null ? _session.AdBonusRemainSeconds : 0;

            if (_adBonusButton != null) _adBonusButton.text = "看广告加成";

            if (_adTimerBar == null) return;
            bool active = remain > 0;
            _adTimerBar.style.display = active ? DisplayStyle.Flex : DisplayStyle.None;
            if (active && _adTimerLabel != null)
                _adTimerLabel.text = "广告加成 · 自动点击 +30% · 剩余 " + FormatAdBonusClock(remain);
        }

        static string FormatDuration(double seconds)
        {
            var span = System.TimeSpan.FromSeconds(seconds);
            if (span.TotalHours >= 1) return $"{(int)span.TotalHours} 小时 {span.Minutes} 分";
            return $"{span.Minutes} 分 {span.Seconds} 秒";
        }

        // ---------------- Red dots ----------------

        /// <summary>Refresh badges once per second: counts come from systems; the UI never counts (avoids walking lists every frame).</summary>
        void UpdateBadges()
        {
            if (_session == null) return;

            SetBadge(_dotQuest, _session.Quests.ClaimableCount);
            SetBadge(_dotEncounter, _session.Encounters.HasPending ? 1 : 0);
            SetBadge(_dotSecret, CountWinnableSecrets());
            SetBadge(_dotTower, _session.Tower.CanWinCurrentFloor ? 1 : 0);
            SetBadge(_dotAscension, _session.CanAscend ? 1 : 0);
        }

        int CountWinnableSecrets()
        {
            int count = 0;
            foreach (BossRow boss in _session.Secrets.GetAvailableBosses())
            {
                // 每阶次数独立：只统计该阶还有次数且打得赢的
                if (!_session.Secrets.CanChallenge(boss)) continue;
                if (_session.Secrets.EstimateSeconds(boss) <= boss.timeLimitSeconds) count++;
            }
            return count;
        }

        static void SetBadge(Label dot, int count)
        {
            if (dot == null) return;

            bool show = count > 0;
            dot.EnableInClassList("shown", show);
            if (!show) return;

            string text = count > 9 ? "9+" : count.ToString();
            if (dot.text != text) dot.text = text;
        }

        // ---------------- Tutorial ----------------

        /// <summary>
        /// First-run step-by-step guide: tap -> secret -> cave -> skill -> market -> pills -> artifacts -> realm.
        /// Highlight + bubble only; the scrim does not eat clicks, so the highlighted button still works;
        /// each step writes Save.settings.guideStep, so quitting mid-way resumes next time.
        /// </summary>
        void InitGuide()
        {
            if (_session == null || _guideLayer == null) return;

            SettingsData settings = _session.Save.settings;
            int saved = settings.guideStep;

            // 旧版 4 步存档：步号含义与新版不同，按数字续走会把人带到错误步骤。
            // 除「全新未开始(0)」外一律视为已完成，已有玩家不会被迫重看教程；新档在这里写入版本号后正常开走。
            if (settings.guideVersion < GuideFlowVersion)
            {
                if (saved != GuideStepTap) saved = GuideStepDone;
                // 归一化后的步号必须一起落盘：只写版本号会让下次启动把旧步号当成新流程的中间步骤，老玩家又被拉回教程。
                settings.guideStep = saved;
                settings.guideVersion = GuideFlowVersion;
                PersistSettings();
            }

            _guideStep = saved < GuideStepTap || saved > GuideStepDone ? GuideStepDone : saved;

            var skip = _guideLayer.Q<Button>("guide-skip");
            if (skip != null) skip.clicked += () => EndGuide();
            var next = _guideLayer.Q<Button>("guide-next");
            if (next != null) next.clicked += () => AdvanceGuide();

            UpdateGuide();
        }

        void AdvanceGuide() => SetGuideStep(_guideStep + 1);

        void EndGuide() => SetGuideStep(GuideStepDone);

        void SetGuideStep(int step)
        {
            if (step < GuideStepTap) step = GuideStepTap;
            if (step > GuideStepDone) step = GuideStepDone;

            _guideStep = step;
            if (_session != null)
            {
                _session.Save.settings.guideStep = step;
                PersistSettings();
            }
            UpdateGuide();
        }

        /// <summary>Auto-advance when the step's action is actually performed; ignored while not on that step.</summary>
        void CompleteGuideStep(int step)
        {
            if (_guideStep == step) AdvanceGuide();
        }

        void UpdateGuide()
        {
            if (_guideLayer == null) return;

            bool done = _guideStep >= GuideStepDone;
            bool blocked = _ui != null && _ui.IsBlockedByModal; // 面板/弹窗打开时先藏起来
            _guideLayer.style.display = done || blocked ? DisplayStyle.None : DisplayStyle.Flex;
            if (done || blocked) return;

            string title;
            string text;
            VisualElement target;

            switch (_guideStep)
            {
                case GuideStepTap:
                    title = "第一步 · 打坐";
                    text = "点中央打坐区域立刻得修为，挂机时也在自动积累。功法和法宝带来的暴击会让修为翻倍，画面会震一下。";
                    target = _tapButton;
                    break;

                case GuideStepSecret:
                    title = "第二步 · 秘境";
                    text = "先去「秘境」打第一只 Boss：每天 3 次、1 分钟回 1 次，掉落灵石、灵草、功法和本命法宝，是前期资源的主要来源。";
                    target = _navSecretButton;
                    break;

                case GuideStepUpgrade:
                    title = "第三步 · 灵石投资";
                    text = "秘境给的灵石别只攒着：去「洞府」升级灵脉建筑，挂机产出和灵石都会涨。产出越高，升层和打 Boss 越快。";
                    target = _navCaveButton;
                    break;

                case GuideStepSkill:
                    title = "第四步 · 功法";
                    text = "「功法」有 3 个通用槽位，任意功法都能上阵，重复的本可用来升级。三槽戴上同一套功法，还会激活套装加成。";
                    target = _navSkillButton;
                    break;

                case GuideStepMarket:
                    title = "第五步 · 坊市";
                    text = "「坊市」分丹药、法宝、功法、兑换四页：灵石能直接买成品，兑换页把灵石换成修为；货架每 10 分钟免费刷新一次。";
                    target = _navShopButton;
                    break;

                case GuideStepPill:
                    title = "第六步 · 丹药";
                    text = "「丹药」用灵石直接炼成，服一颗拿 30 分钟加成（修为、灵石或战力）。吃完进入 1 小时冷却，打 Boss 前吃一颗更稳。";
                    target = _navPillButton;
                    break;

                case GuideStepArtifact:
                    title = "第七步 · 本命法宝";
                    text = "秘境掉落或坊市买到的本命法宝会进「法宝」：3 个本命位，主属性外加随机词条，重复的可融合提升。同一只 Boss 最多 10 次必出一件。";
                    target = _navArtifactButton;
                    break;

                case GuideStepRealm:
                    title = "第八步 · 境界与日常";
                    // Qi Refining auto tier-ups; breakthrough is not open yet, so the guide points at the bar (target falls back to the bar when the button is hidden).
                    text = "炼气十三层会自动升层，进入筑基后改为手动「突破」。左侧任务与奇遇、右侧镇妖塔（筑基开放）会陆续开放，慢慢逛。";
                    target = _breakthroughButton != null &&
                             _breakthroughButton.resolvedStyle.display != DisplayStyle.None
                        ? (VisualElement)_breakthroughButton
                        : _progressWrap;
                    break;

                default:
                    return;
            }

            if (_guideTitle != null) _guideTitle.text = title;
            if (_guideText != null) _guideText.text = text;
            PlaceGuideRing(target);
        }

        void PlaceGuideRing(VisualElement target)
        {
            if (_guideRing == null) return;

            if (target == null)
            {
                _guideRing.style.display = DisplayStyle.None;
                return;
            }

            Rect bounds = target.worldBound;
            if (bounds.width <= 1f || bounds.height <= 1f)
            {
                _guideRing.style.display = DisplayStyle.None;
                return;
            }

            // The highlight box extends 10px outward but must not exceed the screen (a box on an edge button would be clipped).
            float areaWidth = _guideLayer.layout.width;
            float areaHeight = _guideLayer.layout.height;

            float left = System.Math.Max(4f, bounds.x - 10f);
            float top = System.Math.Max(4f, bounds.y - 10f);
            float right = bounds.xMax + 10f;
            float bottom = bounds.yMax + 10f;
            if (areaWidth > 0f) right = System.Math.Min(areaWidth - 4f, right);
            if (areaHeight > 0f) bottom = System.Math.Min(areaHeight - 4f, bottom);

            _guideRing.style.display = DisplayStyle.Flex;
            _guideRing.style.left = left;
            _guideRing.style.top = top;
            _guideRing.style.width = System.Math.Max(1f, right - left);
            _guideRing.style.height = System.Math.Max(1f, bottom - top);
        }

        void QueryElements(VisualElement root)
        {
            _realmButton = root.Q<Button>("realm-button");
            _stoneButton = root.Q<Label>("stone-button");
            _settingsButton = root.Q<Button>("settings-button");
            _progressFill = root.Q<VisualElement>("progress-fill");
            _progressText = root.Q<Label>("progress-text");
            _cultivationLabel = root.Q<Label>("cultivation-label");
            _perSecondLabel = root.Q<Label>("per-sec-label");
            _stoneRateLabel = root.Q<Label>("stone-rate-label");
            _adBonusButton = root.Q<Button>("ad-test-button");
            _adTimerBar = root.Q<VisualElement>("ad-timer-bar");
            _adTimerLabel = root.Q<Label>("ad-timer-label");
            _powerLabel = root.Q<Label>("power-label");
            _tapGainGroup = root.Q<VisualElement>("tap-gain-group");
            _tapGainLabel = root.Q<Label>("tap-gain-label");
            // Hidden initially (visibility instead of display: keeps the placeholder so the button does not jump on tap).
            // 藏整组而不是单个数字：单位小字跟着一起藏，避免出现只剩「修为」两个字的情况。
            if (_tapGainGroup != null) _tapGainGroup.style.visibility = Visibility.Hidden;
            _tapStoneGroup = root.Q<VisualElement>("tap-stone-group");
            _tapStoneLabel = root.Q<Label>("tap-stone-label");
            if (_tapStoneGroup != null) _tapStoneGroup.style.visibility = Visibility.Hidden;
            _comboLabel = root.Q<Label>("combo-label");
            _tapButton = root.Q<Button>("tap-button");
            _breakthroughButton = root.Q<Button>("breakthrough-button");
            _autoButton = root.Q<Button>("auto-button");
            _ascensionNavButton = root.Q<Button>("nav-ascension");
            _meditationFigure = root.Q<VisualElement>("meditation-figure");

            _dotQuest = root.Q<Label>("dot-quest");
            _dotEncounter = root.Q<Label>("dot-encounter");
            _dotSecret = root.Q<Label>("dot-secret");
            _dotTower = root.Q<Label>("dot-tower");
            _dotAscension = root.Q<Label>("dot-ascension");

            _navCaveButton = root.Q<Button>("nav-cave");
            _navSkillButton = root.Q<Button>("nav-skill");
            _navShopButton = root.Q<Button>("nav-shop");
            _navSecretButton = root.Q<Button>("nav-secret");
            _navPillButton = root.Q<Button>("nav-pill");
            _navArtifactButton = root.Q<Button>("nav-artifact");
            _progressWrap = root.Q<VisualElement>("progress-wrap");

            _guideLayer = root.Q<VisualElement>("guide-layer");
            _guideRing = root.Q<VisualElement>("guide-ring");
            _guideTitle = root.Q<Label>("guide-title");
            _guideText = root.Q<Label>("guide-text");
            _overlay = root.Q<VisualElement>("overlay-container");
            _bottomBar = root.Q<VisualElement>("bottom-bar");
            // 分辨率/安全区变化会移动设置按钮，广告按钮要跟着贴到它左侧对称位。
            if (_settingsButton != null)
                _settingsButton.RegisterCallback<GeometryChangedEvent>(_ => UpdateAdButtonPosition());
            root.RegisterCallback<GeometryChangedEvent>(_ => UpdateAdButtonPosition());

            _questAchievedLayer = root.Q<VisualElement>("quest-achieved-layer");
            _questAchievedBanner = root.Q<Button>("quest-achieved-banner");
            if (_questAchievedBanner != null) _questAchievedBanner.clicked += OnQuestAchievedBannerClicked;

            // Top badge target for settlement particles.
            _badgeCultivation = root.Q<VisualElement>("badge-cultivation");
            _badgeStone = root.Q<VisualElement>("badge-stone");

            // Tap convergence / settlement particles (same GameObject; degrades silently on failure: no convergence, numbers shown instantly).
            _moteVfx = GetComponent<MeditationMoteVfx>();
            if (_moteVfx != null) _moteVfx.SettleParticleArrived += OnSettleParticleArrived;

            // 点击/暴击特效：普通点击出点击处涟漪，暴击时人物中心爆发（同 GameObject 挂载，缺组件时静默降级）。
            _tapVfx = GetComponent<TapCritVfx>();
            if (_tapVfx != null) _tapVfx.Bind(_tapButton, _tapGainGroup, _tapStoneGroup);
        }

        void CreatePanels()
        {
            // Implemented growth systems
            // Cave = expansion (cross-ascension meta layer, batch 5 P1-1) + spirit-vein buildings, carried by action list rows.
            CreateActionPanel("cave", "洞府", BuildCaveRows, BuildStoneFooter);
            // Skill pavilion = three slots + skill library (skills v2: acquire / equip / overwrite refund / set bonus).
            CreateSkillPanel();
            // Artifacts = 3 equipped slots + inventory grid + detail / fuse overlay (T9).
            CreateArtifactPanel();

            // Implemented feature panels
            CreateActionPanel("pill", "丹药坊", BuildPillRows, BuildStoneFooter);
            CreateMarketPanel();
            CreateAscensionPanel();
            CreateQuestPanel();
            CreateActionPanel("encounter", "奇遇", BuildEncounterRows, null, BuildEncounterFooter);
            CreateActionPanel("secret", "秘境", BuildSecretRows, null, BuildSecretFooter);
            CreateActionPanel("tower", "镇妖塔", BuildTowerRows, null);
            CreateCodexPanel();
            CreateActionPanel("settings", "设置", BuildSettingsRows, null, BuildSettingsFooter);

            CreateDialog();
            CreateBattleScreen();
        }

        void CreateBattleScreen()
        {
            if (battleScreenTemplate == null || _overlay == null) return;

            VisualElement element = battleScreenTemplate.Instantiate();
            StretchFullScreen(element);
            _overlay.Add(element);

            _battle = new BattleScreenPanel("battle", element);
            _battle.Finished += OnBattlePlaybackFinished;
            // Quit during playback = skip the cutscene and see the result directly (the outcome is already decided, no retry).
            _battle.CancelRequested += OnBattlePlaybackFinished;

            _ui.Register(_battle);
        }

        void CreateAscensionPanel()
        {
            if (ascensionPanelTemplate == null || _overlay == null) return;

            VisualElement element = ascensionPanelTemplate.Instantiate();
            // Attach the panel's dedicated background class: same rule as CreateActionPanel's panel-bg-{id}.
            element.AddToClassList("panel-bg-ascension");
            StretchFullScreen(element);
            _overlay.Add(element);

            RegisterSheetRoot("ascension", element);
            _ascension = new AscensionPanel(_session, element);
            _ascension.CloseRequested += () => ClosePanelRequested("ascension");
            _ascension.AscendRequested += OnAscendRequested;
            _ui.Register(_ascension);
        }

        void OnAscendRequested()
        {
            // Design 3.6: ascension needs a second confirmation.
            BigNumber reward = _session.ComputeAscensionReward();
            ShowDialog(
                "确认飞升？",
                $"将重置本轮：\n境界回到起点、修为清零、功法/洞府等级清零、已获取法宝与法宝图鉴清除\n\n" +
                $"可获得天赋点：+{NumberFormatter.Format(reward, 0)}\n" +
                $"灵石保留 10%\n天赋与飞升次数永久保留",
                "确认飞升", DoAscend,
                "取消", null);
        }

        void DoAscend()
        {
            AscensionResult result = _session.Ascend();

            ShowDialog(
                "飞升成功",
                $"天赋点 +{NumberFormatter.Format(result.TalentPointsGained, 0)}\n" +
                $"灵石保留 {NumberFormatter.Format(result.KeptSpiritStone, 0)}\n" +
                $"累计飞升 {result.AscensionCount} 次\n\n新的轮回开始了。",
                "确定", null);

            Refresh();
        }

        /// <summary>
        /// Pin an overlay element to full screen.
        /// Done in code rather than USS only: Tuanjie's UI Toolkit is unreliable at resolving "absolute + top/bottom" stretching,
        /// and a USS-only approach may collapse the panel height to content height (the panel fails to cover the main screen).
        /// </summary>
        static void StretchFullScreen(VisualElement element)
        {
            if (element == null) return;
            element.style.position = Position.Absolute;
            element.style.left = 0;
            element.style.top = 0;
            element.style.right = 0;
            element.style.bottom = 0;
        }

        // ---------------- Generic action panel (pills / market / secret realm / tower) ----------------

        void CreateActionPanel(string panelId, string title,
            System.Func<List<ActionListPanel.RowModel>> buildRows,
            System.Func<string> buildFooter,
            System.Func<string> buildStatus = null)
        {
            if (upgradePanelTemplate == null || actionRowTemplate == null || _overlay == null) return;

            VisualElement element = upgradePanelTemplate.Instantiate();
            // Attach panel-bg-{id} to the panel root: USS can give a panel a dedicated background skin (e.g. the tower art).
            element.AddToClassList("panel-bg-" + panelId);
            StretchFullScreen(element);
            _overlay.Add(element);
            RegisterSheetRoot(panelId, element);

            var panel = new ActionListPanel(panelId, title, element, actionRowTemplate, buildRows, buildFooter, buildStatus);
            panel.CloseRequested += () => ClosePanelRequested(panelId);

            _ui.Register(panel);
            _actionPanels.Add(panel);
        }

        string BuildStoneFooter()
            => NumberFormatter.Format(_session.Currencies.Get(CurrencyIds.SpiritStone), 0);

        // ---------------- Tabbed panels (quest / codex) ----------------

        /// <summary>
        /// 任务面板：成就按指标类型分组，点组行弹出该类型的子集列表。
        /// 组与子集都由 QuestPanel 自己维护，不再走通用页签面板（任务只剩成就一个分类）。
        /// </summary>
        void CreateQuestPanel()
        {
            if (tabbedPanelTemplate == null || actionRowTemplate == null || _overlay == null) return;

            VisualElement element = tabbedPanelTemplate.Instantiate();
            element.AddToClassList("panel-bg-quest");
            StretchFullScreen(element);
            _overlay.Add(element);

            _questPanel = new QuestPanel("quest", "任务", _session, element, actionRowTemplate);
            _questPanel.CloseRequested += () => ClosePanelRequested("quest");
            _questPanel.RefreshRequested += RefreshAll;
            _questPanel.DialogRequested += (title, message, buttonText, onButton) =>
                ShowDialog(title, message, string.IsNullOrEmpty(buttonText) ? "确定" : buttonText, onButton);

            _ui.Register(_questPanel);
        }

        void CreateCodexPanel()
            => CreateTabbedPanel("codex", "图鉴",
                new[] { "境界", "法宝", "Boss", "奇遇" }, BuildCodexRows, BuildCodexStatus, BuildCodexSummary);

        void CreateTabbedPanel(string panelId, string title, string[] tabTitles,
            System.Func<int, List<ActionListPanel.RowModel>> buildRows,
            System.Func<int, string> buildStatus,
            System.Func<int, string> buildSummary,
            System.Func<int, TabbedListPanel.BulkAction> buildBulk = null)
        {
            if (tabbedPanelTemplate == null || actionRowTemplate == null || _overlay == null) return;

            VisualElement element = tabbedPanelTemplate.Instantiate();
            // Same panel-bg-{id} convention as CreateActionPanel: USS can give a tabbed panel its own backdrop skin.
            element.AddToClassList("panel-bg-" + panelId);
            StretchFullScreen(element);
            _overlay.Add(element);

            var panel = new TabbedListPanel(panelId, title, element, actionRowTemplate,
                tabTitles, buildRows, buildStatus, buildSummary, buildBulk);
            panel.CloseRequested += () => ClosePanelRequested(panelId);

            _ui.Register(panel);
            _tabbedPanels.Add(panel);
        }

        static int CodexCategoryOf(int tab)
        {
            switch (tab)
            {
                case 0: return CodexCategories.Realm;
                case 1: return CodexCategories.Artifact;
                case 2: return CodexCategories.Boss;
                default: return CodexCategories.Encounter;
            }
        }

        List<ActionListPanel.RowModel> BuildCodexRows(int tab)
        {
            var rows = new List<ActionListPanel.RowModel>();
            int category = CodexCategoryOf(tab);

            foreach (CodexEntry entry in _session.Codex.BuildEntries(category))
            {
                CodexEntry item = entry;
                rows.Add(new ActionListPanel.RowModel
                {
                    Name = item.Name,
                    // Use the check mark from the font (do not use a glyph missing from Source Han Sans; it renders as a box).
                    Extra = item.Discovered ? "√ 已收录" : "○ 未收录",
                    Desc = item.Desc,
                    Cost = string.Empty,
                    PrimaryText = null,
                    SecondaryText = null
                });
            }

            return rows;
        }

        string BuildCodexStatus(int tab)
            => _session.Codex.BuildProgressText(CodexCategoryOf(tab));

        string BuildCodexSummary(int tab)
        {
            if (tab == 0) return "抵达过的境界自动收录 · 点境界名随时回来查看";
            if (tab == 1) return "秘境 / 坊市 / 任务 / 奇遇获取即收录 · 飞升后法宝图鉴清空，需重新收集";
            if (tab == 2) return "击败过的 Boss 自动收录 · 镇妖塔层主按层生成，不占图鉴位";
            return "遇到过的奇遇自动收录（接受/错过都算） · 事件链按进度点亮";
        }

        /// <summary>Realm ID -> display name (falls back to the ID on misconfiguration, so the UI never shows an empty label).</summary>
        string RealmName(string realmId)
            => !string.IsNullOrEmpty(realmId) && _session.Configs.Realms.TryGet(realmId, out RealmRow realm)
                ? realm.name
                : realmId;

        List<ActionListPanel.RowModel> BuildPillRows()
        {
            var rows = new List<ActionListPanel.RowModel>();
            var stone = _session.Currencies.Get(CurrencyIds.SpiritStone);

            foreach (PillRow pill in _session.Configs.Pills.Rows)
            {
                string id = pill.id;
                int count = _session.Pills.Count(id);
                int maxCarry = pill.maxCarry > 0 ? pill.maxCarry : int.MaxValue;
                BigNumber craftCost = _session.Pills.GetCraftCost(id);
                bool canCraft = stone >= craftCost && count < maxCarry;

                // Dynamic-priced pills (P0-1): annotate the equivalent; the price follows output and never devalues.
                string costText = pill.costTimeSeconds > 0
                    ? $"炼制需 ◆{NumberFormatter.Format(craftCost, 0)}（{pill.costTimeSeconds / 60.0:0.#} 分钟灵石产出）"
                    : "炼制需 ◆" + NumberFormatter.Format(craftCost, 0);

                // Recipe materials (PillIngredient): append "+ herb xN" per material, and merge names/owned counts into the description row.
                string herbCostText = string.Empty;
                string herbIntro = string.Empty;
                IReadOnlyList<PillIngredientRow> materials = _session.Pills.IngredientsOf(id);
                if (materials.Count > 0)
                {
                    var costParts = new List<string>(materials.Count);
                    var introParts = new List<string>(materials.Count);

                    for (int i = 0; i < materials.Count; i++)
                    {
                        PillIngredientRow material = materials[i];
                        if (material == null || string.IsNullOrEmpty(material.herbId) || material.count <= 0) continue;

                        int have = _session.Inventory.Get(material.herbId);
                        canCraft &= have >= material.count;

                        string herbName = material.herbId;
                        string herbDesc = string.Empty;
                        if (_session.Configs.Herbs.TryGet(material.herbId, out HerbRow herb))
                        {
                            herbName = herb.name;
                            herbDesc = herb.desc;
                        }

                        costParts.Add($"{herbName}×{material.count}");
                        introParts.Add(string.IsNullOrEmpty(herbDesc)
                            ? $"{herbName}×{material.count} · 持有 {have}"
                            : $"{herbName}（{herbDesc}）×{material.count} · 持有 {have}");
                    }

                    if (costParts.Count > 0) herbCostText = " + " + string.Join(" + ", costParts);
                    if (introParts.Count > 0) herbIntro = "\n主药：" + string.Join("；", introParts);
                }

                // Use cooldown (P0-1): disable Use while cooling down and show the remainder next to the owned count.
                double cooldown = _session.Pills.CooldownRemaining(id);
                string extraText = $"持有 {count}" + (cooldown > 0 ? $" · 服用冷却 {cooldown:0}s" : string.Empty);

                rows.Add(new ActionListPanel.RowModel
                {
                    Name = pill.name,
                    Extra = extraText,
                    Desc = pill.desc + herbIntro,
                    Cost = costText + herbCostText,
                    IconClass = "market-icon-" + id,
                    PrimaryText = "炼制",
                    PrimaryEnabled = canCraft,
                    OnPrimary = () => { _session.CraftPill(id); RefreshAll(); },
                    SecondaryText = "使用",
                    SecondaryEnabled = count > 0 && cooldown <= 0,
                    OnSecondary = () => { _session.UsePill(id); RefreshAll(); }
                });
            }

            return rows;
        }

        /// <summary>Cave panel: expansion (cross-ascension) + spirit-vein buildings; row mode follows the artifact panel.</summary>
        List<ActionListPanel.RowModel> BuildCaveRows()
        {
            var rows = new List<ActionListPanel.RowModel>();
            var stone = _session.Currencies.Get(CurrencyIds.SpiritStone);

            int tier = _session.CaveExpansionTier;
            int total = _session.Configs.CaveExpansions.Rows.Count;
            CaveExpansionRow next = _session.CaveExpansionNext;

            rows.Add(new ActionListPanel.RowModel
            {
                Name = next != null ? $"洞府扩建 · {next.name}" : "洞府扩建 · 大洞天已成",
                Extra = $"已建成 {tier}/{total} 段"
                        + (tier > 0 ? $" · 灵石 +{_session.CaveSpiritStoneBonusPercent * 100:0}%" : string.Empty),
                Desc = next != null
                    ? "建成即得灵脉扩容：灵石产出 +20%（跨飞升永久保留）"
                    : "八段灵脉扩容已全部生效（跨飞升永久保留）",
                Cost = next != null ? "扩建需 ◆" + NumberFormatter.Format(next.cost, 0) : "已全部建成",
                PrimaryText = next != null ? "扩建" : null,
                PrimaryEnabled = next != null && stone >= next.cost,
                OnPrimary = () => OnCaveExpandClicked(),
                SecondaryText = null
            });

            bool anyAffordable = false;
            foreach (BuildingRow building in _session.Configs.Buildings.Rows)
            {
                string id = building.id;
                if (!_session.Upgrades.IsMaxLevel(id) && _session.Upgrades.CanUpgrade(id)) anyAffordable = true;

                int level = _session.Upgrades.GetLevel(id);
                int maxLevel = _session.Upgrades.GetDefinition(id).MaxLevel;
                bool atMax = _session.Upgrades.IsMaxLevel(id);

                rows.Add(new ActionListPanel.RowModel
                {
                    Name = building.name,
                    Extra = atMax ? $"Lv.{level} / {maxLevel} · 满" : $"Lv.{level} / {maxLevel}",
                    Desc = DescribeUpgrade(id),
                    Cost = atMax ? "已满级" : "升级需 ◆" + NumberFormatter.Format(_session.Upgrades.GetNextCost(id), 0),
                    PrimaryText = atMax ? null : "升级",
                    PrimaryEnabled = !atMax && _session.Upgrades.CanUpgrade(id),
                    OnPrimary = () =>
                    {
                        bool ok = _session.Upgrades.TryUpgrade(id);
                        GameAudio.PlaySfx(ok ? SfxId.Upgrade : SfxId.ActionFail);
                        if (ok) RefreshAll();
                    },
                    SecondaryText = null
                });
            }

            rows.Add(new ActionListPanel.RowModel
            {
                Name = "洞府建筑",
                Extra = "一键升级",
                Desc = "升级所有可负担的建筑等级",
                PrimaryText = anyAffordable ? "一键升级" : null,
                PrimaryEnabled = anyAffordable,
                OnPrimary = UpgradeAllAffordableBuildings,
                SecondaryText = null
            });

            return rows;
        }

        void UpgradeAllAffordableBuildings()
        {
            bool any = false;
            foreach (BuildingRow building in _session.Configs.Buildings.Rows)
            {
                string id = building.id;
                if (_session.Upgrades.IsMaxLevel(id)) continue;
                if (!_session.Upgrades.CanUpgrade(id)) continue;

                if (_session.Upgrades.TryUpgrade(id)) any = true;
            }

            GameAudio.PlaySfx(any ? SfxId.Upgrade : SfxId.ActionFail);
            RefreshAll();
        }

        void OnCaveExpandClicked()
        {
            bool expanded = _session.TryExpandCave();
            GameAudio.PlaySfx(expanded ? SfxId.Upgrade : SfxId.ActionFail);
            if (!expanded)
            {
                ShowDialog("洞府扩建", "灵石不足，无法扩建。", "确定", null);
                return;
            }

            RefreshAll();
        }

        List<ActionListPanel.RowModel> BuildSecretRows()
        {
            var rows = new List<ActionListPanel.RowModel>();
            _session.Secrets.RefreshAttempts(System.DateTime.UtcNow.Ticks);

            int limit = _session.Secrets.MaxAttempts;

            // List all 7 tiers: locked ones show "unlocks at X" so players can see future goals.
            foreach (BossRow boss in _session.Secrets.GetAllBosses())
            {
                BossRow target = boss;
                bool unlocked = _session.Secrets.IsUnlocked(target);

                if (!unlocked)
                {
                    rows.Add(new ActionListPanel.RowModel
                    {
                        Name = "？？？",
                        Extra = "未解锁",
                        Desc = "达到「" + RealmName(target.unlockRealm) + "」后开放",
                        Cost = "尚未开放",
                        RowClass = SecretRowClass(target.id),
                        PrimaryText = null,
                        SecondaryText = null
                    });
                    continue;
                }

                int left = _session.Secrets.AttemptsLeft(target);
                double estimate = _session.Secrets.EstimateSeconds(target);
                bool win = estimate <= target.timeLimitSeconds;
                BigNumber reward = _session.Secrets.GetReward(target);

                // 每阶独立次数：只用这一阶的次数判断能否挑战
                bool canChallenge = _session.Secrets.CanChallenge(target);

                string dropLine = BuildSecretDropLine(target);
                string attemptText = left > 0
                    ? $"剩余 {left}/{limit}"
                    : $"剩余 0/{limit} · {System.TimeSpan.FromSeconds(_session.Secrets.SecondsToNextAttempt(target)).ToString(@"mm\:ss")} 后恢复";

                rows.Add(new ActionListPanel.RowModel
                {
                    Name = target.name,
                    Extra = attemptText,
                    Desc = $"血量 {NumberFormatter.Format(target.hpBase, 0)} · 预估 {(double.IsInfinity(estimate) ? "∞" : estimate.ToString("F1"))}s / 限时 {target.timeLimitSeconds}s · 奖励 ◆{NumberFormatter.Format(reward, 0)}{dropLine}",
                    Cost = win ? "胜算：充足" : "胜算：不足",
                    RowClass = SecretRowClass(target.id),
                    PrimaryText = "挑战",
                    PrimaryEnabled = canChallenge,
                    OnPrimary = () => EnterSecretBattle(target),
                    SecondaryText = "自动战斗",
                    SecondaryEnabled = canChallenge,
                    OnSecondary = () => AutoBattleSecret(target)
                });
            }

            return rows;
        }

        /// <summary>Secret-realm bosses are grouped into 7 realm tiers: boss_secret_01..07 -> secret-row-1..7 (matching USS row backgrounds).</summary>
        static string SecretRowClass(string bossId)
        {
            if (string.IsNullOrEmpty(bossId) || !bossId.StartsWith("boss_secret_")) return null;
            return int.TryParse(bossId.Substring("boss_secret_".Length), out int n) && n >= 1 && n <= 7
                ? "secret-row-" + n
                : null;
        }

        /// <summary>秘境行掉落说明：草药 / 功法 / 法宝三选一权重（功法与法宝品级按 Boss 阶序的权重表出货）。</summary>
        string BuildSecretDropLine(BossRow boss)
        {
            string herbName = "草药";
            if (boss != null && !string.IsNullOrEmpty(boss.herbDropId)
                && _session.Configs.Herbs.TryGet(boss.herbDropId, out HerbRow herb))
                herbName = herb.name;

            return $" · 掉落：{herbName} {PercentText(_session.SecretHerbDropChance)} · 功法 {PercentText(_session.SecretSkillDropChance)} · 法宝 {PercentText(_session.SecretArtifactDropChance)}";
        }

        static string PercentText(double chance) => (int)System.Math.Round(chance * 100.0) + "%";

        string BuildSecretFooter()
        {
            _session.Secrets.RefreshAttempts(System.DateTime.UtcNow.Ticks);
            int limit = _session.Secrets.MaxAttempts;
            string text = $"秘境各阶独立 {limit} 次 · 每 {_session.Secrets.RecoverMinutes:0} 分钟回 1";

            List<BossRow> available = _session.Secrets.GetAvailableBosses();
            if (available.Count == 0) return text;

            BossRow current = available[available.Count - 1];
            int left = _session.Secrets.AttemptsLeft(current);
            text += $" · 当前阶 {left}/{limit}";
            if (left < limit)
                text += " · 恢复 " + System.TimeSpan.FromSeconds(_session.Secrets.SecondsToNextAttempt(current)).ToString(@"mm\:ss");
            return text;
        }

        List<ActionListPanel.RowModel> BuildTowerRows()
        {
            var rows = new List<ActionListPanel.RowModel>();
            TowerSystem tower = _session.Tower;
            BossRow boss = tower.BuildBoss(tower.CurrentFloor);

            double estimate = tower.EstimateSeconds();
            bool canWin = estimate <= boss.timeLimitSeconds;

            // Next floor (about to be challenged): Challenge enters the battle screen for the cutscene; once cleared, Auto-battle unlocks and skips it.
            rows.Add(new ActionListPanel.RowModel
            {
                Name = $"下一关 · 第 {tower.CurrentFloor} 层",
                Desc = $"血量 {NumberFormatter.Format(boss.hpBase, 0)} · 预估 {(double.IsInfinity(estimate) ? "∞" : estimate.ToString("F1"))}s / 限时 {boss.timeLimitSeconds}s · 今日挑战剩余 {tower.ChallengesLeftToday}/{tower.DailyChallengeLimit}",
                Cost = canWin ? "胜算：充足" : "胜算：不足",
                PrimaryText = "挑战",
                PrimaryEnabled = tower.CanChallenge,
                OnPrimary = ChallengeTower,
                SecondaryText = tower.ClearedFloor > 0 ? "自动战斗" : null,
                SecondaryEnabled = tower.CanChallenge,
                OnSecondary = AutoBattleTower
            });

            // Current floor (already cleared, where the player stands): sweep rewards use this floor; shown separately from Next floor to remove ambiguity.
            rows.Add(new ActionListPanel.RowModel
            {
                Name = tower.ClearedFloor > 0 ? $"当前关卡 · 第 {tower.ClearedFloor} 层" : "当前关卡 · 尚未通关",
                Extra = tower.MilestoneBonusPercent > 0
                    ? $"里程碑 +{tower.MilestoneBonusPercent * 100:0.#}% 战力"
                    : "尚未达成里程碑",
                Desc = $"每 5 层 +{tower.MilestoneBonusPercent * 100:0.#}% 战力 · 每 10 层里程碑宝箱 · 扫荡领最高层奖励 · 今日剩余 {tower.SweepsLeftToday}/{tower.SweepsPerDay}",
                PrimaryText = tower.ClearedFloor > 0 ? "扫荡" : null,
                PrimaryEnabled = tower.CanSweep,
                OnPrimary = SweepTower
            });

            return rows;
        }

        // ---------------- Encounters ----------------

        List<ActionListPanel.RowModel> BuildEncounterRows()
        {
            var rows = new List<ActionListPanel.RowModel>();
            EncounterSystem encounters = _session.Encounters;

            bool pending = encounters.HasPending;
            double manualCooldown = encounters.SecondsToManual;
            bool canSense = !pending && manualCooldown <= 0;

            // 顶部统一「随机感应」入口：手动感应不给定向，玩家只能祈祷。
            rows.Add(new ActionListPanel.RowModel
            {
                Name = "机缘感应",
                Extra = pending ? "待抉择" : (canSense ? "可感应" : $"冷却 {manualCooldown:0}s"),
                Desc = "以神识探查周遭因果，随机牵引一条机缘（不指定内容）",
                Cost = canSense ? "消耗一次手动感应" : "手动感应冷却中",
                PrimaryText = "感应",
                PrimaryEnabled = canSense,
                OnPrimary = () => { if (_session.TryTriggerRandomEncounter()) RefreshAll(); }
            });

            foreach (EncounterRow row in encounters.GetRows())
            {
                EncounterRow target = row;
                double cooldown = encounters.CooldownRemaining(target);
                // 没见过就遮住：真名 / 描述 / 效果摘要全部隐藏，只留「？？？」，把惊喜留给弹窗。
                bool discovered = _session.Codex.IsEncounterDiscovered(target.id);

                string state;
                if (pending && encounters.Pending != null && encounters.Pending.id == target.id) state = "待抉择";
                else if (!discovered) state = "未测";
                else if (cooldown > 0) state = $"冷却 {cooldown:0}s";
                else state = "已收录";

                rows.Add(new ActionListPanel.RowModel
                {
                    // 稀有度星只在遇见过后显示，未测条目连稀有度都不泄露。
                    Name = discovered ? EncounterRarity.Stars(target.rarity) + target.name : "？？？",
                    Extra = state,
                    Desc = discovered
                        ? DescribeEncounterDesc(target)
                        : "尚未测出因果 · 遇见过才会显形",
                    Cost = discovered
                        ? (encounters.HasOptions(target) ? DescribeEncounterOptions(target) : DescribeEncounterEffect(target))
                        : "？？？",
                    // 每行不再给定向感应按钮：想复现某条只能等它自己再来。
                    PrimaryText = null
                });
            }

            AppendEncounterHistory(rows);
            return rows;
        }

        /// <summary>Append the last few resolved encounters (display only, no buttons) under the current pool.</summary>
        void AppendEncounterHistory(List<ActionListPanel.RowModel> rows)
        {
            var history = _session.Save.meta.encounterHistory;
            if (history == null || history.Count == 0) return;

            int shown = 0;
            foreach (EncounterHistoryEntry entry in history)
            {
                if (entry == null || shown >= 3) break;
                if (!_session.Configs.Encounters.TryGet(entry.id, out EncounterRow row)) continue;

                rows.Add(new ActionListPanel.RowModel
                {
                    Name = "· " + row.name,
                    Extra = entry.result == 1 ? "已接受" : "已错过",
                    Desc = DescribeEncounterDesc(row),
                    Cost = "最近奇遇",
                    PrimaryText = null
                });
                shown++;
            }
        }

        /// <summary>Encounter description with an event-chain prefix (chain name + step/total).</summary>
        string DescribeEncounterDesc(EncounterRow row)
        {
            if (row == null) return string.Empty;
            if (string.IsNullOrEmpty(row.chainName)) return row.desc;
            return "【" + row.chainName + " " + row.chainStep + "/" + row.chainTotal + "】" + row.desc;
        }

        /// <summary>Summary of a multi-option encounter for the panel (the popup lists options one by one; the panel shows a one-line overview).</summary>
        string DescribeEncounterOptions(EncounterRow row)
        {
            List<EncounterOptionRow> options = _session.Encounters.GetOptions(row);
            if (options.Count == 0) return DescribeEncounterEffect(row);

            var labels = new List<string>(options.Count);
            foreach (EncounterOptionRow option in options)
            {
                if (option == null || string.IsNullOrEmpty(option.label)) continue;
                labels.Add(option.label);
            }

            return labels.Count == 0 ? "二选一" : "二选一：" + string.Join(" / ", labels);
        }

        string DescribeEncounterEffect(EncounterRow row)
        {
            switch (row.kind)
            {
                case EncounterKinds.Buff:
                    return "持续 " + row.durationSeconds.ToString("0") + " 秒";
                case EncounterKinds.InstantResource:
                    // Dynamic-priced rows have rewardCount = 0 as a placeholder; must display rewardTimeSeconds, otherwise it shows "0".
                    if (row.rewardTimeSeconds > 0)
                        return "立即获得 " + CurrencyName(row.rewardId) + "（约 " + FormatRewardTime(row.rewardTimeSeconds) + " 产出）";
                    return row.rewardId == CurrencyIds.Cultivation
                        ? "立即获得修为 ×" + NumberFormatter.Format(row.rewardCount, 0)
                        : "立即获得 ◆" + NumberFormatter.Format(row.rewardCount, 0);
                case EncounterKinds.SecretAttempt:
                    return "秘境次数 +" + row.rewardCount.ToString("0");
                case EncounterKinds.Item:
                    return "获得物品：" + ItemName(row.rewardId) + " ×" + row.rewardCount.ToString("0");
                case EncounterKinds.Skill:
                    return "习得功法：" + SkillName(row.rewardId);
                case EncounterKinds.Combat:
                    return "迎战强敌";
                default:
                    return string.Empty;
            }
        }

        static string CurrencyName(string currencyId)
        {
            switch (currencyId)
            {
                case CurrencyIds.Cultivation: return "修为";
                case CurrencyIds.SpiritStone: return "灵石";
                default: return currencyId;
            }
        }

        static string FormatRewardTime(double seconds)
        {
            double minutes = seconds / 60.0;
            return minutes >= 60 ? (minutes / 60.0).ToString("0.##") + " 小时" : minutes.ToString("0") + " 分钟";
        }

        string ItemName(string itemId)
        {
            if (string.IsNullOrEmpty(itemId)) return "物品";
            if (_session.Configs.Pills.TryGet(itemId, out PillRow pill)) return pill.name;
            if (_session.Configs.Herbs.TryGet(itemId, out HerbRow herb)) return herb.name;
            return itemId;
        }

        string SkillName(string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return "功法";
            return _session.Configs.Skills.TryGet(skillId, out SkillRow skill) ? skill.name : skillId;
        }

        string BuildEncounterFooter()
        {
            EncounterSystem encounters = _session.Encounters;
            if (encounters.HasPending) return "有机缘在等你抉择";

            string text = "下一次机缘约 " + encounters.SecondsToNext.ToString("0") + " 秒";
            if (encounters.SecondsToManual > 0)
                text += " · 手动感应冷却 " + encounters.SecondsToManual.ToString("0") + " 秒";

            return text;
        }

        void OnEncounterOffered(EncounterOffered evt) => _queuedEncounter = evt.Row;

        /// <summary>
        /// 修炼图鉴集齐（10/10）的通关弹窗：整档只弹一次，展示标记写进 meta。
        /// 走每帧判定而不是购买回调——读档时已集齐的老档也能补弹；
        /// 弹窗被离线收益 / 奇遇占着、或战斗演出进行中时先等一等，避免互相覆盖。
        /// </summary>
        void TryShowCodexMilestone()
        {
            if (_session == null || _dialog == null || _ui == null) return;
            if (!_session.CodexMilestone.ShouldShow) return;
            if (_ui.IsOpen("dialog")) return;
            if (_battle != null && _battle.IsVisible) return;

            // 先落标记再弹：即使回调里立刻存档，也不会因为重入再弹第二次
            _session.CodexMilestone.MarkShown();
            ShowDialog(
                CodexMilestoneText.Title,
                CodexMilestoneText.BuildBody(_session.CodexMilestone.BuildReport()),
                CodexMilestoneText.PrimaryButton,
                null);
        }

        /// <summary>
        /// Show a pending encounter when possible. Polled in Update rather than raised from an event:
        /// encounters can appear during breakthrough confirmation / boss cutscenes and would otherwise overwrite the critical popup.
        /// </summary>
        void ShowQueuedEncounterIfPossible()
        {
            if (_queuedEncounter == null || _ui == null) return;
            if (_ui.IsOpen("dialog")) return;
            if (_battle != null && _battle.IsVisible) return;

            EncounterRow row = _queuedEncounter;
            _queuedEncounter = null;

            List<EncounterOptionRow> options = _session.Encounters.GetOptions(row);
            if (options.Count > 0)
            {
                ShowOptionEncounter(row, options);
                return;
            }

            ShowDialog(
                "★ " + row.name + " ★",
                DescribeEncounterDesc(row) + "\n" + DescribeEncounterEffect(row),
                "接受机缘", () => { _session.AcceptEncounter(); RefreshAll(); },
                "稍后再说", () => { _session.DeclineEncounter(); RefreshAll(); },
                autoAcceptSeconds: 10f);
        }

        /// <summary>
        /// Multi-option encounter: DialogPanel takes at most 3 buttons, so this uses "Option 1 / Option 2 / Later",
        /// with no auto-accept (a decision event should not be chosen by a countdown).
        /// </summary>
        void ShowOptionEncounter(EncounterRow row, List<EncounterOptionRow> options)
        {
            var buttons = new List<EncounterOptionRow>(2);
            var message = new System.Text.StringBuilder(DescribeEncounterDesc(row));

            foreach (EncounterOptionRow option in options)
            {
                if (option == null || buttons.Count >= 2) continue;

                buttons.Add(option);
                message.Append('\n').Append("· ").Append(option.label);
                if (!string.IsNullOrEmpty(option.desc)) message.Append("：").Append(option.desc);

                if (!string.IsNullOrEmpty(option.costId))
                {
                    if (option.costPercent > 0)
                    {
                        message.Append("（消耗 当前").Append(CurrencyName(option.costId))
                            .Append(' ').Append((option.costPercent * 100).ToString("0")).Append("%）");
                    }
                    else
                    {
                        BigNumber cost = option.costTimeSeconds > 0
                            ? _session.GetPerSecRate(option.costId) * new BigNumber(option.costTimeSeconds)
                            : new BigNumber(option.costCount);
                        if (!cost.IsZero)
                            message.Append("（消耗 ").Append(CurrencyName(option.costId))
                                .Append(' ').Append(NumberFormatter.Format(cost.Rounded(), 0)).Append('）');
                    }
                }

                if (option.successChance > 0 && option.successChance < 1)
                {
                    message.Append("（成功率 ").Append((option.successChance * 100).ToString("0")).Append("%）");
                }
                else if (option.kind == EncounterKinds.Combat)
                {
                    BattleOutcome preview = _session.PreviewEncounterCombat(option);
                    message.Append("（").Append(preview.GetChanceHint()).Append("）");
                }

                if (!string.IsNullOrEmpty(option.failPenaltyId))
                {
                    BigNumber penalty = option.failPenaltyTimeSeconds > 0
                        ? _session.GetPerSecRate(option.failPenaltyId) * new BigNumber(option.failPenaltyTimeSeconds)
                        : new BigNumber(option.failPenaltyCount);
                    if (!penalty.IsZero)
                        message.Append("；失败损失 ").Append(CurrencyName(option.failPenaltyId))
                            .Append(' ').Append(NumberFormatter.Format(penalty.Rounded(), 0));
                }
            }

            string primaryText = buttons.Count > 0 ? buttons[0].label : "接受";
            System.Action onPrimary = buttons.Count > 0 ? (System.Action)(() => AcceptEncounterOption(buttons[0])) : null;

            string secondaryText = buttons.Count > 1 ? buttons[1].label : null;
            System.Action onSecondary = buttons.Count > 1 ? (System.Action)(() => AcceptEncounterOption(buttons[1])) : null;

            ShowDialog(
                "★ " + row.name + " ★",
                message.ToString(),
                primaryText, onPrimary,
                secondaryText, onSecondary,
                "稍后再说", () => { _session.DeclineEncounter(); RefreshAll(); },
                autoAcceptSeconds: 0f);
        }

        void AcceptEncounterOption(EncounterOptionRow option)
        {
            if (option == null) return;

            if (!_session.AcceptEncounterOption(option.id))
            {
                ShowDialog("机缘未成", "资源不足，无法承担这次抉择的代价。", "确定", null);
                return;
            }

            if (_session.LastEncounterOptionWasRisky)
                ShowEncounterOptionResult(option);

            RefreshAll();
        }

        /// <summary>Outcome popup for a risk/combat option: success or failure, with combat TTK when applicable.</summary>
        void ShowEncounterOptionResult(EncounterOptionRow option)
        {
            bool success = _session.LastEncounterOptionSucceeded;
            string title = success ? "机缘已成" : "机缘未成";
            BattleOutcome? outcome = _session.LastEncounterCombatOutcome;

            string body;
            if (outcome.HasValue)
            {
                BattleOutcome battle = outcome.Value;
                body = success
                    ? "你击败了「" + option.label + "」。\n击杀用时 " + battle.TimeToKill.ToString("0.0")
                      + " 秒（限时 " + battle.TimeLimit.ToString("0") + " 秒）"
                    : "你不敌「" + option.label + "」。\n"
                      + (string.IsNullOrEmpty(option.failDesc) ? "你负伤退走。" : option.failDesc);
            }
            else
            {
                body = success
                    ? "道心通明，机缘已成。"
                    : (string.IsNullOrEmpty(option.failDesc) ? "付出未能收回。" : option.failDesc);
            }

            ShowDialog(title, body, "确定", null);
        }

        // ---------------- Settings ----------------

        List<ActionListPanel.RowModel> BuildSettingsRows()
        {
            var rows = new List<ActionListPanel.RowModel>();
            SettingsData settings = _session.Save.settings;

            rows.Add(new ActionListPanel.RowModel
            {
                Name = "背景音乐",
                Extra = settings.bgmOn ? "开" : "关",
                Desc = "关闭后洞府与战斗的循环背景音乐静音，不影响音效",
                Cost = "当前：" + (settings.bgmOn ? "开" : "关"),
                PrimaryText = settings.bgmOn ? "关闭" : "开启",
                PrimaryEnabled = true,
                OnPrimary = () => { ToggleBgm(); RefreshAll(); }
            });

            rows.Add(new ActionListPanel.RowModel
            {
                Name = "音效",
                Extra = settings.sfxOn ? "开" : "关",
                Desc = "关闭后点击、突破、战斗等一次性音效静音，不影响背景音乐",
                Cost = "当前：" + (settings.sfxOn ? "开" : "关"),
                PrimaryText = settings.sfxOn ? "关闭" : "开启",
                PrimaryEnabled = true,
                OnPrimary = () => { ToggleSfx(); RefreshAll(); }
            });

            rows.Add(new ActionListPanel.RowModel
            {
                Name = "暴击震屏",
                Extra = settings.vibrationOn ? "开" : "关",
                Desc = "暴击时整屏轻晃；关闭后只保留光环与飘字",
                Cost = "当前：" + (settings.vibrationOn ? "开" : "关"),
                PrimaryText = settings.vibrationOn ? "关闭" : "开启",
                PrimaryEnabled = true,
                OnPrimary = () => { ToggleScreenShake(); RefreshAll(); }
            });

            rows.Add(new ActionListPanel.RowModel
            {
                Name = "粒子特效",
                Extra = settings.particlesOn ? "开" : "关",
                Desc = "人物周身的金尘与灵石尘；关闭后只影响粒子，不影响打坐收益",
                Cost = "当前：" + (settings.particlesOn ? "开" : "关"),
                PrimaryText = settings.particlesOn ? "关闭" : "开启",
                PrimaryEnabled = true,
                OnPrimary = () => { ToggleParticles(); RefreshAll(); }
            });

            rows.Add(new ActionListPanel.RowModel
            {
                Name = "立即存档",
                Extra = "手动",
                Desc = "把当前进度写进本地存档；切后台、退出时也会自动存",
                Cost = "自动存档间隔 30 秒",
                PrimaryText = "保存",
                PrimaryEnabled = true,
                OnPrimary = SaveNow
            });

            rows.Add(new ActionListPanel.RowModel
            {
                Name = "清空存档",
                Extra = "危险",
                Desc = "删除本地存档并重新开始：境界、灵石、图鉴、任务进度全部消失",
                Cost = "不可恢复",
                PrimaryText = "清空",
                PrimaryEnabled = true,
                OnPrimary = ConfirmWipeSave
            });

            return rows;
        }

        string BuildSettingsFooter()
            => "平台：" + (_platform != null ? _platform.Name : "未知") + " · 设置修改后立刻落盘";

        void ToggleBgm()
        {
            SettingsData settings = _session.Save.settings;
            settings.bgmOn = !settings.bgmOn;
            settings.soundOn = settings.bgmOn && settings.sfxOn;
            GameAudio.SetBgmEnabled(settings.bgmOn);
            PersistSettings();
        }

        void ToggleSfx()
        {
            SettingsData settings = _session.Save.settings;
            settings.sfxOn = !settings.sfxOn;
            settings.soundOn = settings.bgmOn && settings.sfxOn;
            GameAudio.SetSfxEnabled(settings.sfxOn);
            PersistSettings();
        }

        void ToggleScreenShake()
        {
            SettingsData settings = _session.Save.settings;
            settings.vibrationOn = !settings.vibrationOn;
            if (_tapVfx != null) _tapVfx.SetShakeEnabled(settings.vibrationOn);
            PersistSettings();
        }

        void ToggleParticles()
        {
            SettingsData settings = _session.Save.settings;
            settings.particlesOn = !settings.particlesOn;
            if (_moteVfx != null) _moteVfx.SetParticlesEnabled(settings.particlesOn);
            if (!settings.particlesOn)
            {
                // 在飞粒子被回收时回调已释放过一部分，剩余 pending 必须一次性入账，否则顶部数字会停在旧值。
                _pendingCultivation = BigNumber.Zero;
                _pendingStone = BigNumber.Zero;
                Refresh();
            }
            PersistSettings();
        }

        /// <summary>Settings changes are saved immediately but show no "saved" toast — popping one on every toggle would be noisy.</summary>
        void PersistSettings()
        {
            if (bootstrap != null) bootstrap.Save();
        }

        void SaveNow()
        {
            PersistSettings();
            ShowDialog("已保存", "当前进度已写入本地存档。", "确定", null);
        }

        /// <summary>Clear save: two confirmations, the second explaining the consequences to prevent accidental taps.</summary>
        void ConfirmWipeSave()
            => ShowDialog(
                "清空存档？",
                "会删除本地存档：境界、灵石、飞升次数、图鉴、任务进度全部丢失。\n\n此操作不可恢复，确定继续？",
                "继续", ConfirmWipeSaveSecond,
                "取消", null);

        void ConfirmWipeSaveSecond()
            => ShowDialog(
                "最后确认",
                "失去的进度无法找回。\n清空后会立刻重新开始一轮。",
                "确认清空", DoWipeSave,
                "我再想想", null);

        void DoWipeSave()
        {
            if (bootstrap == null) return;
            bootstrap.WipeSaveAndRestart();
        }

        /// <summary>Challenge the secret realm: a run is consumed once the challenge starts; no door choice any more (2026-12-06).</summary>
        void EnterSecretBattle(BossRow boss)
        {
            BattleOutcome? outcome = _session.ChallengeSecret(boss);
            if (outcome == null)
            {
                ShowSecretAttemptsExhausted(boss);
                return;
            }

            _pendingOutcome = outcome.Value;
            _pendingSecretBoss = boss;
            _pendingOutcomeIsSecret = true;
            _hasPendingOutcome = true;

            _ui.Close("battle");
            _battle.Begin(outcome.Value);
            _ui.Open("battle", modal: true);
        }

        /// <summary>Auto-battle: skip the battle cutscene and settle by the original rules (Normal door).</summary>
        void AutoBattleSecret(BossRow boss)
        {
            BattleOutcome? outcome = _session.ChallengeSecret(boss);
            if (outcome == null)
            {
                ShowSecretAttemptsExhausted(boss);
                return;
            }

            ShowSecretResult(outcome.Value, boss);
        }

        void ShowSecretAttemptsExhausted(BossRow boss)
        {
            double seconds = _session.Secrets.SecondsToNextAttempt(boss);
            int minutes = System.Math.Max(1, (int)System.Math.Ceiling(seconds / 60.0));
            ShowDialog("秘境", $"「{boss.name}」这一阶的次数已用完，约 {minutes} 分钟后恢复 1 次（其它阶不受影响）", "确定", null);
        }

        void ShowSecretResult(BattleOutcome outcome, BossRow boss)
        {
            string message = outcome.Victory
                ? $"击败 {boss.name}，获得 ◆{NumberFormatter.Format(_session.LastSecretReward, 0)}"
                : $"DPS 不足，{boss.name} 逃走了";

            if (outcome.Victory && _session.LastArtifactDrop != null)
            {
                ArtifactRow drop = _session.LastArtifactDrop;
                message += $"\n获得法宝：{drop.name}";
                message += DescribeArtifactInstance(_session.LastArtifactInstance, drop);
            }

            if (outcome.Victory && _session.LastSkillDrop != null)
            {
                SkillRow skill = _session.LastSkillDrop;
                int tier = System.Math.Clamp(skill.quality, 1, 4);
                message += $"\n获得功法：{skill.name}（{SkillLoadoutSystem.QualityNames[tier]}）";
            }

            if (outcome.Victory && _session.LastHerbDrop.HasDrop)
            {
                message += $"\n获得草药：{_session.LastHerbDrop.Herb.name} ×{_session.LastHerbDrop.Count}";
            }

            ShowDialog(outcome.Victory ? "秘境通关" : "秘境失败", message, "确定", null);

            RefreshAll();
        }
        /// <summary>Artifact acquisition popup text: tier / main stat / affixes (T9; tier values come from the ArtifactAffixTier table, never hardcoded).</summary>
        string DescribeArtifactInstance(ArtifactInstanceSave inst, ArtifactRow row)
        {
            if (row == null) return string.Empty;

            int tier = System.Math.Clamp(row.qualityTier, 1, 4);
            string mainValue = IsArtifactCritStat(row.mainStatId)
                ? "+" + row.mainCritChance.ToString("0.#") + "%"
                : "+" + row.mainPercent.ToString("0.#") + "%";
            string text = $"\n品级：{SkillLoadoutSystem.QualityNames[tier]} · 主属性 {StatIds.DisplayName(row.mainStatId)} {mainValue}";

            if (inst == null || inst.affixes == null || inst.affixes.Count == 0)
                return text + "\n词条：无（可作融合素材）";

            text += "\n词条：";
            for (int i = 0; i < inst.affixes.Count; i++)
            {
                ArtifactAffixSave affix = inst.affixes[i];
                if (affix == null || string.IsNullOrEmpty(affix.statId)) continue;

                AffixTierRow tierRow = FindArtifactAffixTier(affix.tier);
                string tierName = tierRow != null && !string.IsNullOrEmpty(tierRow.name) ? tierRow.name : "普通";
                string value = tierRow == null
                    ? "?"
                    : (IsArtifactCritStat(affix.statId)
                        ? "+" + tierRow.critChancePercent.ToString("0.#") + "%"
                        : "+" + tierRow.percentBonus.ToString("0.#") + "%");
                if (i > 0) text += " / ";
                text += $"{StatIds.DisplayName(affix.statId)} {value}（{tierName}）";
            }

            return text;
        }

        static bool IsArtifactCritStat(string statId)
            => statId == StatIds.CultivationCritChance || statId == StatIds.SpiritStoneCritChance;

        AffixTierRow FindArtifactAffixTier(int tier)
        {
            if (_session.Configs.ArtifactAffixTiers == null) return null;
            foreach (AffixTierRow row in _session.Configs.ArtifactAffixTiers.Rows)
            {
                if (row != null && row.tier == tier) return row;
            }
            return null;
        }

        /// <summary>Manual challenge: same cutscene pipeline as tribulation / secret realm — the outcome is decided before entering; the battle screen only plays it.</summary>
        void ChallengeTower()
        {
            BattleOutcome? outcome = _session.ChallengeTower();
            if (outcome == null)
            {
                ShowTowerChallengesExhausted();
                return;
            }

            _towerLastFightWasAuto = false;
            _pendingOutcome = outcome.Value;
            _pendingOutcomeIsTower = true;
            _hasPendingOutcome = true;

            _ui.Close("battle");
            _battle.Begin(outcome.Value);
            _ui.Open("battle", modal: true);
        }

        /// <summary>Auto-battle: skip the cutscene and settle directly; run count and reward rules are identical.</summary>
        void AutoBattleTower()
        {
            BattleOutcome? outcome = _session.ChallengeTower();
            if (outcome == null)
            {
                ShowTowerChallengesExhausted();
                return;
            }

            _towerLastFightWasAuto = true;
            ShowTowerResult(outcome.Value);
        }

        void ShowTowerChallengesExhausted()
        {
            ShowDialog("镇妖塔", $"今日挑战次数已用完（{_session.Tower.DailyChallengeLimit}/天），明天再来", "确定", null);
        }

        void ShowTowerResult(BattleOutcome outcome)
        {
            if (outcome.Victory)
            {
                string chestLine = !_session.Tower.LastChestReward.IsZero
                    ? $"\n里程碑宝箱：◆{NumberFormatter.Format(_session.Tower.LastChestReward, 0)}"
                    : string.Empty;

                // Next floor: reuse the challenge mode just used (manual -> battle screen again, auto -> instant settle).
                System.Action nextFloor = _towerLastFightWasAuto ? (System.Action)AutoBattleTower : ChallengeTower;

                ShowDialog(
                    "镇妖塔通关",
                    $"通关第 {_session.Tower.ClearedFloor} 层{chestLine}\n当前里程碑：+{_session.Tower.MilestoneBonusPercent * 100:0.#}% 战力",
                    "下一关", nextFloor,
                    "关闭", null);
            }
            else
            {
                ShowDialog(
                    "镇妖塔失败",
                    "战力不足，先提升功法/法宝再来",
                    "确定", null);
            }

            RefreshAll();
        }

        void SweepTower()
        {
            BigNumber reward = _session.SweepTower();
            ShowDialog("扫荡完成", $"获得 ◆{NumberFormatter.Format(reward, 0)}", "确定", null);
            RefreshAll();
        }

        void RefreshAll()
        {
            Refresh();
            for (int i = 0; i < _actionPanels.Count; i++)
            {
                if (_actionPanels[i].IsVisible) _actionPanels[i].Refresh();
            }
            for (int i = 0; i < _tabbedPanels.Count; i++)
            {
                if (_tabbedPanels[i].IsVisible) _tabbedPanels[i].Refresh();
            }
            if (_questPanel != null && _questPanel.IsVisible) _questPanel.Refresh();
        }

        void CreateDialog()
        {
            if (dialogPanelTemplate == null || _overlay == null) return;

            VisualElement element = dialogPanelTemplate.Instantiate();
            StretchFullScreen(element);
            _overlay.Add(element);

            _dialog = new DialogPanel("dialog", element);
            _dialog.CloseRequested += () => _ui.Close("dialog");
            _ui.Register(_dialog);
        }

        /// <summary>Unified popup entry: close first (if open) then open, so consecutive popups do not bleed state.</summary>
        void ShowDialog(string title, string message, string primaryText, System.Action onPrimary,
            string secondaryText = null, System.Action onSecondary = null,
            string extraText = null, System.Action onExtra = null, float autoAcceptSeconds = 0f,
            string variantClass = null)
        {
            if (_dialog == null) return;

            _ui.Close("dialog");
            _dialog.Show(title, message, primaryText, onPrimary, secondaryText, onSecondary, extraText, onExtra, autoAcceptSeconds, variantClass);
            _ui.Open("dialog", modal: true);
        }

        /// <summary>Three-tier growth title (the index is the 1/2/3 type in config).</summary>
        static readonly string[] GrowthGroupTitles = { string.Empty, "自动产出", "点击产出", "暴击概率" };

        void CreateUpgradePanel(string panelId, string title, List<string> upgradeIds,
            string primaryText = null, string secondaryText = null, Action onSecondary = null,
            Func<string, int> groupOf = null, string[] groupTitles = null)
        {
            if (upgradePanelTemplate == null || _overlay == null) return;

            VisualElement element = upgradePanelTemplate.Instantiate();
            // Attach panel-bg-{id} to the panel root: USS can give a dedicated background skin (same rule as CreateActionPanel).
            element.AddToClassList("panel-bg-" + panelId);
            StretchFullScreen(element);
            _overlay.Add(element);
            RegisterSheetRoot(panelId, element);

            var panel = new UpgradePanel(panelId, title, _session, element, upgradeIds, DescribeUpgrade,
                primaryText, null, upgradeRowTemplate, groupOf, groupTitles, secondaryText, onSecondary);
            panel.CloseRequested += () => ClosePanelRequested(panelId);

            _ui.Register(panel);
            _upgradablePanels.Add(panel);
        }

        /// <summary>Skill pavilion panel (skills v2): reuses the generic panel shell; content (three slots + library) is built at runtime by SkillPanel.</summary>
        void CreateSkillPanel()
        {
            if (upgradePanelTemplate == null || _overlay == null) return;

            VisualElement element = upgradePanelTemplate.Instantiate();
            element.AddToClassList("panel-bg-skill");
            StretchFullScreen(element);
            _overlay.Add(element);
            RegisterSheetRoot("skill", element);

            _skillPanel = new SkillPanel("skill", "功法阁", _session, element);
            _skillPanel.CloseRequested += () => ClosePanelRequested("skill");

            _ui.Register(_skillPanel);
        }

        /// <summary>Artifact panel (T9): 3 equipped slots + inventory grid + detail / fuse overlay (bottom drawer form).</summary>
        void CreateArtifactPanel()
        {
            if (upgradePanelTemplate == null || _overlay == null) return;

            VisualElement element = upgradePanelTemplate.Instantiate();
            element.AddToClassList("panel-bg-artifact");
            StretchFullScreen(element);
            _overlay.Add(element);
            RegisterSheetRoot("artifact", element);

            _artifactPanel = new ArtifactPanel("artifact", "本命法宝", _session, element);
            _artifactPanel.CloseRequested += () => ClosePanelRequested("artifact");
            // Only salvage (decompose) still uses the global dialog; fuse confirm / result are rendered inside
            // the artifact drawer with the same artifact-detail shell as the info card.
            _artifactPanel.DialogRequested += (title, message, buttonText, onButton) =>
                ShowDialog(title, message, string.IsNullOrEmpty(buttonText) ? "确定" : buttonText, onButton);

            _ui.Register(_artifactPanel);
        }

        /// <summary>Market panel (Docs/09): reuses the generic panel shell; the four tab contents are built at runtime by MarketPanel.</summary>
        void CreateMarketPanel()
        {
            if (upgradePanelTemplate == null || _overlay == null) return;

            VisualElement element = upgradePanelTemplate.Instantiate();
            element.AddToClassList("panel-bg-shop");
            StretchFullScreen(element);
            _overlay.Add(element);
            RegisterSheetRoot("shop", element);

            _marketPanel = new MarketPanel("shop", "坊市", _session, element);
            _marketPanel.CloseRequested += () => ClosePanelRequested("shop");
            _marketPanel.DialogRequested += (title, message, buttonText, onButton) =>
                ShowDialog(title, message, string.IsNullOrEmpty(buttonText) ? "确定" : buttonText, onButton);

            _ui.Register(_marketPanel);
        }

        int SkillGroup(string upgradeId)
            => _session.Configs.Skills.TryGet(upgradeId, out SkillRow row) ? row.skillType : 0;

        int BuildingGroup(string upgradeId)
            => _session.Configs.Buildings.TryGet(upgradeId, out BuildingRow row) ? row.buildingType : 0;

        /// <summary>Turn a config row into one plain sentence for the card's second line (design 2.1~2.3).</summary>
        string DescribeUpgrade(string upgradeId)
        {
            if (_session.Configs.Skills.TryGet(upgradeId, out SkillRow skill))
            {
                string per = skill.effectKind == 2
                    ? $"+{skill.effectValuePerLevel * 100:0.#}%"
                    : $"+{skill.effectValuePerLevel:0.##}";
                return $"{StatIds.DisplayName(skill.effectStatId)} 每级 {per}";
            }

            if (_session.Configs.Buildings.TryGet(upgradeId, out BuildingRow building))
            {
                string per = building.effectKind == 2
                    ? $"+{building.valuePerLevel * 100:0.#}%"
                    : $"+{building.valuePerLevel:0.##}";
                return $"{StatIds.DisplayName(building.statId)} 每级 {per}";
            }

            // Artifacts no longer use upgrade definitions (T1); DescribeUpgrade never receives an artifact id.

            return string.Empty;
        }

        List<string> CollectSkillIds()
        {
            var ids = new List<string>(_session.Configs.Skills.Count);
            foreach (var row in _session.Configs.Skills.Rows) ids.Add(row.id);
            return ids;
        }

        List<string> CollectBuildingIds()
        {
            var ids = new List<string>(_session.Configs.Buildings.Count);
            foreach (var row in _session.Configs.Buildings.Rows) ids.Add(row.id);
            return ids;
        }

        List<string> CollectArtifactIds()
        {
            var ids = new List<string>(_session.Configs.Artifacts.Count);
            foreach (var row in _session.Configs.Artifacts.Rows) ids.Add(row.id);
            return ids;
        }

        void CreatePlaceholder(string panelId, string title, string message)
        {
            if (placeholderPanelTemplate == null || _overlay == null) return;

            VisualElement element = placeholderPanelTemplate.Instantiate();
            StretchFullScreen(element);
            _overlay.Add(element);

            var panel = new SimplePanel(panelId, title, message, element);
            panel.CloseRequested += () => _ui.Close(panelId);

            _ui.Register(panel);
        }

        void BindNavigation()
        {
            // Entries with a realm gate go through OpenFeature: show "requires X realm" instead of opening an empty panel.
            // Gates (Realm.csv unlockFeatures): gongfa / cave / artifact / secret = from the start, tower = Foundation Establishment.
            Bind("nav-cave", () => OpenFeature("dongfu", "cave", () => CompleteGuideStep(GuideStepUpgrade)));
            Bind("nav-skill", () => OpenFeature("gongfa", "skill", () => CompleteGuideStep(GuideStepSkill)));
            Bind("nav-artifact", () => OpenFeature("artifact", "artifact", () => CompleteGuideStep(GuideStepArtifact)));
            Bind("nav-pill", () => { Open("pill"); CompleteGuideStep(GuideStepPill); });
            // Market re-attached: 4x price as an emergency channel (restore the entry once herbs are differentiated, checklist 07 D6).
            Bind("nav-shop", () => { Open("shop"); CompleteGuideStep(GuideStepMarket); });
            Bind("nav-ascension", () => Open("ascension"));
            Bind("nav-quest", () => Open("quest"));
            Bind("nav-encounter", () => Open("encounter"));
            Bind("nav-secret", () => OpenFeature("secret", "secret", () => CompleteGuideStep(GuideStepSecret)));
            Bind("nav-tower", () => OpenFeature("tower", "tower"));

            Bind("realm-button", () => Open("codex"));
            Bind("settings-button", () => Open("settings"));
            Bind("ad-test-button", ShowAdReward);

            if (_tapButton != null) _tapButton.clicked += OnTapClicked;
            if (_breakthroughButton != null) _breakthroughButton.clicked += OnBreakthroughClicked;
            if (_autoButton != null) _autoButton.clicked += OnAutoToggled;
        }

        /// <summary>
        /// Realm-gated entry: show a hint when locked (no empty panel), open normally once unlocked.
        /// Gates come from Realm.csv unlockFeatures (gongfa/dongfu/artifact = start / secret = Spirit Transformation / tower = Void Refining).
        /// </summary>
        void OpenFeature(string featureId, string panelId, System.Action onOpened = null)
        {
            if (_session == null) return;

            if (!_session.Unlocks.IsUnlocked(featureId))
            {
                string realmName = _session.Realms.GetFeatureUnlockRealmName(featureId);
                string hint = string.IsNullOrEmpty(realmName)
                    ? "此功能尚未开放。"
                    : "此功能需达到「" + realmName + "」境界后开放。";

                ShowDialog("尚未开放", hint + "\n当前境界：" + _session.Realms.DisplayName, "知道了", null);
                return;
            }

            Open(panelId);
            onOpened?.Invoke();
        }

        void Bind(string buttonName, System.Action action)
        {
            if (_overlay == null) return;
            var button = _document.rootVisualElement.Q<Button>(buttonName);
            if (button != null) button.clicked += () => action();
        }

        // 任务 / 奇遇 / 秘境 / 镇妖塔 / 设置：主界面侧栏入口。它们在 overlay 之下，
        // 面板打开后会被面板层盖住，ClickEvent 根本到不了按钮，所以按指针位置补一层点击音。
        static readonly string[] SideNavSfxNames =
            { "nav-quest", "nav-encounter", "nav-secret", "nav-tower", "settings-button" };

        /// <summary>
        /// 按钮音统一收口：整棵 UI 树只挂一个捕获阶段监听，所有面板（含运行时新建的按钮）都覆盖，
        /// 不用在每个面板里逐个写 PlaySfx。打坐按钮自带收益音，这里跳过以免叠两层。
        /// </summary>
        void InstallButtonSfx(VisualElement root)
        {
            // 音效挂在 PointerDown 而不是 ClickEvent：任务/奇遇/秘境的行按钮按下后会立刻刷新面板，
            // ClickEvent 还没来得及冒泡到根节点，按钮就可能已经被重建，声音就丢了。
            root.RegisterCallback<PointerDownEvent>(evt =>
            {
                if (evt.button != 0) return;

                var target = evt.target as VisualElement;
                var button = target as Button ?? target?.GetFirstAncestorOfType<Button>();
                if (button != null)
                {
                    SfxId id = ResolveButtonSfx(button);
                    if (id != SfxId.None) GameAudio.PlaySfx(id);
                    return;
                }

                // 侧栏五个入口被面板盖住时点击落在面板上，按指针位置兜底补音。
                Vector2 position = evt.position;
                if (!IsSideNavHit(root, position)) return;
                var picked = root.panel?.Pick(position);
                var pickedButton = picked as Button ?? picked?.GetFirstAncestorOfType<Button>();
                if (pickedButton != null) return;
                GameAudio.PlaySfx(SfxId.UiClick);
            }, TrickleDown.TrickleDown);
        }

        static bool IsSideNavHit(VisualElement root, Vector2 position)
        {
            for (int i = 0; i < SideNavSfxNames.Length; i++)
            {
                var button = root.Q<Button>(SideNavSfxNames[i]);
                if (button != null && button.worldBound.Contains(position)) return true;
            }
            return false;
        }

        static SfxId ResolveButtonSfx(Button button)
        {
            string name = button.name ?? string.Empty;

            // 打坐点击每次都播 TapGain，再叠点击音会糊成一片
            if (name.IndexOf("tap", System.StringComparison.OrdinalIgnoreCase) >= 0) return SfxId.None;

            // 奇遇 / 秘境 / 镇妖塔 / 设置四个入口及其面板退出按钮，统一用底栏同款点击采样。
            if (UsesBottomMenuSample(button, name)) return SfxId.UiClick;

            if (button.ClassListContains("dialog-primary")) return SfxId.UiConfirm;
            if (button.ClassListContains("dialog-secondary") || button.ClassListContains("dialog-extra")) return SfxId.UiCancel;

            if (ContainsAny(name, "back", "close", "exit", "cancel", "return")) return SfxId.UiBack;
            return SfxId.UiClick;
        }

        static bool UsesBottomMenuSample(Button button, string name)
        {
            switch (name)
            {
                case "nav-encounter":
                case "nav-secret":
                case "nav-tower":
                case "settings-button":
                case "battle-exit":
                    return true;
            }

            if (name != "panel-close" && name != "panel-back") return false;
            // 这四块面板共用一个关闭按钮模板，只能靠面板根上的 panel-bg-{id} 区分。
            for (VisualElement e = button.parent; e != null; e = e.parent)
            {
                if (e.ClassListContains("panel-bg-encounter") ||
                    e.ClassListContains("panel-bg-secret") ||
                    e.ClassListContains("panel-bg-tower") ||
                    e.ClassListContains("panel-bg-settings"))
                    return true;
            }
            return false;
        }

        static bool ContainsAny(string value, params string[] keys)
        {
            for (int i = 0; i < keys.Length; i++)
                if (value.IndexOf(keys[i], System.StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        void Open(string panelId)
        {
            if (_ui == null || !_ui.IsRegistered(panelId)) return;
            // The six bottom entries use pop-up / switch / retract semantics; all other entries stay full-screen modal.
            if (IsSheetPanel(panelId)) ToggleSheet(panelId);
            else _ui.Open(panelId, modal: true);
        }

        /// <summary>Debug: open a panel directly from code (for screenshots / verification during development; does not affect normal flow).</summary>
        public void DebugOpenPanel(string panelId) => Open(panelId);

        /// <summary>Debug: switch a tabbed panel to tab N (0-based).</summary>
        public void DebugSelectTab(string panelId, int tabIndex)
        {
            for (int i = 0; i < _tabbedPanels.Count; i++)
            {
                if (_tabbedPanels[i].Id != panelId) continue;
                _tabbedPanels[i].SelectTab(tabIndex);
                return;
            }
        }

        /// <summary>Debug: close all panels and popups.</summary>
        public void DebugCloseAll() => _ui?.CloseAll();

        // ---------------- Bottom pop-up menu (six bottom entries) ----------------

        void RegisterSheetRoot(string panelId, VisualElement element)
        {
            if (!IsSheetPanel(panelId) || element == null) return;
            _sheetRoots[panelId] = element;
            // Attach only a translate transition; open / close animation uses inline durations to control teleport vs slide.
            element.style.transitionProperty = new List<StylePropertyName> { new StylePropertyName("translate") };
            // The wrapper dims the screen (USS .panel-bottom-sheet); clicking empty wrapper space (outside the drawer) retracts the current menu.
            element.AddToClassList("panel-bottom-sheet");
            element.RegisterCallback<PointerDownEvent>(evt =>
            {
                var drawer = element.Q("panel-root");
                if (evt.target is VisualElement tapped && drawer != null && drawer.Contains(tapped)) return;
                CollapseSheet(panelId);
            });
        }

        VisualElement SheetRoot(string panelId)
            => _sheetRoots.TryGetValue(panelId, out var element) ? element : null;

        static bool IsSheetPanel(string panelId) => Array.IndexOf(SheetPanelIds, panelId) >= 0;

        /// <summary>Bottom entry semantics: closed -> slide up; open -> slide down; retracting -> slide back open.</summary>
        void ToggleSheet(string panelId)
        {
            if (_ui.IsOpen(panelId))
            {
                if (_closingSheetId == panelId) ReopenClosingSheet(panelId);
                else CollapseSheet(panelId);
                return;
            }

            // Switch semantics: retract other bottom menus and open full-screen panels first (otherwise the sheet is hidden underneath).
            CloseOtherSheets(panelId);
            CloseOpenNavModals();

            _ui.Open(panelId, modal: true);
            PlaySheetEnter(panelId);
        }

        void CloseOtherSheets(string exceptId)
        {
            foreach (string id in SheetPanelIds)
            {
                if (id == exceptId) continue;
                if (_closingSheetId == id) FinishSheetClose(id);
                else if (_ui.IsOpen(id)) _ui.Close(id);
            }
        }

        void CloseOpenNavModals()
        {
            foreach (string id in NavModalPanelIds)
            {
                if (_ui.IsOpen(id)) _ui.Close(id);
            }
        }

        /// <summary>Pin the sheet's bottom edge to the bottom bar's top edge: covers the whole area above the bar so content is not hidden. Returns the sheet height (-1 = not measured).</summary>
        float FitSheetAboveBar(VisualElement element)
        {
            if (_overlay == null || _bottomBar == null) return -1f;
            Rect overlayBounds = _overlay.worldBound;
            if (overlayBounds.width <= 1f || overlayBounds.height <= 1f) return -1f;

            // The wrapper must be absolutely positioned first, otherwise inline top/height are ignored and the panel stays pinned to the physical screen bottom (drifts across devices).
            element.style.position = Position.Absolute;
            element.style.left = 0f;
            element.style.right = 0f;

            // Overlay and bottom bar share the same tree with no scaling transform, so worldBound uses the same space; just subtract.
            float height = Mathf.Max(120f, _bottomBar.worldBound.yMin - overlayBounds.yMin);

            element.style.top = 0f;
            element.style.height = height;
            element.style.bottom = StyleKeyword.Null; // 撤掉全屏钉底，避免与 top/height 过约束
            return height;
        }

        void PlaySheetEnter(string panelId)
        {
            VisualElement element = SheetRoot(panelId);
            if (element == null) return;

            float sheetHeight = FitSheetAboveBar(element);
            _openSheetId = panelId;

            // Teleport below the screen with the transition off first, then enable it next frame to slide up (avoids a visible initial slide-down).
            float offY = sheetHeight > 0f ? sheetHeight + 60f : SheetOffscreenY;
            SetTransitionDuration(element, 0f);
            element.style.translate = new Translate(0f, offY);
            element.schedule.Execute(() =>
            {
                if (_openSheetId != panelId || !_ui.IsOpen(panelId)) return;
                SetTransitionDuration(element, SheetEnterSeconds);
                element.style.translate = new Translate(0f, 0f);
            }).StartingIn(16);
        }

        void CollapseSheet(string panelId)
        {
            if (!_ui.IsOpen(panelId)) return;
            if (_closingSheetId == panelId) return;

            VisualElement element = SheetRoot(panelId);
            if (element == null || element.layout.height <= 1f)
            {
                FinishSheetClose(panelId);
                return;
            }

            _openSheetId = null;
            _closingSheetId = panelId;
            SetTransitionDuration(element, SheetExitSeconds);
            element.style.translate = new Translate(0f, element.layout.height + 40f);
            _sheetCloseSchedule = element.schedule
                .Execute(() => FinishSheetClose(panelId))
                .StartingIn((long)(SheetExitSeconds * 1000) + 30);
        }

        /// <summary>Tap the same button while retracting: cancel the retract and slide back to open.</summary>
        void ReopenClosingSheet(string panelId)
        {
            if (_sheetCloseSchedule != null)
            {
                _sheetCloseSchedule.Pause();
                _sheetCloseSchedule = null;
            }
            _closingSheetId = null;
            _openSheetId = panelId;

            VisualElement element = SheetRoot(panelId);
            if (element == null) return;
            SetTransitionDuration(element, SheetEnterSeconds);
            element.style.translate = new Translate(0f, 0f);
        }

        void FinishSheetClose(string panelId)
        {
            if (_sheetCloseSchedule != null)
            {
                _sheetCloseSchedule.Pause();
                _sheetCloseSchedule = null;
            }
            if (_closingSheetId == panelId) _closingSheetId = null;
            if (_openSheetId == panelId) _openSheetId = null;

            VisualElement element = SheetRoot(panelId);
            if (element != null)
            {
                // Reset the transition and offset so the next open can teleport below the screen without animation.
                SetTransitionDuration(element, 0f);
                element.style.translate = new Translate(0f, 0f);
            }
            _ui.Close(panelId);
        }

        /// <summary>Unified exit for panel close / back buttons: bottom menus slide down, other panels close directly.</summary>
        void ClosePanelRequested(string panelId)
        {
            if (IsSheetPanel(panelId) && _ui.IsOpen(panelId)) CollapseSheet(panelId);
            else _ui.Close(panelId);
        }

        /// <summary>Panel-stack backstop: every path that toggles a sheet (including DebugCloseAll) keeps the animation state in sync.</summary>
        void OnPanelStateChanged(PanelStateChanged change)
        {
            if (!IsSheetPanel(change.PanelId)) return;

            if (change.IsOpen)
            {
                _openSheetId = change.PanelId;
                return;
            }

            if (_openSheetId == change.PanelId) _openSheetId = null;
            if (_closingSheetId == change.PanelId)
            {
                _closingSheetId = null;
                if (_sheetCloseSchedule != null)
                {
                    _sheetCloseSchedule.Pause();
                    _sheetCloseSchedule = null;
                }
            }
        }

        static void SetTransitionDuration(VisualElement element, float seconds)
            => element.style.transitionDuration = new List<TimeValue> { new TimeValue(seconds, TimeUnit.Second) };

        /// <summary>
        /// 「看广告加成」按钮与设置按钮（系统按钮）同层、同一行左右对称：用 worldBound 换算到按钮父级
        /// 坐标，避免 screen 内边距/安全区在不同机型上错位。布局未就绪（worldBound 为 0）时跳过，
        /// 保留 USS .ad-test-button 的兜底位置。
        /// </summary>
        void UpdateAdButtonPosition()
        {
            if (_adBonusButton == null || _settingsButton == null) return;

            VisualElement parent = _adBonusButton.parent;
            if (parent == null) return;

            Rect parentBounds = parent.worldBound;
            Rect settingsBounds = _settingsButton.worldBound;
            if (!(parentBounds.width > 1f)) return;

            // 顶部对齐设置按钮；左侧取与右侧相同的留白（镜像），左边界计算值即父级内偏移。
            float top = settingsBounds.yMin - parentBounds.yMin;
            float left = parentBounds.xMax - settingsBounds.xMax;
            if (top < 0f) return;

            _adBonusButton.style.top = top;
            _adBonusButton.style.left = left;
        }

        /// <summary>Debug: force a specific encounter (panel Sense is random now; this stays for targeted verification).</summary>
        public void DebugTriggerEncounter(string encounterId) => _session?.TryTriggerEncounter(encounterId);

        /// <summary>Debug: show the breakthrough confirmation dialog.</summary>
        public void DebugBreakthrough() => OnBreakthroughClicked();

        /// <summary>Debug: enter the boss battle cutscene directly.</summary>
        public void DebugStartBattle()
        {
            if (_session != null && _session.CanChallengeBreakthrough) StartBreakthroughBattle();
        }

        void OnDisable()
        {
            if (_tapButton != null) _tapButton.clicked -= OnTapClicked;
            if (_breakthroughButton != null) _breakthroughButton.clicked -= OnBreakthroughClicked;
            if (_session != null) _session.Events.Unsubscribe<EncounterOffered>(OnEncounterOffered);
            if (_session != null) _session.Events.Unsubscribe<QuestAchieved>(OnQuestAchieved);
            if (_session != null) _session.AutoTapped -= OnAutoTapped;
            if (_questAchievedBanner != null) _questAchievedBanner.clicked -= OnQuestAchievedBannerClicked;
            StopQuestBannerHideTask();
            if (_moteVfx != null)
            {
                _moteVfx.SettleParticleArrived -= OnSettleParticleArrived;
                _moteVfx.CancelConverge();
            }
            // Disabling the component means particles / settlement never return, so book all pending immediately (the top number would otherwise stay too small).
            _pendingCultivation = BigNumber.Zero;
            _pendingStone = BigNumber.Zero;
        }

        void Update()
        {
            if (_session == null) return;

            float delta = UnityEngine.Time.unscaledDeltaTime;
            if (_battle != null && _battle.IsVisible) _battle.Tick(delta);

            TryShowCodexMilestone();
            ShowQueuedEncounterIfPossible();

            // Red dots refresh at 1 Hz (they walk the secret-realm boss list; no need to compute every frame).
            _badgeTimer += delta;
            if (_badgeTimer >= 1f)
            {
                _badgeTimer = 0f;
                UpdateBadges();
            }

            _refreshTimer += delta;
            if (_refreshTimer < RefreshInterval) return;

            _refreshTimer = 0f;
            Refresh();
        }

        void OnTapClicked()
        {
            GameAudio.TapGain(); // 打坐点击专属音效（玉磬叮声，短促耐听适合高频连点）
            if (_session.Stats.CultivationPerSec.IsZero) return;

            // Crit is decided by the session on every 10th tap (cultivate and mine share the counter); this only reads the result.
            BigNumber gain = _session.TapCultivate();
            BigNumber stoneGain = _session.LastTapStoneGain;

            float now = UnityEngine.Time.unscaledTime;
            _comboCount = now - _lastTapTime <= ComboWindow ? _comboCount + 1 : 1;
            _lastTapTime = now;

            // 粒子关闭时没有「飞入徽章」的回调来释放 pending，收益直接进顶部数字。
            bool particlesOn = _session.Save.settings.particlesOn;
            if (particlesOn)
            {
                _pendingCultivation = _pendingCultivation + gain;
                _pendingStone = _pendingStone + stoneGain;
            }
            if (particlesOn && _moteVfx != null && _tapGainGroup != null && _tapStoneGroup != null)
            {
                // 汇聚点抬升量随字号走（字号调大后固定 46px 会让金蓝尘穿进字里）
                float anchor = _tapVfx != null ? _tapVfx.LabelAnchorOffsetPx : 50f;
                var gold = new Vector2(_tapGainGroup.worldBound.center.x, _tapGainGroup.worldBound.center.y - anchor);
                var blue = new Vector2(_tapStoneGroup.worldBound.center.x, _tapStoneGroup.worldBound.center.y - anchor);
                _moteVfx.NotifyTap(gold, blue);
            }

            UpdateTapFeedback(gain, stoneGain, _session.LastTapCritical, _session.LastTapStoneCritical);
            // 先更新飘字文本再播特效：普通点击=点击处小涟漪；任意暴击=人物中心爆发+震屏+飘字弹出。
            if (_tapVfx != null) _tapVfx.PlayTap(_session.LastTapCritical, _session.LastTapStoneCritical);
            CompleteGuideStep(GuideStepTap);
            Refresh();
        }

        /// <summary>
        /// 广告加成期间的自动打坐：与手点共用同一套反馈——数值飘字、点击区涟漪、暴击人物中心爆发 + 震屏。
        /// 区别只有两点：涟漪固定落在打坐点击区中心（没有真实指针位置），且不播点击音效（每秒一次会连响 30 分钟）。
        /// 收益本身已由 GameSession 入账，这里只做表现。
        /// </summary>
        void OnAutoTapped(BigNumber gain, BigNumber stoneGain, bool crit, bool stoneCrit)
        {
            if (_session == null) return;

            float now = UnityEngine.Time.unscaledTime;
            _comboCount = now - _lastTapTime <= ComboWindow ? _comboCount + 1 : 1;
            _lastTapTime = now;

            // 与手点一致：只有粒子开启时才把收益挂起等飞入动画，否则顶部数字直接跳。
            bool particlesOn = _session.Save.settings.particlesOn;
            if (particlesOn)
            {
                _pendingCultivation = _pendingCultivation + gain;
                _pendingStone = _pendingStone + stoneGain;
            }
            if (particlesOn && _moteVfx != null && _tapGainGroup != null && _tapStoneGroup != null)
            {
                float anchor = _tapVfx != null ? _tapVfx.LabelAnchorOffsetPx : 50f;
                var gold = new Vector2(_tapGainGroup.worldBound.center.x, _tapGainGroup.worldBound.center.y - anchor);
                var blue = new Vector2(_tapStoneGroup.worldBound.center.x, _tapStoneGroup.worldBound.center.y - anchor);
                _moteVfx.NotifyTap(gold, blue);
            }

            UpdateTapFeedback(gain, stoneGain, crit, stoneCrit);

            if (_tapVfx != null)
            {
                Vector2? tapCenter = _tapButton != null
                    ? new Vector2(_tapButton.worldBound.center.x, _tapButton.worldBound.center.y)
                    : (Vector2?)null;
                _tapVfx.PlayTap(crit, stoneCrit, tapCenter);
            }

            Refresh();
        }

        /// <summary>
        /// Cave "mine" manual channel: production is merged into cultivate taps and the button is hidden;
        /// kept for rollback (re-attach secondaryText / onSecondary in CreatePanels).
        /// </summary>
        void OnMineClicked()
        {
            _session.TapMine();
            RefreshAll();
        }

        void UpdateTapFeedback(BigNumber gain, BigNumber stoneGain, bool crit, bool stoneCrit)
        {
            if (_tapGainLabel != null)
            {
                _tapGainLabel.text = "+" + NumberFormatter.Format(gain, 1);
                ShowTapFeedbackGroup(_tapGainGroup);
                _tapGainShownAt = UnityEngine.Time.unscaledTime;
            }

            if (_tapStoneLabel != null)
            {
                // Spirit stones centered at the same spot as cultivation: directly under it, taking no row when there is no output.
                _tapStoneLabel.text = stoneGain.IsZero
                    ? string.Empty
                    : "+" + NumberFormatter.Format(stoneGain, 1);
                if (stoneGain.IsZero) HideTapFeedbackGroup(_tapStoneGroup);
                else ShowTapFeedbackGroup(_tapStoneGroup);
            }

            if (_comboLabel != null)
            {
                if (crit && stoneCrit) _comboLabel.text = $"双暴！ 连击 x{_comboCount}";
                else if (crit || stoneCrit) _comboLabel.text = $"暴击！ 连击 x{_comboCount}";
                else if (_comboCount > 1) _comboLabel.text = $"连击 x{_comboCount}";
                else _comboLabel.text = string.Empty;
            }
        }

        /// <summary>
        /// 显示飘字组前复位上一轮动画残留：特效结束时会把 opacity 停在 0 等这里隐藏，
        /// 关掉飘字动效时也必须能正常看到数字，所以每次显示都显式归位。
        /// </summary>
        static void ShowTapFeedbackGroup(VisualElement group)
        {
            if (group == null) return;
            var s = group.style;
            s.visibility = Visibility.Visible;
            s.opacity = 1f;
            s.scale = new Scale(Vector3.one);
            s.translate = Translate.None();
        }

        static void HideTapFeedbackGroup(VisualElement group)
        {
            if (group != null) group.style.visibility = Visibility.Hidden;
        }

        void OnAutoToggled()
        {
            _session.AutoCultivate = !_session.AutoCultivate;
            Refresh();
        }

        // ---------------- Settlement arrival: accumulate numbers + pulse the badge ----------------

        /// <summary>Settlement particles fly into the top badge: release pending evenly by particles still in flight on this layer (the number jumps on Refresh) and pulse the badge.
        /// remaining = 0 means the last particle on this layer; clear the rest so pending ends at exactly zero.</summary>
        void OnSettleParticleArrived(int layer, int remaining)
        {
            if (layer == 0)
            {
                if (_pendingCultivation.IsZero) return;
                BigNumber release = remaining > 0 ? _pendingCultivation * (1.0 / (remaining + 1)) : _pendingCultivation;
                _pendingCultivation = _pendingCultivation - release;
                if (_badgeCultivation != null) StartCoroutine(PulseBadge(_badgeCultivation));
            }
            else if (layer == 2)
            {
                if (_pendingStone.IsZero) return;
                BigNumber release = remaining > 0 ? _pendingStone * (1.0 / (remaining + 1)) : _pendingStone;
                _pendingStone = _pendingStone - release;
                if (_badgeStone != null) StartCoroutine(PulseBadge(_badgeStone));
            }

            Refresh();
        }

        /// <summary>Badge bounce pulse (single-peak scale, 0.24s).</summary>
        System.Collections.IEnumerator PulseBadge(VisualElement badge)
        {
            for (float t = 0f; t < 1f;)
            {
                t += UnityEngine.Time.unscaledDeltaTime / 0.24f;
                float k = Mathf.Clamp01(t);
                float s = 1f + 0.16f * Mathf.Sin(k * Mathf.PI);
                badge.style.scale = new Scale(new Vector3(s, s, 1f));
                yield return null;
            }
            badge.style.scale = new Scale(Vector3.one);
        }

        void OnBreakthroughClicked()
        {
            // Tribulation rite (P1-4): during the healing period after a failure, tribulation cannot be retried.
            if (_session.InTribulationRecovery)
            {
                ShowDialog("天劫 · 疗伤中", $"雷创未愈，约 {_session.TribulationRecoveryRemainingSeconds:0} 秒后可再渡劫", "知道了", null);
                return;
            }

            // Breakthrough (realm): max tier + enough cultivation -> boss battle.
            if (_session.CanChallengeBreakthrough)
            {
                ShowTribulationDialog();
                return;
            }

            // Sub-realm breakthrough: probability roll; failure loses only part of the cultivation.
            if (_session.CanAttemptSubBreakthrough) ShowSubBreakthroughDialog();
        }

        // ---------------- Sub-realm breakthrough (probability; manual channel dormant, the old foundation pill is now a vitality pill) ----------------

        void ShowSubBreakthroughDialog()
        {
            RealmSystem realms = _session.Realms;

            BigNumber cost = realms.GetSubBreakthroughRequirement();
            double baseChance = realms.GetSubBreakthroughChance();
            double chance = System.Math.Min(baseChance + _session.BreakthroughBonus, _session.MaxBreakthroughChance);

            string bonusLine = _session.BreakthroughBonus > 0
                ? $"\n丹药加成：+{_session.BreakthroughBonus * 100:0}%"
                : string.Empty;

            // Pity visualization (P0-3): show the streak in the popup and state the guarantee when active.
            string pityLine = _session.IsNextSubBreakthroughGuaranteed
                ? "\n道心坚定，下次必成"
                : _session.SubBreakthroughFailStreak > 0
                    ? $"\n道心渐稳：连败 {_session.SubBreakthroughFailStreak}/{_session.SubBreakthroughPityTarget}"
                    : string.Empty;

            string message =
                $"成功率：{chance * 100:0}%" + bonusLine + pityLine + "\n" +
                $"消耗：修为 {NumberFormatter.Format(cost, 1)}\n" +
                $"失败只损失 {realms.SubBreakthroughFailLoss * 100:0}% 消耗，不掉境界";

            ShowDialog(
                $"突破 · {realms.DisplayName} → {realms.NextDisplayName}",
                message,
                "突破", DoSubBreakthrough,
                "再等等", null);
        }

        void DoSubBreakthrough()
        {
            bool success;
            if (!_session.TrySubBreakthrough(out success)) return;

            if (success)
            {
                GameAudio.PlaySfx(SfxId.BreakthroughSmall);
                CompleteGuideStep(GuideStepRealm);
                ShowDialog(
                    "突破成功",
                    $"你已晋入 {_session.Realms.DisplayName}\n" +
                    $"当前修为产出：{NumberFormatter.FormatPerSecond(_session.Stats.CultivationPerSec, 1)}",
                    "确定", null);
            }
            else
            {
                GameAudio.PlaySfx(SfxId.BreakthroughFail);
                ShowDialog(
                    "突破失败",
                    $"气机紊乱，损失部分修为（境界与层数未掉）\n当前：{_session.Realms.DisplayName}\n" +
                    "建议：先强化功法再试",
                    "确定", null);
            }

            RefreshAll();
        }

        // ---------------- Realm breakthrough (boss battle) ----------------

        void ShowTribulationDialog()
        {
            if (!_session.TryGetBreakthroughBoss(out BossRow boss)) return;

            // Breakthrough confirmation: show the computed outcome first, so players do not learn they lose only after tapping.
            BattleOutcome preview = BattleSystem.Resolve(_session.Stats.CombatPower, boss);

            string message =
                "天劫雷云已聚：胜则晋境，败则疗伤（损失 30% 修为，期内不可再渡劫）\n\n" +
                $"你的 DPS：{NumberFormatter.Format(preview.PlayerDps, 0)}\n" +
                $"Boss 血量：{NumberFormatter.Format(preview.BossHp, 0)}\n" +
                $"预估用时：{(double.IsInfinity(preview.TimeToKill) ? "∞" : preview.TimeToKill.ToString("F1"))}s / 限时 {preview.TimeLimit:F0}s\n" +
                preview.GetChanceHint();

            ShowDialog($"天劫 · {boss.name}", message, "渡劫", StartBreakthroughBattle, "再准备", null);
        }

        void StartBreakthroughBattle()
        {
            BattleOutcome outcome = _session.StartBreakthroughBattle();
            Refresh();

            _pendingOutcome = outcome;
            _hasPendingOutcome = true;

            if (_battle == null)
            {
                ShowBattleResult(outcome);
                return;
            }

            _ui.Close("battle");
            _battle.Begin(outcome);
            _ui.Open("battle", modal: true);
        }

        void OnBattlePlaybackFinished()
        {
            // May be triggered by both Tick and the exit button; dedupe with a flag.
            if (!_hasPendingOutcome) return;
            _hasPendingOutcome = false;

            _ui.Close("battle");

            if (_pendingOutcomeIsSecret)
            {
                _pendingOutcomeIsSecret = false;
                ShowSecretResult(_pendingOutcome, _pendingSecretBoss);
                return;
            }

            if (_pendingOutcomeIsTower)
            {
                _pendingOutcomeIsTower = false;
                ShowTowerResult(_pendingOutcome);
                return;
            }

            ShowBattleResult(_pendingOutcome);
        }

        void ShowBattleResult(BattleOutcome outcome)
        {
            if (outcome.Victory)
            {
                GameAudio.PlaySfx(SfxId.BattleVictory);
                CompleteGuideStep(GuideStepRealm);
                RealmRow newRealm = _session.Realms.Current;
                ShowDialog(
                    "突破成功",
                    $"你已晋入 {newRealm.name}\n修为已重新积累，新的产出：{NumberFormatter.FormatPerSecond(_session.Stats.CultivationPerSec, 1)}",
                    "确定", null);
            }
            else
            {
                // 有战斗演出时失败音已在 BattleScreenPanel 播过，这里只补无演出的直接结算路径
                if (_battle == null) GameAudio.PlaySfx(SfxId.BattleDefeat);
                // Key design loop: after a loss, offer reinforcement entries directly (artifact + pill).
                ShowDialog(
                    "雷劫化身遁走了",
                    $"{outcome.GetChanceHint()}\n本次损失部分修为\n建议：淬炼本命法宝 / 服用赤焰丹再战",
                    "去法宝", () => Open("artifact"),
                    "关闭", null,
                    "去丹药", () => Open("pill"));
            }

            Refresh();
        }

        void Refresh()
        {
            if (_session == null) return;

            // Sub-realm tier change -> Qi Refining auto tier-up happened (silent, no popup); advance the realm tutorial step.
            // A successful breakthrough (9 -> 1) also passes here, but CompleteGuideStep only applies while the guide is on that step, so repeats are harmless.
            int seenSubLevel = _session.Realms.SubLevel;
            if (_lastSeenSubLevel < 0) _lastSeenSubLevel = seenSubLevel;
            else if (seenSubLevel != _lastSeenSubLevel)
            {
                _lastSeenSubLevel = seenSubLevel;
                CompleteGuideStep(GuideStepRealm);
            }

            // Realm order change = a breakthrough happened (auto-advance is silent and raises no event); play the breakthrough sound here.
            int seenRealmOrder = _session.Realms.Order;
            if (_lastSeenRealmOrder < 0) _lastSeenRealmOrder = seenRealmOrder;
            else if (seenRealmOrder != _lastSeenRealmOrder)
            {
                _lastSeenRealmOrder = seenRealmOrder;
                GameAudio.Breakthrough();
            }

            // Realm-driven cultivate art swap: take the highest available tier by realm order (Qi Refining = base default art, no extra class).
            string figureClass = null;
            int realmOrder = _session.Realms.Order;
            for (int i = 0; i < FigureByRealm.Length; i++)
                if (realmOrder >= FigureByRealm[i].order) figureClass = FigureByRealm[i].figureClass;
            if (_meditationFigure != null && _figureClass != figureClass)
            {
                if (_figureClass != null) _meditationFigure.RemoveFromClassList(_figureClass);
                if (figureClass != null) _meditationFigure.AddToClassList(figureClass);
                _figureClass = figureClass;
            }

            RealmRow realm = _session.Realms.Current;
            BigNumber cultivation = _session.Currencies.Get(CurrencyIds.Cultivation);
            BigNumber stone = _session.Currencies.Get(CurrencyIds.SpiritStone);

            // Progress target: below max tier = cost of the next sub-realm; at max tier = realm threshold; top realm = 0.
            BigNumber requirement = _session.Realms.GetNextRequirement();

            // Realm name must follow breakthroughs (Qi Refining tier 7 / Foundation mid / Mahayana).
            if (_realmButton != null && _realmButton.text != _session.Realms.DisplayName)
                _realmButton.text = _session.Realms.DisplayName;

            // Top number shows actual minus unreceived pending: settlement particles add tap gains as they arrive.
            BigNumber shownCultivation = cultivation - _pendingCultivation;
            if (shownCultivation.ToDouble() < 0) shownCultivation = BigNumber.Zero; // 读档/重置等边界保护
            BigNumber shownStone = stone - _pendingStone;
            if (shownStone.ToDouble() < 0) shownStone = BigNumber.Zero;

            if (_cultivationLabel != null) _cultivationLabel.text = NumberFormatter.Format(shownCultivation, Decimals);
            if (_perSecondLabel != null) _perSecondLabel.text = NumberFormatter.FormatPerSecond(_session.Stats.CultivationPerSec, Decimals);
            // 顶栏灵石框的每秒加成按整数显示：Rounded() 对 0.5 进位，再以 0 位小数输出
            if (_stoneRateLabel != null) _stoneRateLabel.text = NumberFormatter.FormatPerSecond(_session.Stats.SpiritStonePerSec.Rounded(), 0);
            if (_stoneButton != null) _stoneButton.text = NumberFormatter.Format(shownStone, 0);

            // Ad boost button always shows a countdown (remaining time while boosted, entry text otherwise).
            RefreshAdBonusButton();

            // Settlement particle target follows the badge's actual position (works across panel scale / resolution changes).
            if (_moteVfx != null && _badgeCultivation != null && _badgeStone != null)
                _moteVfx.SetBadgeTargets(_badgeCultivation.worldBound.center, _badgeStone.worldBound.center);

            // 粒子频率按大境界分档；SetRealmOrder 内部判等，只有突破时才重算快照
            if (_moteVfx != null) _moteVfx.SetRealmOrder(_session.Realms.Order);

            // Combat power = DPS used in battle settlement (secret realm / tower estimated time is computed from it).
            if (_powerLabel != null)
            {
                string powerText = NumberFormatter.Format(_session.Stats.CombatPower, 0);
                if (_powerLabel.text != powerText) _powerLabel.text = powerText;
            }

            UpdateProgress(cultivation, requirement);

            // Cultivate hint: shown for 0.9s after a tap, then auto-hidden (never shown without a tap).
            if (_tapGainGroup != null &&
                UnityEngine.Time.unscaledTime - _tapGainShownAt > TapFeedbackHoldSeconds)
            {
                HideTapFeedbackGroup(_tapGainGroup);
            }

            if (_tapStoneGroup != null &&
                UnityEngine.Time.unscaledTime - _tapGainShownAt > TapFeedbackHoldSeconds)
            {
                HideTapFeedbackGroup(_tapStoneGroup);
            }

            // Breakthrough is not open yet: the button stays hidden and ignores canSub / canTribulation (restore the Flex/None logic when re-enabled).
            if (_breakthroughButton != null)
            {
                _breakthroughButton.style.display = DisplayStyle.None;
            }

            // The ascension entry is always available: after ascension resets to Qi Refining it must still open to show requirements and spend talent points.
            // (Ascension itself is gated by the Confirm Ascension button on the stage, grayed out below the threshold.)
            if (_ascensionNavButton != null && !_ascensionNavButton.enabledSelf)
            {
                _ascensionNavButton.SetEnabled(true);
            }

            if (_autoButton != null)
            {
                _autoButton.text = (_session.AutoCultivate ? "打坐中 " : "已暂停 ") +
                                   NumberFormatter.FormatPerSecond(_session.Stats.CultivationPerSec, 1) +
                                   (_session.AutoCultivate ? " · 自动" : " · 手动");
            }

            // Clear the combo hint once the combo window expires, avoiding a stuck combo counter.
            if (_comboLabel != null && _comboCount > 0 &&
                UnityEngine.Time.unscaledTime - _lastTapTime > ComboWindow * 2f)
            {
                _comboCount = 0;
                _comboLabel.text = string.Empty;
            }

            for (int i = 0; i < _upgradablePanels.Count; i++)
            {
                if (_upgradablePanels[i].IsVisible) _upgradablePanels[i].Refresh();
            }

            if (_skillPanel != null && _skillPanel.IsVisible) _skillPanel.Refresh();
            if (_marketPanel != null && _marketPanel.IsVisible) _marketPanel.Refresh();
            if (_artifactPanel != null && _artifactPanel.IsVisible) _artifactPanel.Refresh();

            if (_ascension != null && _ascension.IsVisible) _ascension.Refresh();

            for (int i = 0; i < _actionPanels.Count; i++)
            {
                if (_actionPanels[i].IsVisible) _actionPanels[i].Refresh();
            }

            for (int i = 0; i < _tabbedPanels.Count; i++)
            {
                if (_tabbedPanels[i].IsVisible) _tabbedPanels[i].Refresh();
            }
            if (_questPanel != null && _questPanel.IsVisible) _questPanel.Refresh();

            // Tutorial: panel toggles change scrim visibility and the target button position, so refresh along with the frame.
            UpdateGuide();
        }

        void UpdateProgress(BigNumber cultivation, BigNumber requirement)
        {
            // Bar ratio = current cultivation / breakthrough threshold; the top realm fills it completely.
            float fraction = 1f;

            if (!requirement.IsZero)
            {
                if (cultivation.IsZero)
                {
                    fraction = 0f;
                }
                else
                {
                    // Use an exponent difference for the ratio: direct division loses precision at 1e30 scale.
                    double ratio = System.Math.Pow(10.0, cultivation.Log10 - requirement.Log10);
                    fraction = (float)System.Math.Min(1.0, System.Math.Max(0.0, ratio));
                }
            }

            if (_progressFill != null) _progressFill.style.width = Length.Percent(fraction * 100f);
            if (_progressText != null)
            {
                if (requirement.IsZero)
                {
                    _progressText.text = "本境已至尽头，可飞升";
                }
                else
                {
                    string suffix = _session.Realms.IsMaxSubLevel ? "（突破）" : string.Empty;
                    _progressText.text = $"{NumberFormatter.Format(cultivation, 1)} / {NumberFormatter.Format(requirement, 1)}{suffix}";
                }
            }
        }
    }
}
