using System;
using System.Collections.Generic;
using System.Globalization;
using Game.Battle;
using Game.Data;
using Game.Framework.Core;
using Game.Framework.Numbers;
using Game.Framework.Systems;
using Game.Framework.Time;

namespace Game.Core
{
    /// <summary>
    /// One game session: wires together config, currencies, upgrades, stats, realms, production and unlocks.
    /// Deliberately not a MonoBehaviour so unit tests can new a session and simulate
    /// "8h online" / "8h offline" / "production after upgrade" without entering Play Mode.
    /// GameBootstrap in the scene only creates it and connects it to TickSystem and the UI.
    /// </summary>
    public sealed class GameSession
    {
        readonly System.Random _random = new System.Random();

        /// <summary>开局礼包独立随机源：不复用 RandomSource，避免改变暴击/突破等判定的随机序列。</summary>
        readonly System.Random _starterRandom = new System.Random();

        /// <summary>One-off success bonus for sub-realm breakthrough (legacy foundation-pill mechanic; no pill uses it now, dormant). Cleared after one breakthrough.</summary>
        public double BreakthroughBonus { get; private set; }

        /// <summary>Success-rate cap including pill bonus; same source as config subBreakthroughMaxChance.</summary>
        public double MaxBreakthroughChance => Realms.MaxSubBreakthroughChance;

        /// <summary>Random source in [0,1); tests substitute a fixed value to force success or failure.</summary>
        public Func<double> RandomSource { get; set; }

        GameSession(GameConfigs configs, GameSaveData save)
        {
            Configs = configs;
            Save = save;

            Events = new EventBus();
            Currencies = new CurrencySystem(Events);
            Upgrades = new UpgradeSystem(Currencies, Events);
            Talents = new UpgradeSystem(Currencies, Events);
            Stats = new GameStats();
            Realms = new RealmSystem(configs, save.run);
            Unlocks = new UnlockSystem(Events);
            Cultivation = new CultivationSystem(Currencies, Stats);
            SkillLoadout = new SkillLoadoutSystem(configs, Upgrades, Currencies, Realms, save.run);
            Ticker = new TickSystem();

            Inventory = new InventorySystem(save.run);
            Buffs = new BuffSystem(configs);
            Pills = new PillSystem(configs, save.run, Inventory, Currencies, Buffs);
            Shop = new ShopSystem(configs, Inventory, Currencies);

            // Market (Docs/09): shelves / refresh / gacha / one-way exchange; the artifact-purchase callback is wired in ApplySave.
            Market = new MarketSystem(configs, save.run, save.meta, Currencies, Inventory, Realms, Pills, SkillLoadout);
            Secrets = new SecretRealmSystem(configs, save.run, Currencies, Stats, Realms);
            Tower = new TowerSystem(configs, save.run, Currencies, Stats);
            Quests = new QuestSystem(configs, save.meta, Currencies, Realms);
            Quests.ArtifactRewardHandler = id => GrantArtifactInstance(id); // T8：任务奖励发法宝实例（带词条入库存）
            Quests.AchievedHandler = row => Events.Publish(new QuestAchieved(row)); // 任务达成 → UI 轻提示（横幅）

            // 功法/洞府建筑与天赋共用 UpgradeSystem：按升级 ID 所属表区分任务指标（upgrade / talent）。
            Events.Subscribe<UpgradeCompleted>(OnUpgradeCompleted);
            Codex = new CodexSystem(configs, save.meta, Realms);
            Encounters = new EncounterSystem(configs, Realms, Events, null, save.run);
            AscensionCodex = new AscensionCodexSystem(configs, save.meta, Currencies);
            // 集齐修炼图鉴的通关弹窗：只读 session 现有统计，构造时不需要额外依赖
            CodexMilestone = new CodexMilestoneSystem(this);

            // Sub-realm breakthrough is probabilistic: the random source is injectable so tests can pin the dice.
            RandomSource = () => _random.NextDouble();

            // Quest reward dynamic pricing (M1): rows with rewardTimeSeconds > 0 pay current per-second rate x seconds, preserving value as progress grows.
            Quests.RateResolver = GetPerSecRate;

            // Alchemy dynamic pricing (P0-1): pills with costTimeSeconds > 0 cost current spirit-stone rate x seconds.
            Pills.PriceResolver = GetPerSecRate;

            // 秘境不再动态定价（2026-12-06）：次数每分钟恢复，按秒产×时间当量发奖会把产出放大到失控，
            // 改为 Boss.csv 里按境界曲线配好的固定灵石奖励。

            // Market emergency price: items with priceRatio > 0 cost current craft price x ratio.
            Shop.CostResolver = id => Pills.GetCraftCost(id);
        }

        /// <summary>升级完成事件：功法/洞府建筑 → upgrade，天赋 → talent。</summary>
        void OnUpgradeCompleted(UpgradeCompleted e)
        {
            bool isTalent = !string.IsNullOrEmpty(e.UpgradeId)
                            && Configs.Talents != null
                            && Configs.Talents.TryGet(e.UpgradeId, out _);
            Quests.Advance(isTalent ? QuestMetrics.Talent : QuestMetrics.Upgrade);
        }

        public EventBus Events { get; }
        public GameConfigs Configs { get; }
        public GameSaveData Save { get; }

        public CurrencySystem Currencies { get; }
        public UpgradeSystem Upgrades { get; }

        /// <summary>Talents: bought with talent points, survive ascension.</summary>
        public UpgradeSystem Talents { get; }
        public GameStats Stats { get; }
        public RealmSystem Realms { get; }
        public UnlockSystem Unlocks { get; }
        public CultivationSystem Cultivation { get; }

        /// <summary>Skill slots (grant / equip / overwrite refund / set bonus), the core of skills v2.</summary>
        public SkillLoadoutSystem SkillLoadout { get; }

        /// <summary>Inventory (pills etc.).</summary>
        public InventorySystem Inventory { get; }

        /// <summary>Timed buffs (pill effects).</summary>
        public BuffSystem Buffs { get; }

        public PillSystem Pills { get; }
        public ShopSystem Shop { get; }

        /// <summary>Market (shelves / refresh / gacha / one-way stones to cultivation), per Docs/09.</summary>
        public MarketSystem Market { get; }

        public SecretRealmSystem Secrets { get; }
        public TowerSystem Tower { get; }

        /// <summary>Daily / achievement quests.</summary>
        public QuestSystem Quests { get; }

        /// <summary>Codex state (realms / artifacts / bosses).</summary>
        public CodexSystem Codex { get; }

        /// <summary>Cultivation codex: permanent bonuses bought with talent points on the ascension stage (one row each, kept across ascensions).</summary>
        public AscensionCodexSystem AscensionCodex { get; }

        /// <summary>修炼图鉴集齐（10/10）的通关庆祝：判定是否该弹、汇总展示数据。</summary>
        public CodexMilestoneSystem CodexMilestone { get; }

        /// <summary>Encounters (random opportunities).</summary>
        public EncounterSystem Encounters { get; }

        /// <summary>Fixed-step driver; the scene feeds it unscaledDeltaTime every frame.</summary>
        public TickSystem Ticker { get; }

        /// <summary>Last offline settlement result (for the UI popup).</summary>
        public OfflineResult LastOfflineResult { get; private set; }

        /// <summary>Spirit-stone part of the last offline settlement (cultivation part is in LastOfflineResult).</summary>
        public OfflineResult LastOfflineStoneResult { get; private set; }

        /// <summary>Peak cultivation reached this run (largest amount held at once). Kept for saves and old-save fallback; ascension uses <see cref="TotalCultivationGained"/>.</summary>
        public BigNumber PeakCultivation => _peakCultivation;

        BigNumber _peakCultivation;

        /// <summary>本轮累计获得的修为（所有正收益之和，含升层/渡劫消耗掉的）。飞升台显示、飞升门槛与天赋点结算都用它。</summary>
        public BigNumber TotalCultivationGained => _totalCultivationGained;

        BigNumber _totalCultivationGained;

        /// <summary>开局至今累计获得的修为（跨飞升不清零）。通关弹窗的「累计修为」口径。</summary>
        public BigNumber TotalCultivationEarned => _totalCultivationEarned;

        /// <summary>开局至今累计获得的灵石（跨飞升不清零）。通关弹窗的「累计灵石」口径。</summary>
        public BigNumber TotalSpiritStoneEarned => _totalSpiritStoneEarned;

        BigNumber _totalCultivationEarned;
        BigNumber _totalSpiritStoneEarned;

        /// <summary>Ad-boost active state seen at the previous Tick (triggers a recalculation when the cutoff is crossed).</summary>
        bool _adBonusWasActive;

        public static GameSession Create(GameConfigs configs, GameSaveData save = null)
        {
            if (configs == null) throw new ArgumentNullException(nameof(configs));

            var session = new GameSession(configs, save ?? new GameSaveData());
            session.Initialize();
            return session;
        }

        void Initialize()
        {
            RegisterUpgradeDefinitions();
            RegisterTalentDefinitions();
            RegisterUnlockConditions();
            ApplySave();

            // 累计获得修为：所有修为正收益（自动产出 / 点击 / 离线结算 / 任务奇遇奖励 / 灵石兑换）都会走
            // CurrencySystem 的变更事件，这里统一累加，新增产出入口不必再逐个改。
            // 必须放在 ApplySave 之后订阅：读档用的 Set 会带出一次大幅正向 Delta，不是"获得"。
            // 同时累计"开局至今"的修为/灵石（跨飞升不清零），供通关弹窗展示。
            Events.Subscribe<CurrencyChanged>(e =>
            {
                if (e.Delta.IsZero || e.Delta.IsNegative) return;

                if (e.CurrencyId == CurrencyIds.Cultivation)
                {
                    _totalCultivationGained = _totalCultivationGained + e.Delta;
                    _totalCultivationEarned = _totalCultivationEarned + e.Delta;
                }
                else if (e.CurrencyId == CurrencyIds.SpiritStone)
                {
                    _totalSpiritStoneEarned = _totalSpiritStoneEarned + e.Delta;
                }
            });

            // Upgrades change only the level; GameStats recomputes stats in full to avoid missing an incremental update.
            // Artifact star-up also lights up the codex ("ever owned" is recorded and never revoked after ascension).
            Events.Subscribe<UpgradeCompleted>(e =>
            {
                RebuildStats();
                if (Configs.Artifacts.Contains(e.UpgradeId)) Codex.ObserveArtifact(e.UpgradeId);
            });

            // Skill grant / re-equip also triggers a full recompute (equipped sets decide which skills apply and whether sets are complete).
            SkillLoadout.Changed += () => RebuildStats();

            // After load, register the current realm once: old saves lack maxRealmOrder, and skipping this leaves the codex empty.
            Codex.ObserveCurrentRealm();

            // Encounter appears -> codex entry (accepting or declining does not matter). Subscribed before auto-advance
            // so the guaranteed realm-breakthrough encounter during initialization is also recorded.
            Events.Subscribe<EncounterOffered>(e => Codex.ObserveEncounter(e.Row != null ? e.Row.id : null));

            // Consume over-accumulated cultivation from old saves via auto-advance, otherwise a stray Breakthrough button appears.
            AutoAdvanceSubLevels();

            // Tick only drives production; it never touches the UI directly.
            Ticker.AddListener(Tick);
        }

        void RegisterUpgradeDefinitions()
        {
            foreach (var row in Configs.Skills.Rows)
            {
                Upgrades.AddDefinition(new UpgradeDefinition(
                    row.id, CurrencyIds.SpiritStone, row.baseCost, row.costGrowth, row.maxLevel, row.name));
            }

            foreach (var row in Configs.Buildings.Rows)
            {
                Upgrades.AddDefinition(new UpgradeDefinition(
                    row.id, CurrencyIds.SpiritStone, row.baseCost, row.costGrowth, row.maxLevel, row.name));
            }

            // Artifact star-up is retired (T1): all 28 artifacts are drop-collected and no upgrade definitions are registered;
            // acquisition sources (drop / shop / quest / encounter) are wired in T6~T8.
        }

        void RegisterTalentDefinitions()
        {
            foreach (var row in Configs.Talents.Rows)
            {
                Talents.AddDefinition(new UpgradeDefinition(
                    row.id, CurrencyIds.TalentPoints, row.baseCost, row.costGrowth,
                    row.maxLevel > 0 ? row.maxLevel : int.MaxValue, row.name));
            }
        }

        /// <summary>Realm-gated features registered as conditions: unlock when the realm order is reached.</summary>
        void RegisterUnlockConditions()
        {
            foreach (var realm in Configs.Realms.Rows)
            {
                if (string.IsNullOrEmpty(realm.unlockFeatures)) continue;

                foreach (string raw in realm.unlockFeatures.Split(';'))
                {
                    string featureId = raw.Trim();
                    if (featureId.Length == 0) continue;
                    if (Unlocks.IsRegistered(featureId)) continue;

                    int requiredOrder = realm.order;
                    Unlocks.Register(featureId, () => Realms.Order >= requiredOrder, featureId);
                }
            }
        }

        /// <summary>Equip-slot uid -> inventory instance (meta layer). Slots whose uid is gone (salvaged / sold) are skipped.</summary>
        List<ArtifactInstanceSave> ResolveEquippedArtifacts()
        {
            var result = new List<ArtifactInstanceSave>();
            if (Save.run.equippedArtifactIds == null || Save.meta.artifactInstances == null) return result;

            foreach (string uidText in Save.run.equippedArtifactIds)
            {
                if (string.IsNullOrEmpty(uidText) || !long.TryParse(uidText, out long uid) || uid <= 0) continue;
                foreach (ArtifactInstanceSave inst in Save.meta.artifactInstances)
                {
                    if (inst != null && inst.uid == uid) { result.Add(inst); break; }
                }
            }
            return result;
        }

        void ApplySave()
        {
            Currencies.Set(CurrencyIds.Cultivation, Save.run.cultivation.ToBigNumber());
            Currencies.Set(CurrencyIds.SpiritStone, Save.run.spiritStone.ToBigNumber());
            Currencies.Set(CurrencyIds.TalentPoints, Save.meta.talentPoints.ToBigNumber());
            _peakCultivation = Save.run.peakCultivation.ToBigNumber();
            _totalCultivationGained = Save.run.totalCultivationGained.ToBigNumber();

            // 老档没有累计字段：用本轮峰值兜底，避免面板显示 0、飞升条件被误判为"修为不足"。
            if (_totalCultivationGained.IsZero && !_peakCultivation.IsZero)
                _totalCultivationGained = _peakCultivation;

            // 跨飞升累计（通关弹窗口径）：老档没有这两个字段时用现有数据兜底，避免弹窗显示 0。
            _totalCultivationEarned = Save.meta.totalCultivationEarned.ToBigNumber();
            _totalSpiritStoneEarned = Save.meta.totalSpiritStoneEarned.ToBigNumber();
            if (_totalCultivationEarned.IsZero && !_totalCultivationGained.IsZero)
                _totalCultivationEarned = _totalCultivationGained;
            if (_totalSpiritStoneEarned.IsZero)
            {
                BigNumber heldStone = Currencies.Get(CurrencyIds.SpiritStone);
                if (!heldStone.IsZero) _totalSpiritStoneEarned = heldStone;
            }

            if (Save.run.upgrades != null)
            {
                foreach (var entry in Save.run.upgrades)
                {
                    if (entry == null || !Upgrades.HasDefinition(entry.id)) continue;
                    Upgrades.SetLevel(entry.id, entry.level);
                }
            }

            if (Save.meta.talents != null)
            {
                foreach (var entry in Save.meta.talents)
                {
                    if (entry == null || !Talents.HasDefinition(entry.id)) continue;
                    Talents.SetLevel(entry.id, entry.level);
                }
            }

            // 功法副本数迁移：旧档 skillOwned 按每本 1 本补进 skillCopies（必须在 MigrateLegacySave 之前，迁移按副本判断拥有态）。
            Save.EnsureSkillCopies();

            // Legacy migration: v1 skill levels map to v2 skills and auto-equip (migration raises Changed, triggering RebuildStats).
            SkillLoadout.MigrateLegacySave();

            // Legacy migration: fill missing artifact instance / equip-slot fields with defaults (3 empty slots) instead of crashing.
            Save.EnsureArtifactSlots();
            // 老档补登记「同时拥有法宝件数」峰值（新指标上线前的库存）
            TouchArtifactCount();

            // Market state backfill for old saves + artifact-purchase callback (codex + stat recompute) + quest metrics.
            Save.EnsureMarketState();
            // 老档只有 soundOn：拆成背景音乐/音效两个独立开关后再进 UI 与音频播放。
            Save.EnsureAudioSettings();
            // 秘境分段次数：老档缺字段时补空列表，条目由 SecretRealmSystem 按 Boss 表建立。
            Save.EnsureSecretAttempts();
            Market.ArtifactAcquired += OnMarketArtifactAcquired;
            Market.ItemPurchased += () => Quests.Advance(QuestMetrics.Shop);

            RebuildStats();
            Unlocks.Refresh();
        }

        /// <summary>Artifact bought from the market: codex event + stat recompute (seenArtifacts is already written by MarketSystem).</summary>
        void OnMarketArtifactAcquired(string artifactId)
        {
            Codex.ObserveArtifact(artifactId);
            TouchArtifactCount();
            RebuildStats();
        }

        /// <summary>
        /// Full stat recompute. Cave expansion / ascension panel / simulators also go through here,
        /// so buffs, tower milestones and cave bonuses are never lost on any recompute path.
        /// </summary>
        public void RebuildStats(bool includePillBuffs = true, bool includeAdBonus = true)
        {
            List<string> equippedSkills = SkillLoadout.GetEquippedIds();
            List<ArtifactInstanceSave> equippedArtifacts = ResolveEquippedArtifacts();
            Stats.Rebuild(
                Configs, Realms.CurrentRealmId, Upgrades, Talents, Save.meta.seenArtifacts,
                CaveSpiritStoneBonusPercent, AscensionCodex.GetOwnedRows(),
                equippedSkills, SkillLoadout.GetActiveSet(), equippedArtifacts);

            // Dynamic bonuses: timed pill buffs + tower milestones must be re-applied after every recompute
            // (includePillBuffs=false lets offline settlement exclude pill buffs, 2026-12-01).
            Buffs.AppendModifiers((statId, modifier) => Stats.All.GetOrCreate(statId).AddModifier(modifier), includePillBuffs);

            double towerBonus = Tower.MilestoneBonusPercent;
            if (towerBonus > 0)
                Stats.All.GetOrCreate(StatIds.CombatPower).AddModifier(
                    Framework.Stats.StatModifier.AddPercent(towerBonus, "tower:milestone"));

            // Ad boost (rewarded video): auto production / tap gain / tap crit x(1+30%).
            // Uses the multiplier section rather than the additive-percent section so the boost is always exactly x1.3 regardless of other bonuses.
            // Unlike pills, it is UTC-ticks absolute-time state persisted to the save and applied to offline settlement (segments described in ApplyOffline).
            if (includeAdBonus && Save.run.adBonusUntilUtcTicks > NowTicks)
            {
                Framework.Stats.StatModifier adBonus = Framework.Stats.StatModifier.Multiply(1.0 + AdBonusPercent, "ad:bonus");
                Stats.All.GetOrCreate(StatIds.CultivationPerSec).AddModifier(adBonus);
                Stats.All.GetOrCreate(StatIds.SpiritStonePerSec).AddModifier(adBonus);
                Stats.All.GetOrCreate(StatIds.CultivationPerTap).AddModifier(adBonus);
                Stats.All.GetOrCreate(StatIds.SpiritStonePerTap).AddModifier(adBonus);
                Stats.All.GetOrCreate(StatIds.CultivationCritMultiplier).AddModifier(adBonus);
                Stats.All.GetOrCreate(StatIds.SpiritStoneCritMultiplier).AddModifier(adBonus);
            }
        }

        // ---------------- Ad boost (rewarded video) ----------------

        /// <summary>
        /// 自动打坐完成一次（广告加成期间）：参数与手点一致（修为/灵石/双暴），UI 据此播浮字与点击特效。
        /// 由 Tick 在发奖后同步触发，UI 不参与掷骰、不写存档。
        /// </summary>
        public event Action<BigNumber, BigNumber, bool, bool> AutoTapped;

        /// <summary>Three-stat boost from watching a rewarded video (30% for now; tune here).</summary>
        public const double AdBonusPercent = 0.30;

        /// <summary>Boost duration per watch in seconds; re-watching before expiry extends the remaining time.</summary>
        public const double AdBonusDurationSeconds = 30 * 60;

        /// <summary>
        /// 加成期间自动打坐的间隔（秒）：看一次广告后 30 分钟内每隔这么久自动打坐一次，
        /// 收益路径与手点完全一致（含暴击与灵石），只是不计入任务/成就的点击指标。
        /// </summary>
        public const double AdAutoTapIntervalSeconds = 1.0;

        /// <summary>自动打坐的累计时间（只在在线 Tick 推进；离线不补点，离线收益已由加成费率覆盖）。</summary>
        double _adAutoTapAccumulator;

        static readonly long UnixEpochTicks = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;

        /// <summary>Whether the ad boost is active (the save stores an absolute deadline, so it keeps decaying in real time while the game is closed).</summary>
        public bool AdBonusActive => Save.run.adBonusUntilUtcTicks > NowTicks;

        /// <summary>Remaining ad-boost seconds (0 when inactive; used by the button countdown and popups).</summary>
        public double AdBonusRemainSeconds
        {
            get
            {
                long remain = Save.run.adBonusUntilUtcTicks - NowTicks;
                return remain > 0 ? remain / (double)TimeSpan.TicksPerSecond : 0;
            }
        }

        /// <summary>After watching a rewarded video: +30% to three stats, plus auto tapping until the same deadline; re-watching extends both.</summary>
        public void GrantAdBonus()
        {
            long now = NowTicks;
            long activeUntil = Save.run.adBonusUntilUtcTicks > now ? Save.run.adBonusUntilUtcTicks : now;
            Save.run.adBonusUntilUtcTicks = activeUntil + (long)(AdBonusDurationSeconds * TimeSpan.TicksPerSecond);
            _adBonusWasActive = true;
            RebuildStats();
        }

        // ---------------- Cave expansion (P1-1: large spirit-stone sink, kept across ascension) ----------------

        /// <summary>Per-tier spirit-stone bonus (GameConfig.caveExpansionBonusPercent, default 20%).</summary>
        double CaveExpansionBonusPercent
        {
            get
            {
                double value = Configs.Settings.caveExpansionBonusPercent;
                return value > 0 ? value : 0.2;
            }
        }

        /// <summary>Number of tiers built (0~8).</summary>
        public int CaveExpansionTier => Save.meta.caveExpansionTier;

        /// <summary>Config for the next tier; null when all tiers are built.</summary>
        public CaveExpansionRow CaveExpansionNext
            => CaveExpansionTier < Configs.CaveExpansions.Rows.Count
                ? Configs.CaveExpansions.Rows[CaveExpansionTier]
                : null;

        /// <summary>
        /// Total 灵脉扩容 bonus: every built tier grants a fixed +20% spirit-stone production.
        /// Old saves are folded by built tier count; the legacy per-tier choices are ignored.
        /// </summary>
        public double CaveSpiritStoneBonusPercent => CaveExpansionTier * CaveExpansionBonusPercent;

        /// <summary>
        /// Buy the next cave tier: pays from the table in order and applies its fixed +20% spirit-stone bonus immediately.
        /// </summary>
        public bool TryExpandCave()
        {
            CaveExpansionRow next = CaveExpansionNext;
            if (next == null) return false;
            if (!Currencies.TrySpend(CurrencyIds.SpiritStone, new BigNumber(next.cost))) return false;

            Save.meta.caveExpansionTier++;
            Quests.Raise(QuestMetrics.Cave, Save.meta.caveExpansionTier);
            RebuildStats();
            return true;
        }

        /// <summary>恢复秘境挑战次数（启动与每 60 秒调用一次）。</summary>
        public void RefreshSecretAttempts() => Secrets.RefreshAttempts(DateTime.UtcNow.Ticks);

        // ---------------- Convenience entry points for the UI (keep stats and state consistent) ----------------

        /// <summary>Whether the last tap crit on cultivation; the UI uses it to show "Crit!".</summary>
        public bool LastTapCritical { get; private set; }

        /// <summary>Whether the last tap crit on spirit stones（修为/灵石各自独立掷骰）。</summary>
        public bool LastTapStoneCritical { get; private set; }

        /// <summary>Spirit stones from the last cultivate tap (for floating text; 0 means none).</summary>
        public BigNumber LastTapStoneGain { get; private set; }

        /// <summary>
        /// 暴击判定：每次点击独立按当前暴击概率判定（2026-12-06 起移除「每 10 次必暴」保底）。
        /// 概率为 0 时不消耗随机数，保持突破/秘境等测试的随机序列稳定。
        /// </summary>
        bool RollCrit(double chance)
        {
            if (chance <= 0) return false;
            return RandomSource() < chance;
        }

        /// <summary>
        /// One cultivate tap: cultivation = flat tap bonus (base 1 + skill per-level), crit multiplies x(2 + crit multiplier).
        /// 2026-12-06 改版：点击从「秒产 × (1 + 百分比)」改为纯加值，与自动产出一致（数值约自动的 60%）。
        /// The crit is decided in the session; the UI only displays it and never rolls.
        /// Also grants spirit stones (the old cave "mine" is merged here); cultivation and spirit stones roll crit independently.
        /// countQuest=false 由广告加成的自动打坐使用：收益与手点一致，但不推进「点击/暴击」任务指标，避免挂机刷成就。
        /// </summary>
        public BigNumber TapCultivate(double extraMultiplier = 1, bool countQuest = true)
        {
            LastTapCritical = RollCrit(Stats.CultivationCritChance);
            LastTapStoneCritical = RollCrit(Stats.SpiritStoneCritChance);
            // 成就/任务「暴击次数」按点击计一次，双暴不翻倍
            if (countQuest && (LastTapCritical || LastTapStoneCritical)) Quests.Advance(QuestMetrics.Crit);

            BigNumber gain = Stats.CultivationPerTapTotal;
            if (LastTapCritical) gain = gain * (2.0 + Stats.CultivationCritMultiplier);
            if (extraMultiplier > 1) gain = gain * extraMultiplier;
            if (gain.IsZero) return gain;
            gain = gain.Rounded();

            Currencies.Add(CurrencyIds.Cultivation, gain);
            if (countQuest) Quests.Advance(QuestMetrics.Tap);

            // Auto-advance as soon as enough cultivation for the next tier is reached (the realm name updates on the tap).
            AutoAdvanceSubLevels();

            // Mining on tap: spirit stones = rate + tap bonus; crit rolled independently from cultivation.
            BigNumber stones = Stats.SpiritStonePerSec + new BigNumber(Stats.SpiritStonePerTap);
            if (LastTapStoneCritical) stones = stones * (2.0 + Stats.SpiritStoneCritMultiplier);
            stones = stones.Rounded();
            LastTapStoneGain = stones;
            if (!stones.IsZero) Currencies.Add(CurrencyIds.SpiritStone, stones);

            return gain;
        }

        /// <summary>
        /// One mine tap: spirit stones = rate + tap bonus, crit x(2 + crit multiplier) rolled per tap (no every-10 guarantee).
        /// The cave mine button is hidden (production merged into TapCultivate); this method is kept as a manual / rollback path.
        /// </summary>
        public BigNumber TapMine()
        {
            // 纯挖矿路径只产灵石：只按灵石暴击概率判定，修为暴击状态清空避免 UI 残留
            LastTapCritical = false;
            LastTapStoneCritical = RollCrit(Stats.SpiritStoneCritChance);
            if (LastTapStoneCritical) Quests.Advance(QuestMetrics.Crit);
            // 挖矿与打坐共用同一指标：都是"点击"行为，主循环里挖矿已并入 TapCultivate，这里保证手动路径一致。
            Quests.Advance(QuestMetrics.Tap);

            BigNumber gain = Stats.SpiritStonePerSec + new BigNumber(Stats.SpiritStonePerTap);
            if (LastTapStoneCritical) gain = gain * (2.0 + Stats.SpiritStoneCritMultiplier);
            if (gain.IsZero) return gain;
            gain = gain.Rounded();

            Currencies.Add(CurrencyIds.SpiritStone, gain);
            return gain;
        }

        /// <summary>Craft a pill (deduct spirit stones -> inventory) and record alchemy quest progress.</summary>
        public bool CraftPill(string pillId)
        {
            if (!Pills.Craft(pillId)) return false;
            Quests.Advance(QuestMetrics.Pill);
            return true;
        }

        /// <summary>Buy from the market and record quest progress for purchases.</summary>
        public bool BuyShopItem(string shopItemId)
        {
            if (!Shop.Buy(shopItemId)) return false;
            Quests.Advance(QuestMetrics.Shop);
            return true;
        }

        /// <summary>Sell from the market (no quest progress).</summary>
        public bool SellShopItem(string pillId, int count = 1) => Shop.Sell(pillId, count);

        // ---------------- Encounters ----------------

        /// <summary>Manually trigger the given encounter (debug / tests; subject to the manual cooldown).</summary>
        public bool TryTriggerEncounter(string encounterId) => Encounters.TryTrigger(encounterId);

        /// <summary>Manually sense a random encounter from the current pool (panel sense button).</summary>
        public bool TryTriggerRandomEncounter() => Encounters.TryTriggerRandom();

        /// <summary>Whether the last option had a risk roll or combat resolution (UI decides whether to show a result popup).</summary>
        public bool LastEncounterOptionWasRisky { get; private set; }

        /// <summary>Whether the last risk/combat roll succeeded (true for options without risk).</summary>
        public bool LastEncounterOptionSucceeded { get; private set; }

        /// <summary>Battle result of the last combat encounter (null when not a combat option).</summary>
        public BattleOutcome? LastEncounterCombatOutcome { get; private set; }

        /// <summary>Display name of the last accepted option/encounter (result popup title).</summary>
        public string LastEncounterOptionLabel { get; private set; } = string.Empty;

        void ResetEncounterOptionResult(string label)
        {
            LastEncounterOptionWasRisky = false;
            LastEncounterOptionSucceeded = true;
            LastEncounterCombatOutcome = null;
            LastEncounterOptionLabel = label ?? string.Empty;
        }

        /// <summary>
        /// Accept the current encounter: settle by kind (timed buff / instant resource / secret-realm runs / item / skill);
        /// buff kinds must recompute stats immediately, otherwise displayed production waits for the next Tick.
        /// Encounters with options go through AcceptEncounterOption (this picks the first option, for simulators and auto paths).
        /// </summary>
        public bool AcceptEncounter()
        {
            EncounterRow row = Encounters.Pending;
            if (row == null) return false;

            if (Encounters.HasPendingOptions)
                return AcceptEncounterOption(Encounters.PendingOptions[0].id);

            ResetEncounterOptionResult(row.name);

            SettleEncounterEffect(row.kind, "encounter:" + row.id, row.statId, row.effectKind,
                row.effectValue, row.durationSeconds, row.rewardId, row.rewardCount, row.rewardTimeSeconds);

            RecordEncounterHistory(row, accepted: true);

            // Accepting advances a chain (if any) and immediately offers the next step.
            Encounters.OnAccepted();

            // Instant resources from encounters may be cultivation (e.g. heaven-sent qi); auto-advance as well.
            AutoAdvanceSubLevels();
            return true;
        }

        /// <summary>Whether the option's cost is affordable (for graying out / tooltips in the UI).</summary>
        public bool CanAcceptEncounterOption(EncounterOptionRow option)
        {
            if (option == null) return false;
            BigNumber cost = ComputeEncounterOptionCost(option);
            return cost.IsZero || Currencies.CanAfford(option.costId, cost);
        }

        /// <summary>
        /// Accept a specific option of the current encounter: pay the cost first (returns false with no change if unaffordable), then settle the effect.
        /// The option ID must belong to the current Pending option list.
        /// </summary>
        public bool AcceptEncounterOption(string optionId)
        {
            EncounterRow row = Encounters.Pending;
            if (row == null || string.IsNullOrEmpty(optionId)) return false;

            EncounterOptionRow option = null;
            foreach (EncounterOptionRow candidate in Encounters.PendingOptions)
            {
                if (candidate != null && candidate.id == optionId) { option = candidate; break; }
            }
            if (option == null) return false;

            BigNumber cost = ComputeEncounterOptionCost(option);
            if (!cost.IsZero && !Currencies.TrySpend(option.costId, cost)) return false;

            ResetEncounterOptionResult(option.label);

            bool risky = option.kind == EncounterKinds.Combat
                         || (option.successChance > 0 && option.successChance < 1);
            bool success = true;

            if (option.kind == EncounterKinds.Combat)
            {
                BattleOutcome outcome = ResolveEncounterCombat(option);
                LastEncounterCombatOutcome = outcome;
                success = outcome.Victory;
            }
            else if (risky)
            {
                double roll = RandomSource != null ? RandomSource() : 0.0;
                success = roll < option.successChance;
            }

            LastEncounterOptionWasRisky = risky;
            LastEncounterOptionSucceeded = success;

            if (success)
            {
                SettleEncounterEffect(option.kind, "encounter_opt:" + option.id, option.statId, option.effectKind,
                    option.effectValue, option.durationSeconds, option.rewardId, option.rewardCount, option.rewardTimeSeconds);
            }
            else
            {
                SettleEncounterFailPenalty(option);
            }

            RecordEncounterHistory(row, accepted: true);
            Encounters.OnAccepted();
            AutoAdvanceSubLevels();
            return true;
        }

        /// <summary>Decline the current encounter: cooldown only, no effect (history records it as missed).</summary>
        public void DeclineEncounter()
        {
            EncounterRow row = Encounters.Pending;
            if (row != null) RecordEncounterHistory(row, accepted: false);
            Encounters.Consume();
        }

        /// <summary>Recent encounters (newest first, max 10; result 1=accepted, 2=missed).</summary>
        void RecordEncounterHistory(EncounterRow row, bool accepted)
        {
            if (row == null) return;

            // 完成奇遇（接受并结算，成败都算）；主动放弃走 accepted=false，不计进度。
            if (accepted) Quests.Advance(QuestMetrics.Encounter);

            if (Save.meta.encounterHistory == null)
                Save.meta.encounterHistory = new List<EncounterHistoryEntry>();

            Save.meta.encounterHistory.Insert(0, new EncounterHistoryEntry
            {
                id = row.id,
                result = accepted ? 1 : 2,
                utcTicks = DateTime.UtcNow.Ticks
            });

            while (Save.meta.encounterHistory.Count > 10)
                Save.meta.encounterHistory.RemoveAt(Save.meta.encounterHistory.Count - 1);
        }

        /// <summary>
        /// Shared encounter-effect settlement entry (row effects and option effects use it):
        /// 1 timed buff / 2 instant resource / 3 secret-realm runs / 4 item / 6 skill.
        /// Instant resources and costs both support rewardTimeSeconds / costTimeSeconds dynamic pricing.
        /// </summary>
        void SettleEncounterEffect(int kind, string sourceId, string statId, int effectKind,
            double effectValue, double durationSeconds, string rewardId, double rewardCount, double rewardTimeSeconds)
        {
            switch (kind)
            {
                case EncounterKinds.Buff:
                    if (Buffs.ApplyTimed(sourceId, statId, effectKind, effectValue, durationSeconds))
                        RebuildStats();
                    break;

                case EncounterKinds.InstantResource:
                    if (!string.IsNullOrEmpty(rewardId))
                    {
                        BigNumber amount = ComputeDynamicReward(rewardId, rewardCount, rewardTimeSeconds);
                        if (!amount.IsZero) Currencies.Add(rewardId, amount);
                    }
                    break;

                case EncounterKinds.SecretAttempt:
                    Secrets.AddAttempts((int)rewardCount);
                    break;

                case EncounterKinds.Item:
                    if (!string.IsNullOrEmpty(rewardId) && rewardCount > 0)
                        Inventory.TryAdd(rewardId, (int)Math.Round(rewardCount));
                    break;

                case EncounterKinds.Skill:
                    if (!string.IsNullOrEmpty(rewardId)) SkillLoadout.GrantOwned(rewardId);
                    break;

                case EncounterKinds.Combat:
                    // Victory only (the caller resolves the battle first); reward uses the instant-resource payload.
                    if (!string.IsNullOrEmpty(rewardId))
                    {
                        BigNumber amount = ComputeDynamicReward(rewardId, rewardCount, rewardTimeSeconds);
                        if (!amount.IsZero) Currencies.Add(rewardId, amount);
                    }
                    break;
            }
        }

        /// <summary>Option cost: percent of current stock, or current rate x seconds, or a fixed amount; rounded.</summary>
        BigNumber ComputeEncounterOptionCost(EncounterOptionRow option)
            => option == null
                ? BigNumber.Zero
                : ComputeDynamicCost(option.costId, option.costCount, option.costTimeSeconds, option.costPercent);

        /// <summary>Shared dynamic cost helper (option cost / fail penalty): percent > rate x seconds > fixed; rounded.</summary>
        BigNumber ComputeDynamicCost(string costId, double costCount, double costTimeSeconds, double percent = 0)
        {
            if (string.IsNullOrEmpty(costId)) return BigNumber.Zero;

            // Percent cost (seclusion): pay a share of the player's current stock.
            if (percent > 0)
            {
                BigNumber current = Currencies.Get(costId);
                if (!current.IsZero) return (current * percent).Rounded();
            }

            if (costTimeSeconds > 0)
            {
                BigNumber rate = GetPerSecRate(costId);
                if (!rate.IsZero) return (rate * costTimeSeconds).Rounded();
            }

            return new BigNumber(costCount).Rounded();
        }

        /// <summary>Apply the fail penalty after a failed risk/combat option (silently skips if unaffordable).</summary>
        void SettleEncounterFailPenalty(EncounterOptionRow option)
        {
            if (option == null || string.IsNullOrEmpty(option.failPenaltyId)) return;

            BigNumber penalty = ComputeDynamicCost(option.failPenaltyId, option.failPenaltyCount, option.failPenaltyTimeSeconds);
            if (penalty.IsZero) return;

            Currencies.TrySpend(option.failPenaltyId, penalty);
        }

        /// <summary>Preview a combat encounter (UI shows the win chance; no state change).</summary>
        public BattleOutcome PreviewEncounterCombat(EncounterOptionRow option) => ResolveEncounterCombat(option);

        /// <summary>
        /// Combat encounter: boss HP is anchored to this realm's base output x combat-power coefficient,
        /// so TTK = effectValue x timeLimit for a zero-investment player. effectValue &gt; 1 means an
        /// under-invested player loses; investing in skills/artifacts makes the win possible.
        /// </summary>
        BattleOutcome ResolveEncounterCombat(EncounterOptionRow option)
        {
            if (option == null)
                return new BattleOutcome("encounter_combat_none", "强敌", BigNumber.Zero, Stats.CombatPower,
                    double.PositiveInfinity, 1, false);

            double limit = option.durationSeconds > 0 ? option.durationSeconds : 30;
            double ratio = option.effectValue > 0 ? option.effectValue : 1.0;

            // Reference power = this realm's baseline output x combat-power coefficient.
            // Using the realm baseline (not the player's current power) makes combat a real investment check.
            double realmBaseCps = Configs.Realms.Get(Realms.CurrentRealmId).baseCultivationPerSec;
            double powerPerCps = Configs.Settings.combatPowerPerCultivation;
            if (powerPerCps <= 0) powerPerCps = 100.0;
            double referencePower = realmBaseCps * powerPerCps;

            var boss = new BossRow
            {
                id = "encounter_combat_" + option.id,
                name = string.IsNullOrEmpty(option.label) ? "强敌" : option.label,
                kind = BossKind.SecretRealm,
                hpBase = referencePower * ratio * limit,
                hpGrowth = 1,
                timeLimitSeconds = (int)Math.Round(limit),
                rewardId = option.rewardId,
                rewardCount = option.rewardCount
            };

            return BattleSystem.Resolve(Stats.CombatPower, boss);
        }

        /// <summary>
        /// Current per-second output by currency ID (for dynamic reward pricing):
        /// cultivation -> cultivation rate, spirit_stone -> spirit-stone rate; other currencies return 0 (caller falls back to a fixed value).
        /// </summary>
        public BigNumber GetPerSecRate(string currencyId)
        {
            switch (currencyId)
            {
                case CurrencyIds.Cultivation: return Stats.CultivationPerSec;
                case CurrencyIds.SpiritStone: return Stats.SpiritStonePerSec;
                default: return BigNumber.Zero;
            }
        }

        /// <summary>Dynamic pricing: current rate x seconds when rewardTimeSeconds is set, otherwise a fixed amount; rounded.</summary>
        BigNumber ComputeDynamicReward(string rewardId, double rewardCount, double rewardTimeSeconds)
        {
            if (rewardTimeSeconds > 0)
            {
                BigNumber rate = GetPerSecRate(rewardId);
                if (!rate.IsZero) return (rate * rewardTimeSeconds).Rounded();
            }

            return new BigNumber(rewardCount).Rounded();
        }

        /// <summary>Instant-resource settlement amount for an encounter (EncounterRow semantics, backward compatible).</summary>
        BigNumber ComputeEncounterReward(EncounterRow row)
            => row == null ? BigNumber.Zero : ComputeDynamicReward(row.rewardId, row.rewardCount, row.rewardTimeSeconds);

        /// <summary>Use a pill: recompute stats immediately after the buff applies.</summary>
        public bool UsePill(string pillId)
        {
            if (!Pills.Use(pillId)) return false;
            Quests.Advance(QuestMetrics.PillUse);

            // Breakthrough-success pills (legacy foundation-pill mechanic, unused by config) attach no buff, only a one-off bonus.
            if (Configs.Pills.TryGet(pillId, out PillRow pill) && pill.useKind == PillUseKinds.BreakthroughChance)
            {
                // 突破丹的效果值来自效果子表（当前无配置使用，保留通道）
                IReadOnlyList<PillEffectRow> effects = Pills.EffectsOf(pillId);
                if (effects.Count > 0 && effects[0] != null) AddBreakthroughBonus(effects[0].effectValue);
                return true;
            }

            RebuildStats();
            return true;
        }

        /// <summary>Add breakthrough success bonus (clamped to the cap).</summary>
        public void AddBreakthroughBonus(double value)
        {
            if (value <= 0) return;

            BreakthroughBonus += value;
            if (BreakthroughBonus > MaxBreakthroughChance) BreakthroughBonus = MaxBreakthroughChance;
        }

        public void ClearBreakthroughBonus() => BreakthroughBonus = 0;

        // ---------------- Sub-realm failure-streak pity (M1) ----------------

        /// <summary>Current sub-realm failure streak (UI shows "resolute, next one is guaranteed").</summary>
        public int SubBreakthroughFailStreak => Save.run.subFailStreak;

        /// <summary>After 2 failures the next sub-realm breakthrough is guaranteed (no dice roll, so variance cannot punish indefinitely).</summary>
        public bool IsNextSubBreakthroughGuaranteed => Save.run.subFailStreak >= SubBreakthroughGuaranteeAfterFails;

        /// <summary>Failures before the guarantee (GameConfig.subBreakthroughGuaranteeAfterFails, default 2, added in E2).</summary>
        int SubBreakthroughGuaranteeAfterFails
            => Configs.Settings.subBreakthroughGuaranteeAfterFails > 0
                ? Configs.Settings.subBreakthroughGuaranteeAfterFails
                : 2;

        /// <summary>Pity threshold for the UI ("failures N/2") — P0-3 pity visualization.</summary>
        public int SubBreakthroughPityTarget => SubBreakthroughGuaranteeAfterFails;

        /// <summary>Extra refund ratio per additional failure (GameConfig.subBreakthroughKeepEscalationPerFail, default 0.15).</summary>
        double SubBreakthroughKeepEscalationPerFail
            => Configs.Settings.subBreakthroughKeepEscalationPerFail > 0
                ? Configs.Settings.subBreakthroughKeepEscalationPerFail
                : 0.15;

        /// <summary>Refund ratio after the streak-th failure: base (1 - failLoss) + 15% per streak, capped at 100%.</summary>
        double SubBreakthroughFailKeep(int streak)
        {
            double keep = 1.0 - Realms.SubBreakthroughFailLoss;
            keep += (streak - 1) * SubBreakthroughKeepEscalationPerFail;
            return System.Math.Min(1.0, System.Math.Max(0.0, keep));
        }

        // ---------------- Sub-realm breakthrough (probabilistic) ----------------

        /// <summary>Whether a sub-realm breakthrough can be attempted right now.</summary>
        public bool CanAttemptSubBreakthrough
            => Realms.CanAttemptSubBreakthrough(Currencies.Get(CurrencyIds.Cultivation));

        /// <summary>
        /// Sub-realm breakthrough: pay the cost first, then roll against the success rate.
        /// Success -> advance one tier; failure -> refund most of the cost (more with a longer streak), never drop realm or tier.
        /// Pity: after 2 failures the next attempt is guaranteed.
        /// Returns false when preconditions are unmet (not enough cultivation / already at max tier / no next realm) without charging anything.
        /// </summary>
        public bool TrySubBreakthrough(out bool success)
        {
            success = false;

            if (!CanAttemptSubBreakthrough) return false;

            BigNumber cost = Realms.GetSubBreakthroughRequirement();
            if (!Currencies.TrySpend(CurrencyIds.Cultivation, cost)) return false;

            double chance = Realms.GetSubBreakthroughChance() + BreakthroughBonus;
            if (chance > MaxBreakthroughChance) chance = MaxBreakthroughChance;

            // A consumed pill must be spent regardless of success or failure.
            ClearBreakthroughBonus();

            double roll = RandomSource != null ? RandomSource() : 1.0;
            if (IsNextSubBreakthroughGuaranteed || roll < chance)
            {
                Realms.AdvanceSubLevel();
                Save.run.subFailStreak = 0;
                success = true;
            }
            else
            {
                Save.run.subFailStreak++;

                // Failure loses only part of the cultivation, never a tier or realm; a longer streak loses less.
                double keep = SubBreakthroughFailKeep(Save.run.subFailStreak);
                if (keep > 0)
                {
                    BigNumber refund = (cost * keep).Rounded();
                    Currencies.Add(CurrencyIds.Cultivation, refund);

                    // 失败返还是"退回已扣的修为"，不是新获得的修为：从累计里扣回去，避免反复失败把累计刷高。
                    _totalCultivationGained = _totalCultivationGained - refund;
                    if (_totalCultivationGained.IsNegative) _totalCultivationGained = BigNumber.Zero;

                    // 跨飞升累计同理：返还若留在累计里，反复失败就能把"累计赚取"刷高。
                    _totalCultivationEarned = _totalCultivationEarned - refund;
                    if (_totalCultivationEarned.IsNegative) _totalCultivationEarned = BigNumber.Zero;
                }
            }

            Events.Publish(new SubBreakthroughFinished(success, chance));
            return true;
        }

        /// <summary>
        /// Fully automatic advancement (since 2026-11-24, after the breakthrough button was hidden: enough cultivation advances one step):
        /// - below max tier: enough cultivation for the next tier -> pay and advance one tier (guaranteed, no dice, no pill bonus, no settlement event);
        /// - at max tier: cultivation reaches the realm threshold -> pay it and enter the next realm directly (guaranteed, no battle, no boss rewards;
        ///   the battle and manual paths remain in TrySubBreakthrough / StartBreakthroughBattle).
        ///
        /// Differences from manual breakthrough (TrySubBreakthrough), do not mix them up:
        /// - no dice roll and no foundation-pill bonus (reserved for manual breakthrough);
        /// - does not raise SubBreakthroughFinished / BattleFinished — automatic advancement is progress, it happens silently.
        ///
        /// Master switch: fully disabled when GameConfig.autoSubLevelMaxOrder is 0 or less (manual flow returns).
        /// Every cultivation growth entry (Tick / tap / offline settlement / encounter) and load initialization must call it,
        /// keeping CanAttemptSubBreakthrough / CanChallengeBreakthrough always false for the player (no Breakthrough button in the UI).
        /// </summary>
        public void AutoAdvanceSubLevels()
        {
            if (Configs.Settings.autoSubLevelMaxOrder <= 0) return;

            // Defensive cap: at most 7 realms x 12 tiers per call; a broken config (threshold 0 etc.) must not cause an infinite loop.
            const int maxSteps = 128;
            for (int i = 0; i < maxSteps; i++)
            {
                if (!Realms.IsMaxSubLevel)
                {
                    BigNumber cost = Realms.GetSubBreakthroughRequirement();
                    if (cost.IsZero || !Currencies.TrySpend(CurrencyIds.Cultivation, cost)) break;
                    Realms.AdvanceSubLevel();
                    continue;
                }

                if (!Realms.HasNextRealm) break;

                BigNumber requirement = Realms.GetBreakthroughRequirement();
                if (requirement.IsZero || !Currencies.TrySpend(CurrencyIds.Cultivation, requirement)) break;

                AdvanceRealmSilently();
            }
        }

        /// <summary>
        /// Automatically enter the next realm: reuses the tribulation-victory path for quest / codex registration and stat recompute,
        /// but settles no battle, raises no BattleFinished and grants no boss rewards.
        /// </summary>
        void AdvanceRealmSilently()
        {
            string bossId = Realms.Current.bossId;
            if (!Realms.AdvanceToNextRealm(out _)) return;

            RebuildStats();
            Unlocks.Refresh();
            ApplyLingQiEcho();

            // Entering a realm counts as a successful breakthrough: register quest / codex via the victory path (the battle itself is still a separate event).
            Quests.Advance(QuestMetrics.Breakthrough);
            Quests.Raise(QuestMetrics.Realm, Realms.Order);
            Codex.ObserveCurrentRealm();
            if (!string.IsNullOrEmpty(bossId)) Codex.ObserveBoss(bossId);

            // Realm-entry opportunity (A5): force one current-pool encounter when crossing a realm, so the player immediately sees new content.
            Encounters.OfferGuaranteed();
        }

        /// <summary>
        /// Ling-qi echo (P0-2): on realm advancement, per-second rate x lingQiEchoMultiplier, decaying linearly back to x1 within lingQiEchoSeconds.
        /// Triggers only on realm advancement (not tier-ups), costs no cultivation; uses the buff path and never enters the combat-power base.
        /// </summary>
        public void ApplyLingQiEcho()
        {
            double seconds = Configs.Settings.lingQiEchoSeconds;
            double multiplier = Configs.Settings.lingQiEchoMultiplier;
            if (seconds <= 0 || multiplier <= 1) return;

            Buffs.ApplyDecaying("lingqi_echo", StatIds.CultivationPerSec, 3, multiplier, 1.0, seconds);
            RebuildStats();
        }

        /// <summary>Artifact dropped by the last secret-realm kill (for the UI hint); null when none.</summary>
        public ArtifactRow LastArtifactDrop { get; private set; }

        /// <summary>Last dropped artifact instance (with affixes, for the T9 acquisition popup); null when none.</summary>
        public ArtifactInstanceSave LastArtifactInstance { get; private set; }

        /// <summary>Herb dropped by the last secret-realm kill (for the UI hint); HasDrop = false when none.</summary>
        public HerbDrop LastHerbDrop { get; private set; }

        /// <summary>Skill dropped by the last secret-realm kill (for the UI hint); null when none.</summary>
        public SkillRow LastSkillDrop { get; private set; }

        /// <summary>Actual reward from the last secret-realm kill (fixed per Boss.csv, for the settlement popup).</summary>
        public BigNumber LastSecretReward => Secrets.LastReward;

        // ---------------- 秘境掉落概率（2026-12-06 改版） ----------------

        /// <summary>秘境胜利后掉草药的权重；配置缺失时按 40%。</summary>
        public double SecretHerbDropChance => NormalizeChance(Configs.Settings.secretHerbDropChance, 0.4);

        /// <summary>秘境胜利后掉功法的权重；配置缺失时按 25%。</summary>
        public double SecretSkillDropChance => NormalizeChance(Configs.Settings.secretSkillDropChance, 0.25);

        /// <summary>秘境胜利后掉法宝的权重；配置缺失时按 25%。</summary>
        public double SecretArtifactDropChance => NormalizeChance(Configs.Settings.secretArtifactDropChance, 0.25);

        static double NormalizeChance(double configured, double fallback)
            => configured > 0 ? Math.Min(1.0, configured) : fallback;

        /// <summary>Challenge a secret-realm boss: on victory, pays the fixed spirit-stone reward from Boss.csv, records quest progress, lights the codex, and rolls one secret loot (herb / skill / artifact / nothing).</summary>
        public BattleOutcome? ChallengeSecret(BossRow boss)
        {
            LastArtifactDrop = null;
            LastArtifactInstance = null;
            LastHerbDrop = default;
            LastSkillDrop = null;
            BattleOutcome? outcome = Secrets.Challenge(boss);
            if (outcome != null && outcome.Value.Victory)
            {
                Quests.Advance(QuestMetrics.Secret);
                Codex.ObserveBoss(boss != null ? boss.id : outcome.Value.BossId);
                RollSecretLoot(boss);
            }
            return outcome;
        }

        /// <summary>
        /// 一次秘境胜利只做一次三选一：草药 / 功法 / 法宝；三者权重之和不足 100% 的部分为「只掉灵石」。
        /// 功法与法宝的品级再按 Boss 阶序查境界权重表（凡;上;珍;仙）。
        /// </summary>
        void RollSecretLoot(BossRow boss)
        {
            if (boss == null) return;

            double herbChance = SecretHerbDropChance;
            double skillChance = SecretSkillDropChance;
            double artifactChance = SecretArtifactDropChance;

            double roll = RandomSource();
            if (roll < herbChance)
            {
                DropHerb(boss);
                return;
            }

            if (roll < herbChance + skillChance)
            {
                LastSkillDrop = RollSkillDrop(boss);
                return;
            }

            if (roll < herbChance + skillChance + artifactChance)
                RollArtifactDrop(boss);
        }

        /// <summary>On secret-realm victory, add the boss's herb to the inventory (item ID = herb ID, sharing the pill inventory).</summary>
        void DropHerb(BossRow boss)
        {
            if (boss == null || string.IsNullOrEmpty(boss.herbDropId) || boss.herbDropCount <= 0) return;
            if (!Configs.Herbs.TryGet(boss.herbDropId, out HerbRow herb)) return;
            if (!Inventory.TryAdd(boss.herbDropId, boss.herbDropCount)) return;

            LastHerbDrop = new HerbDrop(herb, boss.herbDropCount);
        }

        /// <summary>Dropped artifact of a boss (config acquireType=2 and matching dropBossId).</summary>
        public ArtifactRow FindDropArtifact(string bossId)
        {
            if (string.IsNullOrEmpty(bossId)) return null;
            foreach (ArtifactRow row in Configs.Artifacts.Rows)
            {
                if (row.acquireType == 2 && row.dropBossId == bossId) return row;
            }
            return null;
        }

        /// <summary>Tier pool of a boss's dropped artifacts (T6): all artifacts with acquireType=2 and matching dropBossId.</summary>
        public List<ArtifactRow> GetArtifactDropPool(string bossId)
        {
            var pool = new List<ArtifactRow>();
            if (string.IsNullOrEmpty(bossId)) return pool;
            foreach (ArtifactRow row in Configs.Artifacts.Rows)
            {
                if (row != null && row.acquireType == 2 && row.dropBossId == bossId) pool.Add(row);
            }
            return pool;
        }

        /// <summary>
        /// Unified artifact-instance grant entry (T6): add the uid to inventory + roll affixes via the T3 generator + light up the codex.
        /// Secret-realm drops / quest / encounter rewards all go through here (the market uses MarketSystem.GrantArtifact with the same affix roll).
        /// </summary>
        ArtifactInstanceSave GrantArtifactInstance(string artifactId, Func<double> randomSource = null)
        {
            var inst = new ArtifactInstanceSave
            {
                uid = ArtifactInstanceSave.NextUid(Save.meta.artifactInstances),
                id = artifactId,
            };

            Func<double> roll = randomSource ?? RandomSource;
            if (Configs.Artifacts.TryGet(artifactId, out ArtifactRow row) && Configs.ArtifactAffixTiers != null)
                inst.affixes.AddRange(ArtifactAffixGenerator.Generate(
                    row.qualityTier, Configs.ArtifactAffixTiers, () => roll()));

            Save.meta.artifactInstances.Add(inst);
            if (!Save.meta.seenArtifacts.Contains(artifactId)) Save.meta.seenArtifacts.Add(artifactId);
            Codex.ObserveArtifact(artifactId);
            TouchArtifactCount();
            return inst;
        }

        /// <summary>Collected (dropped) artifacts.</summary>
        public bool IsArtifactCollected(string artifactId)
            => Save.meta.seenArtifacts != null && Save.meta.seenArtifacts.Contains(artifactId);

        /// <summary>
        /// 开局/飞升赠送（2026-12-10）：凡品功法与凡阶法宝各随机一件，功法按授予规则进首个空槽、法宝入库存（不自动上阵）。
        /// 只在真·新档（GameBootstrap 无存档）与飞升重置后由调用方触发，读老档不重复发放。
        /// </summary>
        public void GrantStarterKit()
        {
            var skills = new List<SkillRow>();
            foreach (SkillRow row in Configs.Skills.Rows)
            {
                if (row != null && row.quality == 1 && SkillLoadout.IsRealmUnlocked(row)) skills.Add(row);
            }
            if (skills.Count > 0)
            {
                SkillRow picked = skills[_starterRandom.Next(skills.Count)];
                SkillLoadout.GrantOwned(picked.id);
            }

            var artifacts = new List<ArtifactRow>();
            foreach (ArtifactRow row in Configs.Artifacts.Rows)
            {
                if (row != null && row.qualityTier == 1) artifacts.Add(row);
            }
            if (artifacts.Count > 0)
            {
                ArtifactRow picked = artifacts[_starterRandom.Next(artifacts.Count)];
                GrantArtifactInstance(picked.id, () => _starterRandom.NextDouble());
            }

            RebuildStats();
        }

        // ---------------- Artifact equip slots (T9: three equipped slots, equip / unequip) ----------------

        /// <summary>Look up an inventory instance by uid (for UI details; null when absent).</summary>
        public ArtifactInstanceSave GetArtifactInstance(long uid) => FindArtifactInstance(uid);

        /// <summary>Inventory instance snapshot (acquisition order; the UI grid walks it directly; returns references, read-only).</summary>
        public List<ArtifactInstanceSave> GetArtifactInventory()
        {
            var list = new List<ArtifactInstanceSave>();
            if (Save.meta.artifactInstances == null) return list;
            foreach (ArtifactInstanceSave inst in Save.meta.artifactInstances)
            {
                if (inst != null && !string.IsNullOrEmpty(inst.id)) list.Add(inst);
            }
            return list;
        }

        /// <summary>Equip slot holding this instance (0~2); -1 when not equipped.</summary>
        public int GetArtifactEquipSlot(long uid)
        {
            if (Save.run.equippedArtifactIds == null) return -1;
            string text = uid.ToString();
            for (int i = 0; i < Save.run.equippedArtifactIds.Count; i++)
            {
                if (Save.run.equippedArtifactIds[i] == text) return i;
            }
            return -1;
        }

        public bool IsArtifactEquipped(long uid) => GetArtifactEquipSlot(uid) >= 0;

        /// <summary>Instance in a given equip slot; null for an empty slot or a stale reference.</summary>
        public ArtifactInstanceSave GetEquippedArtifact(int slot)
        {
            if (Save.run.equippedArtifactIds == null) return null;
            if (slot < 0 || slot >= Save.run.equippedArtifactIds.Count) return null;
            string text = Save.run.equippedArtifactIds[slot];
            if (string.IsNullOrEmpty(text) || !long.TryParse(text, out long uid)) return null;
            return FindArtifactInstance(uid);
        }

        /// <summary>Index of the first empty equip slot; -1 when all three are full.</summary>
        public int GetFirstEmptyArtifactSlot()
        {
            Save.EnsureArtifactSlots();
            for (int i = 0; i < Save.run.equippedArtifactIds.Count; i++)
            {
                if (string.IsNullOrEmpty(Save.run.equippedArtifactIds[i])) return i;
            }
            return -1;
        }

        /// <summary>
        /// Equip an inventory instance into the given slot. Fails on an out-of-range slot or a missing instance; if the same instance sits in another slot it is moved out first (one instance per slot);
        /// the previous occupant returns to inventory (never destroyed). Recomputes stats on success so the equip takes effect immediately.
        /// </summary>
        public bool TryEquipArtifact(long uid, int slot)
        {
            if (slot < 0 || slot >= ArtifactInstanceSave.EquippedSlotCount) return false;

            ArtifactInstanceSave inst = FindArtifactInstance(uid);
            if (inst == null || string.IsNullOrEmpty(inst.id)) return false;

            Save.EnsureArtifactSlots();

            int current = GetArtifactEquipSlot(uid);
            if (current >= 0 && current != slot) Save.run.equippedArtifactIds[current] = string.Empty;

            Save.run.equippedArtifactIds[slot] = uid.ToString();
            RebuildStats();
            return true;
        }

        /// <summary>Unequip a slot; false for an empty slot or an out-of-range index.</summary>
        public bool TryUnequipArtifact(int slot)
        {
            if (slot < 0 || slot >= ArtifactInstanceSave.EquippedSlotCount) return false;

            Save.EnsureArtifactSlots();
            if (string.IsNullOrEmpty(Save.run.equippedArtifactIds[slot])) return false;

            Save.run.equippedArtifactIds[slot] = string.Empty;
            RebuildStats();
            return true;
        }

        // ---------------- Artifact fuse / salvage (T5, design §4 / §9-6 / §9-7) ----------------

        /// <summary>Salvage rule by tier (spirit-stone yield); null when the table entry is missing.</summary>
        DecomposeRuleRow FindDecomposeRule(int qualityTier)
        {
            if (Configs.ArtifactDecomposeRules == null) return null;
            foreach (DecomposeRuleRow row in Configs.ArtifactDecomposeRules.Rows)
            {
                if (row != null && row.tier == qualityTier) return row;
            }
            return null;
        }

        /// <summary>Find an inventory instance by uid (meta layer).</summary>
        ArtifactInstanceSave FindArtifactInstance(long uid)
        {
            if (Save.meta.artifactInstances == null) return null;
            foreach (ArtifactInstanceSave inst in Save.meta.artifactInstances)
            {
                if (inst != null && inst.uid == uid) return inst;
            }
            return null;
        }

        /// <summary>
        /// 预览一次融合（设计 §4）：逐条给出处置与附生率；主法宝槽满时返回可选的换属性来源 / 目标。
        /// 与执行共用同一份判定，杜绝「预览数字和实际骰子不一致」。
        /// </summary>
        public ArtifactFusePlan PreviewFuseArtifact(long mainUid, long materialUid,
            string swapSourceStatId = null, string swapTargetStatId = null)
        {
            ArtifactInstanceSave main = FindArtifactInstance(mainUid);
            ArtifactInstanceSave material = FindArtifactInstance(materialUid);
            if (main == null || material == null || mainUid == materialUid) return new ArtifactFusePlan();
            if (string.IsNullOrEmpty(main.id) || !Configs.Artifacts.TryGet(main.id, out ArtifactRow mainRow)) return new ArtifactFusePlan();
            if (string.IsNullOrEmpty(material.id) || !Configs.Artifacts.TryGet(material.id, out ArtifactRow materialRow)) return new ArtifactFusePlan();

            return ArtifactFusionResolver.Resolve(main, mainRow, material, materialRow,
                Configs.ArtifactFuseRates, swapSourceStatId, swapTargetStatId);
        }

        /// <summary>
        /// 融合（设计 §4.2~§4.4）：素材每条词条独立掷骰；只要存在可判定词条，素材就整件消耗。
        /// 同属性只升不降；槽满时可用素材的不同属性词条替换玩家指定的一条主法宝词条（允许降档）。
        /// 任一条成功 → 主法宝幸运值清零；全部失败 → 幸运值 +保底值 × 判定条数。
        /// 零可判定词条时拒绝且不消耗素材（修复旧实现会白吃素材的漏洞）。
        /// </summary>
        public ArtifactFuseResult FuseArtifact(long mainUid, long materialUid,
            string swapSourceStatId = null, string swapTargetStatId = null)
        {
            var result = new ArtifactFuseResult();
            if (mainUid == materialUid) { result.reason = "主法宝与素材不能是同一件"; return result; }

            ArtifactInstanceSave main = FindArtifactInstance(mainUid);
            ArtifactInstanceSave material = FindArtifactInstance(materialUid);
            if (main == null || material == null) { result.reason = "法宝不存在"; return result; }
            if (IsArtifactEquipped(materialUid)) { result.reason = "上阵法宝不能作素材"; return result; }
            if (string.IsNullOrEmpty(main.id) || !Configs.Artifacts.TryGet(main.id, out ArtifactRow mainRow)) { result.reason = "主法宝配置缺失"; return result; }
            if (string.IsNullOrEmpty(material.id) || !Configs.Artifacts.TryGet(material.id, out ArtifactRow materialRow)) { result.reason = "素材配置缺失"; return result; }

            if (main.affixes == null) main.affixes = new List<ArtifactAffixSave>();

            ArtifactFusePlan plan = ArtifactFusionResolver.Resolve(main, mainRow, material, materialRow,
                Configs.ArtifactFuseRates, swapSourceStatId, swapTargetStatId);
            result.plan = plan;
            result.luckAtStart = plan.luckAtStart;
            if (plan.rolls.Count == 0)
            {
                result.reason = "没有可附生的词条";
                result.luckAfter = main.fuseLuck;
                return result;
            }

            int success = 0;
            foreach (ArtifactFuseRoll roll in plan.rolls)
            {
                bool hit = RandomSource() * 100.0 < roll.ratePercent;
                roll.success = hit;
                if (!hit) continue;

                success++;
                ApplyFuseRoll(main, roll);
            }

            int pity = Math.Max(0, Configs.Settings.artifactFusePityPercent);
            if (success > 0)
                main.fuseLuck = 0;
            else
                main.fuseLuck = Math.Min(100, main.fuseLuck + pity * plan.rolls.Count);

            result.luckAfter = main.fuseLuck;
            result.successCount = success;
            result.failCount = plan.rolls.Count - success;
            result.ok = true;

            ConsumeArtifactInstance(materialUid);
            Quests.Advance(QuestMetrics.Fuse);
            RebuildStats();
            return result;
        }

        /// <summary>应用一条成功的判定：进空槽 / 升档 / 替换换属性目标。</summary>
        void ApplyFuseRoll(ArtifactInstanceSave main, ArtifactFuseRoll roll)
        {
            switch (roll.kind)
            {
                case ArtifactFuseKind.New:
                    main.affixes.Add(new ArtifactAffixSave { statId = roll.statId, tier = roll.tier });
                    break;
                case ArtifactFuseKind.Upgrade:
                    if (roll.targetIndex >= 0 && roll.targetIndex < main.affixes.Count && main.affixes[roll.targetIndex] != null)
                        main.affixes[roll.targetIndex].tier = roll.tier;
                    break;
                case ArtifactFuseKind.Swap:
                    if (roll.targetIndex >= 0 && roll.targetIndex < main.affixes.Count)
                        main.affixes[roll.targetIndex] = new ArtifactAffixSave { statId = roll.statId, tier = roll.tier };
                    break;
            }
        }

        /// <summary>兼容旧调用点 / 旧测试：等价于无换属性的融合是否成功。</summary>
        public bool TryFuseArtifact(long mainUid, long materialUid) => FuseArtifact(mainUid, materialUid).ok;

        /// <summary>
        /// Salvage (design §9-6): unequipped inventory artifacts convert to spirit stones by tier; the instance and all its affixes are consumed.
        /// Equipped artifacts cannot be salvaged (unequip first).
        /// </summary>
        public bool TryDecomposeArtifact(long uid)
        {
            ArtifactInstanceSave inst = FindArtifactInstance(uid);
            if (inst == null || string.IsNullOrEmpty(inst.id) || !Configs.Artifacts.TryGet(inst.id, out ArtifactRow row)) return false;
            if (Save.run.equippedArtifactIds != null && Save.run.equippedArtifactIds.Contains(uid.ToString())) return false;

            DecomposeRuleRow rule = FindDecomposeRule(row.qualityTier);
            if (rule != null && rule.decomposeStone > 0)
                Currencies.Add(CurrencyIds.SpiritStone, new BigNumber(rule.decomposeStone));

            ConsumeArtifactInstance(uid);
            Quests.Advance(QuestMetrics.Decompose);
            RebuildStats();
            return true;
        }

        /// <summary>Remove an instance and clear any equip slot pointing to it (defensive: fuse materials / salvage targets should not be equipped).</summary>
        void ConsumeArtifactInstance(long uid)
        {
            if (Save.meta.artifactInstances != null)
            {
                for (int i = Save.meta.artifactInstances.Count - 1; i >= 0; i--)
                {
                    ArtifactInstanceSave inst = Save.meta.artifactInstances[i];
                    if (inst != null && inst.uid == uid)
                    {
                        Save.meta.artifactInstances.RemoveAt(i);
                        break;
                    }
                }
            }

            if (Save.run.equippedArtifactIds != null)
            {
                for (int i = 0; i < Save.run.equippedArtifactIds.Count; i++)
                {
                    if (Save.run.equippedArtifactIds[i] == uid.ToString())
                        Save.run.equippedArtifactIds[i] = string.Empty;
                }
            }

            TouchArtifactCount();
        }

        /// <summary>同步「同时拥有法宝件数」峰值指标（库存增减后调用；峰值只升不降）。</summary>
        void TouchArtifactCount()
        {
            int count = 0;
            if (Save.meta.artifactInstances != null)
            {
                foreach (ArtifactInstanceSave inst in Save.meta.artifactInstances)
                {
                    if (inst != null && !string.IsNullOrEmpty(inst.id)) count++;
                }
            }
            Quests.Raise(QuestMetrics.ArtifactOwn, count);
        }

        // ---------------- 秘境掉落品级（按 Boss 阶序查表） ----------------

        /// <summary>内置 8 行境界品质权重（凡;上;珍;仙）：炼气 → 大乘。</summary>
        const string SecretQualityWeightsFallback =
            "80;19;0.9;0.1|70;28;1.5;0.5|60;30;8;2|50;35;10;5|20;40;33;7|20;30;41;9|10;40;50;10|8;22;55;15";

        double[][] _secretQualityWeights;

        double[][] SecretQualityWeights()
        {
            if (_secretQualityWeights != null) return _secretQualityWeights;

            string raw = Configs.Settings.secretDropQualityWeightsByRealm;
            if (string.IsNullOrEmpty(raw)) raw = SecretQualityWeightsFallback;

            var groups = new List<double[]>();
            foreach (string part in raw.Split('|'))
            {
                double[] weights = ParseSecretQualityWeights(part);
                if (weights != null) groups.Add(weights);
            }

            if (groups.Count == 0)
            {
                foreach (string part in SecretQualityWeightsFallback.Split('|'))
                {
                    double[] weights = ParseSecretQualityWeights(part);
                    if (weights != null) groups.Add(weights);
                }
            }

            _secretQualityWeights = groups.ToArray();
            return _secretQualityWeights;
        }

        static double[] ParseSecretQualityWeights(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            string[] cells = text.Split(';');
            if (cells.Length < 4) return null;

            var weights = new double[4];
            for (int i = 0; i < 4; i++)
            {
                if (!double.TryParse(cells[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out weights[i]))
                    return null;
                weights[i] = Math.Max(weights[i], 0);
            }
            return weights;
        }

        /// <summary>按 Boss 阶序掷品级（1 凡 / 2 上 / 3 珍 / 4 仙）；阶序超出表行数时取最后一行。</summary>
        int RollSecretTier(BossRow boss)
        {
            double[][] groups = SecretQualityWeights();
            if (groups.Length == 0) return 1;

            int realmOrder = Secrets.RealmOrder(boss);
            if (realmOrder <= 0) realmOrder = 1;
            double[] weights = groups[Math.Clamp(realmOrder - 1, 0, groups.Length - 1)];

            double total = 0;
            foreach (double weight in weights) total += weight;
            if (total <= 0) return 1;

            double roll = RandomSource() * total;
            double acc = 0;
            for (int i = 0; i < weights.Length; i++)
            {
                acc += weights[i];
                if (roll < acc) return i + 1;
            }
            return weights.Length;
        }

        int PickIndex(int count)
        {
            if (count <= 0) return 0;
            int idx = (int)(RandomSource() * count);
            if (idx >= count) idx = count - 1;
            return idx < 0 ? 0 : idx;
        }

        List<ArtifactRow> ArtifactPoolByTier(int tier)
        {
            var pool = new List<ArtifactRow>();
            foreach (ArtifactRow row in Configs.Artifacts.Rows)
            {
                if (row != null && row.qualityTier == tier) pool.Add(row);
            }
            return pool;
        }

        List<SkillRow> SkillPoolByTier(int tier)
        {
            var pool = new List<SkillRow>();
            foreach (SkillRow row in Configs.Skills.Rows)
            {
                if (row != null && row.quality == tier) pool.Add(row);
            }
            return pool;
        }

        /// <summary>
        /// 秘境法宝掉落：按 Boss 阶序掷品级后从该品级全库抽一件（重复件照掉，留作融合素材）。
        /// 取消旧垫刀：概率固定为三选一里的法宝权重。品级池为空时向下顺延。
        /// </summary>
        ArtifactRow RollArtifactDrop(BossRow boss)
        {
            if (boss == null) return null;

            int tier = RollSecretTier(boss);
            List<ArtifactRow> pool = ArtifactPoolByTier(tier);
            for (int fallback = tier - 1; pool.Count == 0 && fallback >= 1; fallback--)
                pool = ArtifactPoolByTier(fallback);
            if (pool.Count == 0) return null;

            ArtifactRow picked = pool[PickIndex(pool.Count)];
            if (picked == null) return null;

            LastArtifactDrop = picked;
            LastArtifactInstance = GrantArtifactInstance(picked.id);
            RebuildStats();
            return picked;
        }

        /// <summary>秘境功法掉落：按 Boss 阶序掷品级后从该品级全库抽一本；重复掉落只增加副本。</summary>
        SkillRow RollSkillDrop(BossRow boss)
        {
            if (boss == null) return null;

            int tier = RollSecretTier(boss);
            List<SkillRow> pool = SkillPoolByTier(tier);
            for (int fallback = tier - 1; pool.Count == 0 && fallback >= 1; fallback--)
                pool = SkillPoolByTier(fallback);
            if (pool.Count == 0) return null;

            SkillRow picked = pool[PickIndex(pool.Count)];
            if (picked == null || !SkillLoadout.GrantCopy(picked.id)) return null;
            return picked;
        }

        /// <summary>Challenge the current tower floor; milestone bonuses must take effect immediately on victory.</summary>
        public BattleOutcome? ChallengeTower()
        {
            BattleOutcome? outcome = Tower.Challenge();
            if (outcome != null && outcome.Value.Victory)
            {
                RebuildStats();
                // Tower floor is a peak metric: raise only, never accumulate.
                Quests.Raise(QuestMetrics.Tower, Tower.ClearedFloor);
            }
            return outcome;
        }

        /// <summary>Sweep the highest cleared tower floor.</summary>
        public BigNumber SweepTower() => Tower.Sweep();

        /// <summary>
        /// Auto-cultivate switch (design 9). When off, idle play no longer gains cultivation, but manual taps still work;
        /// offline settlement always assumes auto and ignores this switch.
        /// </summary>
        public bool AutoCultivate { get; set; } = true;

        /// <summary>Advance one fixed step (called by the ticker).</summary>
        public void Tick(double deltaSeconds)
        {
            if (AutoCultivate) Cultivation.Tick(deltaSeconds);

            // Recompute stats when a pill expires, otherwise the bonus would stay attached forever.
            if (Buffs.Tick(deltaSeconds)) RebuildStats();

            // The ad boost crosses its deadline in real time: recompute stats at that moment (the only online recompute needed).
            bool adBonusActive = AdBonusActive;
            if (adBonusActive != _adBonusWasActive)
            {
                _adBonusWasActive = adBonusActive;
                RebuildStats();
            }

            // 加成期间自动打坐（不需要手点）：按固定间隔自动点一次，单帧最多补 10 次，
            // 避免卡顿或切回前台后一次性补出几百次点击。
            if (adBonusActive)
            {
                _adAutoTapAccumulator += deltaSeconds;
                int autoTaps = 0;
                while (_adAutoTapAccumulator >= AdAutoTapIntervalSeconds && autoTaps < 10)
                {
                    _adAutoTapAccumulator -= AdAutoTapIntervalSeconds;
                    autoTaps++;
                    BigNumber gain = TapCultivate(countQuest: false);
                    // 与手点同一份表现数据：UI 收到后照常出飘字、点击涟漪、暴击人物中心爆发与震屏。
                    AutoTapped?.Invoke(gain, LastTapStoneGain, LastTapCritical, LastTapStoneCritical);
                }
                if (autoTaps >= 10) _adAutoTapAccumulator = 0;
            }
            else
            {
                _adAutoTapAccumulator = 0;
            }

            // Record the run's peak cultivation: ascension rewards use the peak, so resetting on breakthrough never loses value.
            BigNumber cultivation = Currencies.Get(CurrencyIds.Cultivation);
            if (cultivation > _peakCultivation) _peakCultivation = cultivation;

            // Auto-advance a tier when enough cultivation is accumulated; at max tier with the realm threshold met, enter the next realm directly.
            // (Record the peak before advancing so the cost does not reduce it.)
            AutoAdvanceSubLevels();

            // Production changes may unlock new features (currently realm-based; kept for a future cultivation-threshold unlock).
            Unlocks.Refresh();

            // Encounter: throw one at random when due (EncounterOffered is published by the system itself).
            Encounters.Tick(deltaSeconds);
        }

        /// <summary>
        /// Offline settlement: catch up on gains since the last save.
        /// Pills are excluded for the whole window (2026-12-01 rule); the ad boost is UTC-ticks absolute-time state,
        /// which expires naturally inside the offline window -> OfflineCalculator integrates in segments before / after the cutoff.
        /// </summary>
        public OfflineResult ApplyOffline(long lastSavedUnixSeconds, long nowUnixSeconds)
        {
            double capSeconds = Configs.Settings.offlineCapHours * 3600.0;

            // 离线效率：按在线自动秒产的百分比结算（2026-12-06 由 100% 下调为 50%，修为与灵石同比例）。
            // <= 0 视为关闭离线收益；提前返回前必须恢复属性，否则丹药 buff 会一直缺失。
            double efficiency = Configs.Settings.offlineEfficiencyPercent;
            if (efficiency <= 0)
            {
                RebuildStats();
                return OfflineResult.Empty;
            }

            if (efficiency > 1) efficiency = 1;
            BigNumber efficiencyFactor = new BigNumber(efficiency);

            // First take the base rate (no pills, no ad), then the boosted rate (no pills, ad active), finally restore normal stats.
            RebuildStats(includePillBuffs: false, includeAdBonus: false);
            BigNumber cultivationBaseRate = Stats.CultivationPerSec * efficiencyFactor;
            BigNumber stoneBaseRate = Stats.SpiritStonePerSec * efficiencyFactor;

            RebuildStats(includePillBuffs: false, includeAdBonus: true);
            BigNumber cultivationAdRate = Stats.CultivationPerSec * efficiencyFactor;
            BigNumber stoneAdRate = Stats.SpiritStonePerSec * efficiencyFactor;

            RebuildStats();

            // Ad-boost cutoff as Unix seconds (0 = old save / no boost); when it does not overlap the offline window, fall back to the full base rate.
            double adBonusEndUnix = (Save.run.adBonusUntilUtcTicks - UnixEpochTicks) / (double)TimeSpan.TicksPerSecond;
            bool adBonusOverlaps = Save.run.adBonusUntilUtcTicks > 0 && adBonusEndUnix > lastSavedUnixSeconds;

            BigNumber CultivationRateAt(double elapsed) =>
                adBonusOverlaps && lastSavedUnixSeconds + elapsed < adBonusEndUnix ? cultivationAdRate : cultivationBaseRate;

            BigNumber StoneRateAt(double elapsed) =>
                adBonusOverlaps && lastSavedUnixSeconds + elapsed < adBonusEndUnix ? stoneAdRate : stoneBaseRate;

            OfflineResult result = OfflineCalculator.Calculate(
                lastSavedUnixSeconds, nowUnixSeconds, capSeconds, CultivationRateAt);

            BigNumber cultivationGain = result.Gain.Rounded();
            if (!cultivationGain.IsZero) Currencies.Add(CurrencyIds.Cultivation, cultivationGain);

            OfflineResult stoneResult = OfflineCalculator.Calculate(
                lastSavedUnixSeconds, nowUnixSeconds, capSeconds, StoneRateAt);

            BigNumber stoneGain = stoneResult.Gain.Rounded();
            if (!stoneGain.IsZero) Currencies.Add(CurrencyIds.SpiritStone, stoneGain);

            // Write back the rounded gains: the settlement popup / offline-double ad use the same numbers actually granted.
            result = new OfflineResult(result.RawSeconds, result.EffectiveSeconds, cultivationGain, result.WasCapped);
            stoneResult = new OfflineResult(stoneResult.RawSeconds, stoneResult.EffectiveSeconds, stoneGain, stoneResult.WasCapped);

            LastOfflineResult = result;
            LastOfflineStoneResult = stoneResult;

            // A single offline period may cross several tiers / realms: consume it all here so the popup shows the final advanced state.
            AutoAdvanceSubLevels();
            return result;
        }

        /// <summary>
        /// Whether tribulation is available: this realm is maxed (all tiers), cultivation meets the realm threshold, and a boss is configured.
        /// Note: below max tier only sub-realm breakthrough is allowed, never a direct tribulation.
        /// </summary>
        /// <summary>Time source (replaceable in tests; used for the tribulation healing cooldown, P1-4).</summary>
        public Func<long> TicksSource { get; set; }

        long NowTicks => TicksSource != null ? TicksSource() : DateTime.UtcNow.Ticks;

        /// <summary>Tribulation-failure healing cooldown in seconds (GameConfig.tribulationRecoverySeconds, default 60).</summary>
        double TribulationRecoverySeconds
        {
            get
            {
                double seconds = Configs.Settings.tribulationRecoverySeconds;
                return seconds > 0 ? seconds : 60;
            }
        }

        /// <summary>Healing period after a failed tribulation: wounds unhealed, no second attempt.</summary>
        public bool InTribulationRecovery
            => Save.run.tribulationCooldownUntilTicks > NowTicks;

        /// <summary>Remaining healing cooldown in seconds (UI display; 0 = finished).</summary>
        public double TribulationRecoveryRemainingSeconds
        {
            get
            {
                double remaining = (Save.run.tribulationCooldownUntilTicks - NowTicks) / (double)TimeSpan.TicksPerSecond;
                return remaining > 0 ? remaining : 0;
            }
        }

        public bool CanChallengeBreakthrough
        {
            get
            {
                if (InTribulationRecovery) return false;
                if (!Realms.HasNextRealm) return false;
                if (string.IsNullOrEmpty(Realms.Current.bossId)) return false;
                return Realms.CanAttemptTribulation(Currencies.Get(CurrencyIds.Cultivation));
            }
        }

        /// <summary>Read the breakthrough boss for the current realm (used by the confirmation popup to show HP).</summary>
        public bool TryGetBreakthroughBoss(out BossRow boss)
        {
            boss = null;
            string bossId = Realms.Current.bossId;
            if (string.IsNullOrEmpty(bossId)) return false;
            return Configs.Bosses.TryGet(bossId, out boss);
        }

        /// <summary>
        /// Start a realm tribulation: pure calculation, the outcome is decided immediately.
        ///
        /// Precondition: this realm must be maxed (all tiers) — the design treats tribulation as a realm gate,
        /// and skipping tiers would break sub-realm progression, so this throws instead of returning silently.
        ///
        /// Rules:
        /// - victory -> grant boss rewards, enter the next realm (tiers reset to 1), cultivation reset to 0;
        /// - failure -> lose 30% cultivation, realm and tier unchanged (design: failure never drops a realm).
        /// </summary>
        public BattleOutcome StartBreakthroughBattle()
        {
            if (Realms.HasNextRealm && !Realms.IsMaxSubLevel)
                throw new InvalidOperationException(
                    $"{Realms.DisplayName} 尚未修满本境，不能突破（还差 {Realms.NextDisplayName} 这一步）");

            if (!TryGetBreakthroughBoss(out BossRow boss))
                throw new InvalidOperationException($"境界 {Realms.CurrentRealmId} 没有配置突破 Boss");

            if (InTribulationRecovery)
                throw new InvalidOperationException("疗伤中：天劫雷创未愈，稍后再战");

            BattleOutcome outcome = BattleSystem.Resolve(Stats.CombatPower, boss);

            if (outcome.Victory)
            {
                GrantReward(boss);
                Save.run.tribulationCooldownUntilTicks = 0;

                if (Realms.AdvanceToNextRealm(out _))
                {
                    Currencies.Set(CurrencyIds.Cultivation, BigNumber.Zero);
                    RebuildStats();
                    Unlocks.Refresh();
                    ApplyLingQiEcho();

                    // Quests / codex: tribulation record, new realm entry.
                    Quests.Advance(QuestMetrics.Breakthrough);
                    Quests.Raise(QuestMetrics.Realm, Realms.Order);
                    Codex.ObserveBoss(boss.id);
                    Codex.ObserveCurrentRealm();
                }
            }
            else
            {
                BigNumber current = Currencies.Get(CurrencyIds.Cultivation);
                // Lose 30%, i.e. keep 70% (easy to write as a direct x0.3; tests pin this).
                Currencies.Set(CurrencyIds.Cultivation, current * (1.0 - BreakthroughFailurePenalty));

                // Tribulation rite (P1-4): healing cooldown after failure, no second attempt during it.
                Save.run.tribulationCooldownUntilTicks =
                    NowTicks + (long)(TribulationRecoverySeconds * TimeSpan.TicksPerSecond);
            }

            Events.Publish(new BattleFinished(outcome));
            return outcome;
        }

        /// <summary>Cultivation lost on failure (GameConfig.breakthroughFailurePenalty, default 0.3, i.e. keep 70%).</summary>
        double BreakthroughFailurePenalty
            => Configs.Settings.breakthroughFailurePenalty > 0 ? Configs.Settings.breakthroughFailurePenalty : 0.3;

        // ---------------- Ascension ----------------

        /// <summary>Minimum cultivation required to ascend (judged on the run's cumulative gain); 0 disables ascension.</summary>
        public BigNumber AscensionRequirement => new BigNumber(Configs.Settings.ascensionRequirement);

        public bool CanAscend
            => !AscensionRequirement.IsZero && IsRealmReadyForAscension && _totalCultivationGained >= AscensionRequirement;

        /// <summary>
        /// Realm condition for ascension (design: must reach Spirit Transformation perfection).
        /// - when ascensionMinRealmOrder is configured, that realm must be reached first;
        /// - and the current realm must be maxed (all tiers; the top realm is exempt because it has no next tier).
        /// </summary>
        public bool IsRealmReadyForAscension
        {
            get
            {
                int minOrder = Configs.Settings.ascensionMinRealmOrder;
                if (minOrder > 0 && Realms.Order < minOrder) return false;
                return Realms.IsRealmComplete;
            }
        }

        /// <summary>Human-readable reason when ascension conditions are unmet (used directly by the ascension stage / popup).</summary>
        public string GetAscensionHint()
        {
            if (AscensionRequirement.IsZero) return "本版本未开放飞升";

            int minOrder = Configs.Settings.ascensionMinRealmOrder;
            if (minOrder > 0 && Realms.Order < minOrder)
            {
                return "需达到第 " + minOrder + " 大境界（当前 " + Realms.DisplayName + "）";
            }

            if (!Realms.IsRealmComplete)
                return "需修满本境界（当前 " + Realms.DisplayName + "）";

            if (_totalCultivationGained < AscensionRequirement)
                return "本轮累计获得修为不足（需 " + NumberFormatter.Format(AscensionRequirement, 1) + "）";

            return "可以飞升";
        }

        /// <summary>
        /// Talent-point reward = floor(累计获得修为 / ascensionPeakPerPoint): by default 1e9 = 20 points, 1e8 = 2 points.
        /// Linear rather than sqrt, so cumulative cultivation maps directly to reward and tiers are easy to tune per stage.
        /// </summary>
        public BigNumber ComputeAscensionReward()
        {
            if (_totalCultivationGained.IsZero) return BigNumber.Zero;

            double points = (_totalCultivationGained / AscensionPeakPerPoint).ToDouble();
            if (double.IsNaN(points) || double.IsInfinity(points)) points = 1e12;

            return new BigNumber(System.Math.Floor(points));
        }

        /// <summary>Peak cultivation per talent point (GameConfig.ascensionPeakPerPoint, default 5e7).</summary>
        double AscensionPeakPerPoint
            => Configs.Settings.ascensionPeakPerPoint > 0 ? Configs.Settings.ascensionPeakPerPoint : 5e7;

        /// <summary>Fraction of spirit stones kept after ascension (GameConfig.ascensionKeptStoneRatio, default 0.1).</summary>
        double AscensionKeptStoneRatio
            => Configs.Settings.ascensionKeptStoneRatio > 0 ? Configs.Settings.ascensionKeptStoneRatio : 0.1;

        /// <summary>
        /// Perform ascension:
        /// - keep: talents, ascension count, 10% of spirit stones;
        /// - reset: realm back to the start, cultivation to 0, skill / building levels to 0, and the whole artifact acquisition
        ///   (inventory instances + affixes, codex collection, drop pity progress, equip slots) is cleared;
        ///   daily quests, encounters, secret realm and tower progress are cleared. Achievements and weeklies are kept (meta layer).
        /// </summary>
        public AscensionResult Ascend()
        {
            if (!CanAscend) throw new InvalidOperationException("尚未达到飞升条件");

            BigNumber reward = ComputeAscensionReward();
            BigNumber keptStone = Currencies.Get(CurrencyIds.SpiritStone) * AscensionKeptStoneRatio;

            int ascensionCount = Save.meta.ascensionCount + 1;
            Save.meta.ascensionCount = ascensionCount;

            Currencies.Add(CurrencyIds.TalentPoints, reward);

            // Reset this run's data.
            foreach (string id in new List<string>(Upgrades.AllIds)) Upgrades.SetLevel(id, 0);
            Realms.ResetToFirstRealm();
            Currencies.Set(CurrencyIds.Cultivation, BigNumber.Zero);
            Currencies.Set(CurrencyIds.SpiritStone, keptStone);
            _peakCultivation = BigNumber.Zero;
            _totalCultivationGained = BigNumber.Zero;

            Unlocks.Reset();
            Inventory.Clear();
            SkillLoadout.ResetForAscension();

            // 飞升重置「获取法宝」（2026-12-05 拍板，取代 12-04 的库存保留）：库存实例（连词条 / 融合幸运值）、
            // 图鉴收录、秘境掉落垫刀进度全部清除，装备位回到空槽；成就里的「法宝件数」是峰值指标，不会因此回退。
            Save.EnsureArtifactSlots();
            for (int i = 0; i < Save.run.equippedArtifactIds.Count; i++)
                Save.run.equippedArtifactIds[i] = string.Empty;
            Save.meta.artifactInstances?.Clear();
            Save.meta.seenArtifacts?.Clear();
            Save.meta.artifactDropProgress?.Clear();
            LastArtifactDrop = null;
            LastArtifactInstance = null;

            Save.run.pillCooldowns.Clear();
            Secrets.ResetForAscension(DateTime.UtcNow.Ticks);
            Tower.ResetForAscension();
            Encounters.ResetForAscension();
            Market.ResetForAscension();
            Save.EnsureMarketState();
            Save.run.tapCounter = 0;
            Save.run.subFailStreak = 0;

            // 飞升后按开局口径重新发放一套凡品起步资源（功法/法宝已在上方清空）。
            GrantStarterKit();
            RebuildStats();
            Unlocks.Refresh();

            // 成就计数在 meta 上，飞升不清空；只需把飞升次数/境界这类峰值指标抬到当前值。
            Quests.Raise(QuestMetrics.Ascend, ascensionCount);
            Quests.Raise(QuestMetrics.Realm, Realms.Order);

            var result = new AscensionResult(reward, ascensionCount, keptStone);
            Events.Publish(new AscensionCompleted(result));
            return result;
        }

        /// <summary>
        /// Whether an upgrade entry has reached its unlock realm (skill / cave / artifact each have their own unlockRealm).
        /// Display lists, simulator purchases and one-click upgrade all go through here, avoiding repeated config parsing.
        /// </summary>
        public bool IsUpgradeUnlocked(string upgradeId)
        {
            string requiredRealm = null;

            if (Configs.Skills.TryGet(upgradeId, out var skill)) requiredRealm = skill.unlockRealm;
            else if (Configs.Buildings.TryGet(upgradeId, out var building)) requiredRealm = building.unlockRealm;
            else if (Configs.Artifacts.TryGet(upgradeId, out var artifact))
            {
                if (artifact.acquireType == 2) return false;
                requiredRealm = artifact.unlockRealm;
            }

            if (string.IsNullOrEmpty(requiredRealm)) return true;
            if (!Configs.Realms.TryGet(requiredRealm, out var realm)) return true;
            return Realms.Order >= realm.order;
        }

        void GrantReward(BossRow boss)        {
            if (string.IsNullOrEmpty(boss.rewardId) || boss.rewardCount <= 0) return;
            Currencies.Add(boss.rewardId, new BigNumber(boss.rewardCount).Rounded());
        }

        /// <summary>Write current state back into the save object (SaveManager persists it).</summary>
        public GameSaveData ExportSave()
        {
            Save.run.realmId = Realms.CurrentRealmId;
            Save.run.cultivation = BigNumberSave.From(Currencies.Get(CurrencyIds.Cultivation));
            Save.run.spiritStone = BigNumberSave.From(Currencies.Get(CurrencyIds.SpiritStone));

            Save.run.upgrades.Clear();
            foreach (string id in Upgrades.AllIds)
            {
                int level = Upgrades.GetLevel(id);
                if (level <= 0) continue;
                Save.run.upgrades.Add(new UpgradeLevel { id = id, level = level });
            }

            // Inventory / tower floor / secret-realm runs all live on RunData and are written back directly.
            Inventory.ExportToSave();

            Save.run.peakCultivation = BigNumberSave.From(_peakCultivation);
            Save.run.totalCultivationGained = BigNumberSave.From(_totalCultivationGained);

            // Permanent layer (not cleared by ascension).
            Save.meta.talentPoints = BigNumberSave.From(Currencies.Get(CurrencyIds.TalentPoints));
            Save.meta.totalCultivationEarned = BigNumberSave.From(_totalCultivationEarned);
            Save.meta.totalSpiritStoneEarned = BigNumberSave.From(_totalSpiritStoneEarned);
            Save.meta.talents.Clear();
            foreach (string id in Talents.AllIds)
            {
                int level = Talents.GetLevel(id);
                if (level <= 0) continue;
                Save.meta.talents.Add(new UpgradeLevel { id = id, level = level });
            }

            return Save;
        }
    }
}
