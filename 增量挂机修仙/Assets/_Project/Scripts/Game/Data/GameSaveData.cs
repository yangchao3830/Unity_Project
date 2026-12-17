using System;
using System.Collections.Generic;
using Game.Framework.Numbers;

namespace Game.Data
{
    /// <summary>
    /// 完整存档。分三区，飞升时只清 run：
    /// run      本轮数据：境界、修为、灵石、各类升级等级
    /// meta     永久数据：飞升次数、天赋点、成就
    /// settings 设置：音量、语言（不参与结算）
    /// </summary>
    [Serializable]
    public class GameSaveData
    {
        public RunData run = new RunData();
        public MetaData meta = new MetaData();
        public SettingsData settings = new SettingsData();

        /// <summary>法宝实例/装备位兜底：老档缺字段补默认值；并把 T2 误放 run 区的实例迁移到 meta。
        /// 实例放 meta 只为统一存档位置，飞升时仍整体清空（2026-12-05 拍板）。</summary>
        public void EnsureArtifactSlots()
        {
            if (meta.artifactInstances == null) meta.artifactInstances = new List<ArtifactInstanceSave>();

            // 旧档迁移（T2 曾把实例放 run 区）：一次性搬去 meta，搬空后 run 区字段只作 JSON 兼容壳
            if (run.artifactInstances != null && run.artifactInstances.Count > 0)
            {
                foreach (ArtifactInstanceSave inst in run.artifactInstances)
                {
                    if (inst != null) meta.artifactInstances.Add(inst);
                }
                run.artifactInstances.Clear();
            }

            if (run.equippedArtifactIds == null) run.equippedArtifactIds = new List<string>();

            while (run.equippedArtifactIds.Count < ArtifactInstanceSave.EquippedSlotCount)
                run.equippedArtifactIds.Add(string.Empty);
            if (run.equippedArtifactIds.Count > ArtifactInstanceSave.EquippedSlotCount)
                run.equippedArtifactIds.RemoveRange(
                    ArtifactInstanceSave.EquippedSlotCount,
                    run.equippedArtifactIds.Count - ArtifactInstanceSave.EquippedSlotCount);

            // 2026-12-06 词条口径迁移：法宝暴击从「倍率」改为「点击暴击概率」，
            // 旧档词条的 statId 映射到对应概率属性（档位沿用，数值改查新档位表）。
            foreach (ArtifactInstanceSave inst in meta.artifactInstances)
            {
                if (inst == null || inst.affixes == null) continue;
                foreach (ArtifactAffixSave affix in inst.affixes)
                {
                    if (affix == null) continue;
                    if (affix.statId == Game.Core.StatIds.CultivationCritMultiplier)
                        affix.statId = Game.Core.StatIds.CultivationCritChance;
                    else if (affix.statId == Game.Core.StatIds.SpiritStoneCritMultiplier)
                        affix.statId = Game.Core.StatIds.SpiritStoneCritChance;
                }
            }
        }

        /// <summary>功法副本数兜底/迁移：老档只有 skillOwned 时按每本 1 本写入 skillCopies，迁移后清空旧字段。</summary>
        public void EnsureSkillCopies()
        {
            if (run.skillOwned == null) run.skillOwned = new List<string>();
            if (run.skillCopies == null) run.skillCopies = new List<CounterEntry>();

            foreach (string id in run.skillOwned)
            {
                if (string.IsNullOrEmpty(id)) continue;

                bool exists = false;
                foreach (CounterEntry entry in run.skillCopies)
                {
                    if (entry != null && entry.id == id) { exists = true; break; }
                }
                if (!exists) run.skillCopies.Add(new CounterEntry { id = id, value = 1 });
            }

            run.skillOwned.Clear();
            run.skillCopies.RemoveAll(entry => entry == null || string.IsNullOrEmpty(entry.id) || entry.value <= 0);
        }

        /// <summary>音频开关拆分兜底：老档只有 soundOn 时，把它的值同步到背景音乐与音效两个新开关。</summary>
        public void EnsureAudioSettings()
        {
            if (settings == null) settings = new SettingsData();
            if (settings.audioSplitDone) return;

            // 两个新开关都还是默认 true，说明这份存档没写过新字段；只要有一个被改过就当新档，别覆盖玩家的选择。
            if (settings.bgmOn && settings.sfxOn)
            {
                settings.bgmOn = settings.soundOn;
                settings.sfxOn = settings.soundOn;
            }
            settings.audioSplitDone = true;
        }

        /// <summary>坊市状态兜底：老档缺字段时补默认值（空货架 + 全部冷却就绪）。</summary>
        public void EnsureMarketState()
        {
            if (run.marketStock == null) run.marketStock = new List<MarketStockEntry>();
            if (run.marketFreeRefreshUtcTicks == 0)
                run.marketFreeRefreshUtcTicks = DateTime.UtcNow.Ticks; // 0 视为"从未刷新"，立即允许免费刷新由系统判断
        }

        /// <summary>秘境分段次数兜底：老档缺字段时补空列表，条目由 SecretRealmSystem 按 Boss 表建立。</summary>
        public void EnsureSecretAttempts()
        {
            if (run.secretAttempts == null) run.secretAttempts = new List<SecretAttemptEntry>();
        }
    }

    /// <summary>本轮数据。飞升时整体重置。</summary>
    [Serializable]
    public class RunData
    {
        /// <summary>当前境界 ID，对应 Realm.csv。</summary>
        public string realmId = "realm_01";

        /// <summary>
        /// 当前大境界内的小境界（1~9，对应设计稿「炼气七层」的层数）。
        /// 满层后才可以渡劫进入下一个大境界；飞升/渡劫都会重置回 1。
        /// </summary>
        public int subLevel = 1;

        /// <summary>当前修为（大数，突破门槛用）。</summary>
        public BigNumberSave cultivation;

        /// <summary>当前灵石。</summary>
        public BigNumberSave spiritStone;

        /// <summary>功法/法宝/建筑的等级。只存等级，属性全部运行时重算，公式调整不会破坏旧档。</summary>
        public List<UpgradeLevel> upgrades = new List<UpgradeLevel>();

        /// <summary>[遗留迁移字段] 旧版「已获得功法 ID」列表；运行时唯一真相是 skillCopies，
        /// EnsureSkillCopies 会把这里的每本迁移为 1 本副本并清空。</summary>
        public List<string> skillOwned = new List<string>();

        /// <summary>功法副本数（id → 本数）：≥1 即拥有本体；重复购买只增加本数，不影响等级与装备。飞升清空。</summary>
        public List<CounterEntry> skillCopies = new List<CounterEntry>();

        /// <summary>三功法槽当前装备的功法 ID（三槽通用，不绑定属性；字段名为旧档兼容保留）。</summary>
        public string skillSlotAuto = string.Empty;
        public string skillSlotTap = string.Empty;
        public string skillSlotCrit = string.Empty;

        /// <summary>本轮达到过的最高修为（即同时持有的峰值）。仅作记录与老档兜底，飞升不再用它结算。</summary>
        public BigNumberSave peakCultivation;

        /// <summary>本轮累计获得的修为（所有来源的正收益之和，含升层/渡劫消耗掉的部分）。
        /// 飞升台显示、飞升门槛判定、天赋点结算统一用这个；老档缺字段时按 peakCultivation 兜底。</summary>
        public BigNumberSave totalCultivationGained;

        /// <summary>背包（丹药等）。</summary>
        public List<ItemCount> items = new List<ItemCount>();

        /// <summary>镇妖塔已通关最高层（0 表示没打过）。</summary>
        public int towerFloor;

        /// <summary>秘境各阶独立次数：bossId → 已用次数 + 上次恢复时间戳（上限/间隔仍走 GameConfig）。
        /// 2026-12-10 起每阶一套，取代旧的全局共享次数。</summary>
        public List<SecretAttemptEntry> secretAttempts = new List<SecretAttemptEntry>();

        /// <summary>[遗留迁移字段] 旧版全局秘境已用次数；新档不再写入，仅由 SecretRealmSystem 一次性铺到各阶。</summary>
        public int secretAttemptsUsed;

        /// <summary>[遗留迁移字段] 旧版全局恢复时间戳；新档不再写入。</summary>
        public long secretLastRecoverUtcTicks;

        /// <summary>旧版跨天日期（保留字段，兼容旧档；新版不再使用）。</summary>
        public string secretAttemptDate = string.Empty;

        /// <summary>打坐 / 挖矿共用的点击计数：到 10 触发暴击并归零（跨天不清，飞升重置）。</summary>
        public int tapCounter;

        /// <summary>小境界突破连败计数（判率保底：连败 2 次后下一次必成；成功或飞升清零）。</summary>
        public int subFailStreak;

        /// <summary>塔扫荡限次对应的日期（UTC yyyy-MM-dd），日期变化即清零（批次③-3）。</summary>
        public string towerSweepDayUtc = string.Empty;

        /// <summary>当日已扫荡次数（towerSweepsPerDay 上限）。</summary>
        public int towerSweepCountToday;

        /// <summary>塔各层清关时的战力快照（索引 = 层数-1；批次⑥ P1-2 快照口径，塔跟人走）。</summary>
        public List<double> towerPowerLog = new List<double>();

        /// <summary>已发过里程碑宝箱的最高层数（每 10 层一次性）。</summary>
        public int towerChestClaimedFloor;

        /// <summary>塔每日挑战次数对应的日期（UTC yyyy-MM-dd，批次⑥）。</summary>
        public string towerChallengeDayUtc = string.Empty;

        /// <summary>当日已胜利挑战的塔层数（towerDailyChallenges 上限）。</summary>
        public int towerChallengeCountToday;

        /// <summary>渡劫失败疗伤冷却截止（UTC ticks，批次⑥ P1-4）。</summary>
        public long tribulationCooldownUntilTicks;

        /// <summary>丹药服用冷却（批次④-N4 持久化：关游戏不清冷却）。</summary>
        public List<PillCooldownEntry> pillCooldowns = new List<PillCooldownEntry>();

        /// <summary>广告加成截止（UTC ticks 绝对时间戳）：期间三属性 +30% 且自动打坐，重复观看累计；0 表示无加成（老档兼容）。</summary>
        public long adBonusUntilUtcTicks;

        /// <summary>奇遇事件链进度：chainId → 已完成的最大 chainStep（飞升清零；老档缺字段按空列表处理）。</summary>
        public List<CounterEntry> encounterChainProgress = new List<CounterEntry>();

        /// <summary>[遗留迁移字段] T2 曾把法宝实例放 run 区；现已统一存 meta.artifactInstances（飞升本轮一并清空），
        /// EnsureArtifactSlots 会把这里的实例一次性搬去 meta。勿再写入本字段。</summary>
        public List<ArtifactInstanceSave> artifactInstances = new List<ArtifactInstanceSave>();

        /// <summary>3 个主法宝装备位：存实例 uid 文本（空串=空槽），仅上阵法宝生效（设计 §4）。
        /// 同模板可掉落多件，uid 才能精确指向一件（T4 注入 / T5 融合 / T9 穿戴都依赖）。</summary>
        public List<string> equippedArtifactIds = new List<string>();

        /// <summary>坊市货架快照（tab+slot 定位，kind/itemId/priceRatio 描述商品；Docs/09 设计）。</summary>
        public List<MarketStockEntry> marketStock = new List<MarketStockEntry>();

        /// <summary>下次免费刷新时间（UTC ticks）；0 = 老档/新档，首次 EnsureMarketState 补写。</summary>
        public long marketFreeRefreshUtcTicks;

        /// <summary>手动刷新连刷计数（费用递增用，免费刷新重置）。</summary>
        public int marketRefreshStreak;

        /// <summary>摸奖保底计数：距上次上品功法 / 距上次成品法宝的抽数。</summary>
        public int marketGachaPityRare;
        public int marketGachaPityArtifact;

        /// <summary>灵石→修为三档（小额/中额/大额）各自的冷却截止（UTC ticks，0 = 可用）。</summary>
        public long marketConvertSmallReadyUtcTicks;
        public long marketConvertMidReadyUtcTicks;
        public long marketConvertLargeReadyUtcTicks;
    }

    /// <summary>单味丹药的服用冷却截止（UTC ticks，绝对时间戳，跨存档有效）。</summary>
    [Serializable]
    public class PillCooldownEntry
    {
        public string id;
        public long readyAtUtcTicks;
    }

    /// <summary>秘境单个阶位的挑战次数状态。7 阶各一套，互不共享。</summary>
    [Serializable]
    public class SecretAttemptEntry
    {
        /// <summary>秘境 Boss ID，对应 Boss.csv 的 boss_secret_01..07。</summary>
        public string bossId;

        /// <summary>该阶已用次数（上限取 GameConfig.secretMaxAttempts）。</summary>
        public int used;

        /// <summary>该阶上次结算恢复的时间点（UTC ticks）；0 表示首次 Refresh 补写。</summary>
        public long lastRecoverUtcTicks;
    }

    /// <summary>一件法宝的运行时实例：模板 ID + 掉落时随机生成的词条（词条数值 T3 按档位表运行时解析，不进存档）。</summary>
    [Serializable]
    public class ArtifactInstanceSave
    {
        /// <summary>主法宝装备位数量（设计 §4：3 个；结构常量，非玩法数值）。</summary>
        public const int EquippedSlotCount = 3;

        /// <summary>唯一实例号：同模板可掉落多件，装备位/融合靠它精确指向一件（掉落时按库存最大 uid+1 生成，0 保留）。</summary>
        public long uid;

        /// <summary>法宝模板 ID，对应 Artifact.csv（artifact_{tier}_{type}）。</summary>
        public string id;

        /// <summary>随机词条（0~槽位数条；融合按设计 §4 可附生 / 升档 / 换属性，同一实例内 statId 不重复）。</summary>
        public List<ArtifactAffixSave> affixes = new List<ArtifactAffixSave>();

        /// <summary>融合幸运值（百分点）：每条附生判定失败累积、任一条成功清零（设计 §4.4）。</summary>
        public int fuseLuck;

        /// <summary>生成库存内不重复的新实例号（跨重启安全：永远大于现有最大 uid）。</summary>
        public static long NextUid(List<ArtifactInstanceSave> inventory)
        {
            long max = 0;
            if (inventory != null)
            {
                foreach (var inst in inventory)
                {
                    if (inst != null && inst.uid > max) max = inst.uid;
                }
            }

            return max + 1;
        }
    }

    /// <summary>单条法宝词条：属性指向 + 档位（档位数值表在 T3 落地）。</summary>
    [Serializable]
    public class ArtifactAffixSave
    {
        /// <summary>词条属性，GameIds.StatIds 七种之一。</summary>
        public string statId;

        /// <summary>词条档位：1=普通 2=优秀 3=完美。</summary>
        public int tier;
    }

    /// <summary>坊市货架单条商品（Docs/09 设计）：tab+slot 定位，kind 描述商品类别。</summary>
    [Serializable]
    public class MarketStockEntry
    {
        /// <summary>货架：0=丹药 1=法宝 2=功法（3=兑换无货架）。</summary>
        public int tab;

        /// <summary>槽位（0 起）。</summary>
        public int slot;

        /// <summary>商品类别，对应 Game.Core.MarketEntryKind（0丹药/1法宝/2功法/4空；3 已废弃）。</summary>
        public int kind;

        /// <summary>商品 ID（丹药 id / 法宝 id / 功法 id）。</summary>
        public string itemId;

        /// <summary>价格倍率（丹药槽=炼制价倍率，其余 1）。</summary>
        public double priceRatio = 1;
    }

    /// <summary>任务计数条目（指标 ID → 次数）。</summary>
    [Serializable]
    public class CounterEntry
    {
        public string id;
        public int value;
    }

    /// <summary>背包物品数量。</summary>
    [Serializable]
    public class ItemCount
    {
        public string id;
        public int count;
    }

    /// <summary>永久数据。飞升不清空。</summary>
    [Serializable]
    public class MetaData
    {
        public int ascensionCount;
        public BigNumberSave talentPoints;

        /// <summary>天赋等级。永久保留，飞升不清空。</summary>
        public List<UpgradeLevel> talents = new List<UpgradeLevel>();

        /// <summary>成就任务的累计计数（指标 ID → 次数），飞升不清空。</summary>
        public List<CounterEntry> questCounters = new List<CounterEntry>();

        /// <summary>已领取的成就任务 ID。</summary>
        public List<string> claimedQuests = new List<string>();

        /// <summary>历史最高境界序号（图鉴/成就用，飞升不清空）。</summary>
        public int maxRealmOrder;

        /// <summary>曾拥有过的法宝 ID（图鉴收集）；飞升清空，本轮从头收集（2026-12-05 拍板）。</summary>
        public List<string> seenArtifacts = new List<string>();

        /// <summary>击败过的 Boss ID（图鉴收集，飞升不清空）。</summary>
        public List<string> seenBosses = new List<string>();

        /// <summary>遇到过的奇遇 ID（图鉴收集，飞升不清空）。</summary>
        public List<string> seenEncounters = new List<string>();

        /// <summary>最近奇遇记录（最新在前，最多 10 条；飞升不清空）。</summary>
        public List<EncounterHistoryEntry> encounterHistory = new List<EncounterHistoryEntry>();

        /// <summary>秘境掉落法宝的垫刀进度：Boss ID → 已连续击杀未掉落次数（飞升清空，2026-12-05 拍板）。</summary>
        public List<CounterEntry> artifactDropProgress = new List<CounterEntry>();

        /// <summary>法宝实例（含随机词条）。飞升整体清空（2026-12-05 拍板），本轮需重新获取；不在装备位的就是库存（融合素材）。</summary>
        public List<ArtifactInstanceSave> artifactInstances = new List<ArtifactInstanceSave>();

        /// <summary>洞府扩建已建成档数（0~8，顺序购买；每档固定 +20% 修为秒产，飞升保留，批次⑤ P1-1）。</summary>
        public int caveExpansionTier;

        /// <summary>旧版三选一记录：已废弃（2026-12-05 改为单一灵脉扩容）。仅保留字段用于老存档反序列化兼容，效果按 caveExpansionTier 折算。</summary>
        public List<int> caveExpansionChoices = new List<int>();

        /// <summary>已兑换的修炼图鉴 ID（天赋点买断，加成永久生效，飞升不清空）。</summary>
        public List<string> ascensionCodex = new List<string>();

        /// <summary>修炼图鉴集齐（10/10）的通关庆祝弹窗是否已展示。永久区，整档只弹一次。</summary>
        public bool codexMilestoneShown;

        /// <summary>开局至今累计获得的修为（所有正收益之和，飞升不清零）。通关弹窗的「累计修为」口径。</summary>
        public BigNumberSave totalCultivationEarned;

        /// <summary>开局至今累计获得的灵石（所有正收益之和，飞升不清零）。通关弹窗的「累计灵石」口径。</summary>
        public BigNumberSave totalSpiritStoneEarned;
    }

    /// <summary>一条最近奇遇记录：结果 1=接受，2=错过。</summary>
    [Serializable]
    public class EncounterHistoryEntry
    {
        public string id;
        public int result;
        public long utcTicks;
    }

    /// <summary>玩家设置。既不参与结算，也不随飞升清空。</summary>
    [Serializable]
    public class SettingsData
    {
        /// <summary>旧版总开关：只用于老档迁移和向下兼容，新档以 bgmOn / sfxOn 为准。</summary>
        public bool soundOn = true;
        public bool bgmOn = true;
        public bool sfxOn = true;

        /// <summary>false 表示尚未按 soundOn 迁移过音频开关（老档）。</summary>
        public bool audioSplitDone;

        public bool vibrationOn = true;

        /// <summary>人物周身金尘/灵石尘的总开关（不含点击涟漪与暴击火花）。</summary>
        public bool particlesOn = true;

        /// <summary>新手引导进度（0=打坐 1=秘境 2=洞府/功法 3=丹药 4=法宝 5=境界 6=已完成）。</summary>
        public int guideStep;

        /// <summary>引导流程版本：0=旧档未写入（4 步流程），2=当前 6 步流程。步号含义变过，靠它决定是否按数字续走。</summary>
        public int guideVersion;
    }

    /// <summary>升级等级条目。</summary>
    [Serializable]
    public class UpgradeLevel
    {
        public string id;
        public int level;
    }
}
