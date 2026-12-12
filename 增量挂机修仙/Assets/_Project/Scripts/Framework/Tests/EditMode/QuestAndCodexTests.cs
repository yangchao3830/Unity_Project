using System.Collections.Generic;
using Game.Battle;
using Game.Core;
using Game.Data;
using Game.Framework.Core;
using Game.Framework.Numbers;
using Game.Framework.Stats;
using Game.Framework.Systems;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 成就任务系统：计数、进度截断、领取、峰值指标、境界门槛。
    /// 全部用真实配置表（Quest.csv → JSON），保证"表里配了就能跑"。
    /// </summary>
    public class QuestSystemTests
    {
        const string EntryTapQuest = "quest_ach_tap200";
        const string AchTapQuest = "quest_ach_tap2000";
        const string AchTowerQuest = "quest_ach_tower10";

        /// <summary>境界门槛等场景用合成行，不依赖配置表里是否有解锁条件。</summary>
        static QuestRow SyntheticQuest(string metric, int target, string unlockRealm = null)
            => new QuestRow
            {
                id = "test_quest_" + metric,
                category = QuestCategories.Achievement,
                metric = metric,
                target = target,
                rewardId = CurrencyIds.SpiritStone,
                rewardCount = 100,
                unlockRealm = unlockRealm
            };

        sealed class Fixture
        {
            public QuestSystem Quests;
            public CurrencySystem Currencies;
            public MetaData Meta;
            public RealmSystem Realms;
            public GameConfigs Configs;

            public QuestRow Row(string questId) => Configs.Quests.Get(questId);
        }

        static Fixture Create()
        {
            var configs = TestConfigs.Load();
            var save = new GameSaveData();
            var currencies = new CurrencySystem(new EventBus());
            var realms = new RealmSystem(configs, save.run);

            return new Fixture
            {
                Configs = configs,
                Quests = new QuestSystem(configs, save.meta, currencies, realms),
                Currencies = currencies,
                Meta = save.meta,
                Realms = realms
            };
        }

        [Test]
        public void Advance_IncrementsAchievementCounter()
        {
            Fixture f = Create();

            f.Quests.Advance(QuestMetrics.Tap);

            Assert.That(f.Quests.GetProgress(f.Row(EntryTapQuest)), Is.EqualTo(1), "成就计数要累加");
            Assert.That(f.Quests.GetProgress(f.Row(AchTapQuest)), Is.EqualTo(1), "同指标的多条成就共享计数");
        }

        [Test]
        public void Advance_WithAmount_AddsAllAtOnce()
        {
            Fixture f = Create();

            f.Quests.Advance(QuestMetrics.Tap, 7);

            Assert.That(f.Quests.GetProgress(f.Row(AchTapQuest)), Is.EqualTo(7));
        }

        [Test]
        public void Advance_NonPositiveAmount_IsIgnored()
        {
            Fixture f = Create();

            f.Quests.Advance(QuestMetrics.Tap, 0);
            f.Quests.Advance(QuestMetrics.Tap, -5);

            Assert.That(f.Quests.GetProgress(f.Row(EntryTapQuest)), Is.Zero);
        }

        [Test]
        public void GetProgress_IsCappedAtTarget()
        {
            Fixture f = Create();

            f.Quests.Advance(QuestMetrics.Tap, 500);

            QuestRow row = f.Row(EntryTapQuest);
            Assert.That(f.Quests.GetProgress(row), Is.EqualTo(row.target), "显示进度不能超过目标值");
        }

        [Test]
        public void IsComplete_UsesRawCounter_NotCappedValue()
        {
            Fixture f = Create();

            f.Quests.Advance(QuestMetrics.Tap, 199);
            Assert.That(f.Quests.IsComplete(f.Row(EntryTapQuest)), Is.False);

            f.Quests.Advance(QuestMetrics.Tap, 1);
            Assert.That(f.Quests.IsComplete(f.Row(EntryTapQuest)), Is.True);
        }

        [Test]
        public void Claim_BeforeComplete_ReturnsFalseAndKeepsCurrency()
        {
            Fixture f = Create();

            Assert.That(f.Quests.Claim(EntryTapQuest), Is.False);
            Assert.That(f.Currencies.Get(CurrencyIds.SpiritStone).IsZero, Is.True);
            Assert.That(f.Quests.IsClaimed(f.Row(EntryTapQuest)), Is.False);
        }

        [Test]
        public void Claim_Complete_GrantsRewardOnce()
        {
            Fixture f = Create();
            QuestRow row = f.Row(EntryTapQuest);

            f.Quests.Advance(QuestMetrics.Tap, row.target);

            Assert.That(f.Quests.CanClaim(row), Is.True);
            Assert.That(f.Quests.Claim(EntryTapQuest), Is.True);
            Assert.That(f.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(), Is.EqualTo(row.rewardCount).Within(1e-6));

            Assert.That(f.Quests.IsClaimed(row), Is.True);
            Assert.That(f.Quests.Claim(EntryTapQuest), Is.False, "不能重复领");
            Assert.That(f.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(), Is.EqualTo(row.rewardCount).Within(1e-6),
                "重复领取不能翻倍");
        }

        [Test]
        public void Claim_UnknownQuest_ReturnsFalse()
        {
            Fixture f = Create();
            Assert.That(f.Quests.Claim("quest_does_not_exist"), Is.False);
        }

        [Test]
        public void Raise_TakesMaximumInsteadOfAccumulating()
        {
            Fixture f = Create();

            f.Quests.Raise(QuestMetrics.Tower, 3);
            f.Quests.Raise(QuestMetrics.Tower, 3);
            f.Quests.Raise(QuestMetrics.Tower, 7);
            f.Quests.Raise(QuestMetrics.Tower, 4); // 掉层不该把进度降回去

            Assert.That(f.Quests.GetProgress(f.Row(AchTowerQuest)), Is.EqualTo(7));
        }

        [Test]
        public void UndiscoveredRealm_GatesClaim()
        {
            Fixture f = Create();
            QuestRow gatedTower = SyntheticQuest(QuestMetrics.Tower, 1, unlockRealm: "realm_02");

            f.Quests.Raise(QuestMetrics.Tower, 1);

            Assert.That(f.Quests.IsComplete(gatedTower), Is.True);
            Assert.That(f.Quests.IsUnlocked(gatedTower), Is.False, "炼气期还没解锁镇妖塔");
            Assert.That(f.Quests.CanClaim(gatedTower), Is.False);

            f.Realms.SetRealm("realm_06");

            Assert.That(f.Quests.IsUnlocked(gatedTower), Is.True);
            Assert.That(f.Quests.CanClaim(gatedTower), Is.True);
        }

        [Test]
        public void ClaimableCount_CountsOnlyReadyQuests()
        {
            Fixture f = Create();

            Assert.That(f.Quests.ClaimableCount, Is.Zero);

            f.Quests.Advance(QuestMetrics.Tap, f.Row(EntryTapQuest).target);

            Assert.That(f.Quests.ClaimableCount, Is.EqualTo(1));
        }

        [Test]
        public void GetRows_FiltersByCategory()
        {
            Fixture f = Create();

            int achievementExpected = 0;
            foreach (QuestRow row in f.Configs.Quests.Rows)
            {
                if (row.category == QuestCategories.Achievement) achievementExpected++;
            }

            Assert.That(f.Quests.GetRows(QuestCategories.Achievement).Count, Is.EqualTo(achievementExpected));
            Assert.That(f.Quests.GetRows(99), Is.Empty);
        }

        [Test]
        public void UnknownMetric_NeverCompletes()
        {
            Fixture f = Create();
            var row = new QuestRow { id = "test", metric = "nope", category = QuestCategories.Achievement, target = 5 };

            Assert.That(f.Quests.GetProgress(row), Is.Zero);
            Assert.That(f.Quests.IsComplete(row), Is.False);
        }

        [Test]
        public void DescribeReward_FormatsCurrenciesAndArtifacts()
        {
            Fixture f = Create();

            var stone = new QuestRow { rewardId = CurrencyIds.SpiritStone, rewardCount = 200 };
            Assert.That(f.Quests.DescribeReward(stone), Is.EqualTo("◆200"));

            var talent = new QuestRow { rewardId = CurrencyIds.TalentPoints, rewardCount = 10 };
            Assert.That(f.Quests.DescribeReward(talent), Is.EqualTo("天赋点 ×10"));

            var none = new QuestRow { rewardId = string.Empty, rewardCount = 0 };
            Assert.That(f.Quests.DescribeReward(none), Is.EqualTo("无奖励"));

            // 法宝奖励显示中文名，不暴露内部 ID（quest_ach_secret25 → 紫电青霜剑）
            QuestRow artifact = f.Configs.Quests.Get("quest_ach_secret25");
            Assert.That(f.Quests.DescribeReward(artifact), Is.EqualTo("紫电青霜剑 ×1"));
        }

        [Test]
        public void ClaimAll_ClaimsEveryClaimableOnce()
        {
            Fixture f = Create();
            f.Quests.Advance(QuestMetrics.Tap, f.Row(EntryTapQuest).target);

            Assert.That(f.Quests.ClaimAll(QuestCategories.Achievement), Is.GreaterThanOrEqualTo(1));
            Assert.That(f.Quests.Claim(EntryTapQuest), Is.False, "一键领取后不可重复领");
            Assert.That(f.Quests.ClaimAll(QuestCategories.Achievement), Is.Zero);
        }

        [Test]
        public void ClaimAll_CollectsGrantDetailsMatchingCurrencyDelta()
        {
            Fixture f = Create();
            f.Quests.Advance(QuestMetrics.Tap, f.Row(EntryTapQuest).target);

            BigNumber before = f.Currencies.Get(CurrencyIds.SpiritStone);
            var grants = new List<QuestSystem.RewardGrant>();
            int claimed = f.Quests.ClaimAll(QuestCategories.Achievement, grants);
            BigNumber after = f.Currencies.Get(CurrencyIds.SpiritStone);

            Assert.That(claimed, Is.GreaterThanOrEqualTo(1));
            Assert.That(grants, Is.Not.Empty, "领取成功必须给出明细");

            BigNumber granted = BigNumber.Zero;
            foreach (QuestSystem.RewardGrant grant in grants)
            {
                if (grant.rewardId == CurrencyIds.SpiritStone) granted += grant.amount;
            }

            Assert.That((after - before).ToDouble(), Is.EqualTo(granted.ToDouble()).Within(0.001),
                "提示的明细合计必须等于实际入账");
        }

        [Test]
        public void ClaimAll_MergesSameCurrencyIntoOneGrant()
        {
            Fixture f = Create();
            // tap200 / tap2000 两条同指标成就一起达成，明细里灵石应合并成一条而不是两行
            f.Quests.Advance(QuestMetrics.Tap, f.Row(AchTapQuest).target);

            var grants = new List<QuestSystem.RewardGrant>();
            f.Quests.ClaimAll(QuestCategories.Achievement, grants);

            int stoneEntries = 0;
            BigNumber stoneAmount = BigNumber.Zero;
            foreach (QuestSystem.RewardGrant grant in grants)
            {
                if (grant.rewardId != CurrencyIds.SpiritStone) continue;
                stoneEntries++;
                stoneAmount += grant.amount;
            }

            Assert.That(stoneEntries, Is.EqualTo(1), "同类货币必须合并成一条");
            Assert.That(stoneAmount.ToDouble(), Is.EqualTo(650).Within(0.001), "150 + 500");
        }

        [Test]
        public void ClaimAll_ArtifactReward_IsNamedInSummary()
        {
            Fixture f = Create();
            QuestRow artifactQuest = f.Row("quest_ach_secret25");
            f.Quests.Advance(QuestMetrics.Secret, artifactQuest.target);

            var grants = new List<QuestSystem.RewardGrant>();
            f.Quests.ClaimAll(QuestCategories.Achievement, grants);

            Assert.That(f.Quests.DescribeGrants(grants), Does.Contain("紫电青霜剑"),
                "法宝奖励提示中文名，不暴露内部 ID");
        }

        [Test]
        public void ClaimAll_SecondCall_CollectsNothing()
        {
            Fixture f = Create();
            f.Quests.Advance(QuestMetrics.Tap, f.Row(EntryTapQuest).target);
            f.Quests.ClaimAll(QuestCategories.Achievement);

            var grants = new List<QuestSystem.RewardGrant>();
            Assert.That(f.Quests.ClaimAll(QuestCategories.Achievement, grants), Is.Zero);
            Assert.That(grants, Is.Empty, "没有可领任务时不能凭空产生明细");
        }

        [Test]
        public void DescribeGrants_FormatsCurrenciesAndArtifactNames()
        {
            Fixture f = Create();
            var grants = new List<QuestSystem.RewardGrant>
            {
                new QuestSystem.RewardGrant { rewardId = CurrencyIds.SpiritStone, amount = 650 },
                new QuestSystem.RewardGrant { rewardId = CurrencyIds.TalentPoints, amount = 5 },
                new QuestSystem.RewardGrant { rewardId = "artifact_3_power", amount = 1 }
            };

            Assert.That(f.Quests.DescribeGrants(grants),
                Is.EqualTo("灵石 ◆650 · 天赋点 ×5 · 紫电青霜剑 ×1"));
        }

        [Test]
        public void Advance_CrossingTarget_NotifiesOnce()
        {
            Fixture f = Create();
            var achieved = new List<QuestRow>();
            f.Quests.AchievedHandler = row => achieved.Add(row);

            f.Quests.Advance(QuestMetrics.Tap, f.Row(EntryTapQuest).target - 1);
            Assert.That(achieved, Is.Empty, "未到目标不提示");

            f.Quests.Advance(QuestMetrics.Tap, 1);
            Assert.That(achieved.Count, Is.EqualTo(1));
            Assert.That(achieved[0].id, Is.EqualTo(EntryTapQuest));

            f.Quests.Advance(QuestMetrics.Tap, 1);
            Assert.That(achieved.Count, Is.EqualTo(1), "跨过目标后继续累加不能重复提示");
        }

        [Test]
        public void Advance_CrossingMultipleTargets_NotifiesFirstOnly()
        {
            Fixture f = Create();
            var achieved = new List<QuestRow>();
            f.Quests.AchievedHandler = row => achieved.Add(row);

            // 一次推进同时跨过 200 / 2000 两条成就：只提示第一条，其余靠任务入口红点
            f.Quests.Advance(QuestMetrics.Tap, f.Row(AchTapQuest).target);

            Assert.That(achieved.Count, Is.EqualTo(1));
            Assert.That(achieved[0].id, Is.EqualTo(EntryTapQuest));
        }

        [Test]
        public void Advance_AlreadyClaimedQuest_DoesNotNotify()
        {
            Fixture f = Create();
            var achieved = new List<QuestRow>();
            f.Quests.AchievedHandler = row => achieved.Add(row);

            f.Quests.Advance(QuestMetrics.Tap, f.Row(EntryTapQuest).target);
            f.Quests.Claim(EntryTapQuest);

            // 模拟改表 / 老存档导致已领取任务的计数低于目标：再次跨过时不能重复提示
            CounterEntry tap = f.Meta.questCounters.Find(c => c.id == QuestMetrics.Tap);
            Assert.That(tap, Is.Not.Null);
            tap.value = f.Row(EntryTapQuest).target - 1;

            f.Quests.Advance(QuestMetrics.Tap, 1);

            Assert.That(achieved.Count, Is.EqualTo(1), "已领取的任务不再提示");
        }
    }

    /// <summary>图鉴：收录状态、条目装配、分类过滤。</summary>
    public class CodexSystemTests
    {
        sealed class Fixture
        {
            public CodexSystem Codex;
            public MetaData Meta;
            public RealmSystem Realms;
            public GameConfigs Configs;
        }

        static Fixture Create()
        {
            var configs = TestConfigs.Load();
            var save = new GameSaveData();
            var realms = new RealmSystem(configs, save.run);

            return new Fixture
            {
                Configs = configs,
                Codex = new CodexSystem(configs, save.meta, realms),
                Meta = save.meta,
                Realms = realms
            };
        }

        [Test]
        public void NewSave_NothingDiscovered()
        {
            Fixture f = Create();

            Assert.That(f.Codex.Discovered(CodexCategories.Realm), Is.Zero);
            Assert.That(f.Codex.Discovered(CodexCategories.Artifact), Is.Zero);
            Assert.That(f.Codex.Discovered(CodexCategories.Boss), Is.Zero);
        }

        [Test]
        public void ObserveRealm_KeepsHighestOrder()
        {
            Fixture f = Create();

            f.Codex.ObserveRealm(4);
            f.Codex.ObserveRealm(2);

            Assert.That(f.Codex.MaxRealmOrder, Is.EqualTo(4));
            Assert.That(f.Meta.maxRealmOrder, Is.EqualTo(4), "要写进 meta，飞升不清空");
        }

        [Test]
        public void RealmEntries_DiscoveredFollowsMaxOrder()
        {
            Fixture f = Create();

            f.Codex.ObserveRealm(3);

            List<CodexEntry> entries = f.Codex.BuildEntries(CodexCategories.Realm);
            Assert.That(entries.Count, Is.EqualTo(f.Configs.Realms.Count));

            int discovered = 0;
            foreach (CodexEntry entry in entries)
            {
                if (entry.Discovered) discovered++;
            }
            Assert.That(discovered, Is.EqualTo(3), "境界 1~3 已抵达");
        }

        [Test]
        public void ObserveArtifact_IsIdempotent()
        {
            Fixture f = Create();

            f.Codex.ObserveArtifact("artifact_2_power");
            f.Codex.ObserveArtifact("artifact_2_power");

            Assert.That(f.Meta.seenArtifacts.Count, Is.EqualTo(1));
            Assert.That(f.Codex.IsArtifactDiscovered("artifact_2_power"), Is.True);
        }

        [Test]
        public void ObserveArtifact_UnknownIdIgnored()
        {
            Fixture f = Create();

            f.Codex.ObserveArtifact("artifact_not_in_table");
            f.Codex.ObserveArtifact(null);

            Assert.That(f.Meta.seenArtifacts, Is.Empty);
        }

        [Test]
        public void BossEntries_ExcludeTowerLayerBosses()
        {
            Fixture f = Create();

            int expected = 0;
            foreach (BossRow boss in f.Configs.Bosses.Rows)
            {
                if (boss.kind == BossKind.Breakthrough || boss.kind == BossKind.SecretRealm) expected++;
            }

            Assert.That(f.Codex.Total(CodexCategories.Boss), Is.EqualTo(expected));
            Assert.That(expected, Is.LessThan(f.Configs.Bosses.Count), "镇妖塔层主不该进图鉴");
        }

        [Test]
        public void ObserveBoss_MarksDiscovered()
        {
            Fixture f = Create();

            f.Codex.ObserveBoss("boss_secret_01");

            Assert.That(f.Codex.IsBossDiscovered("boss_secret_01"), Is.True);
            Assert.That(f.Codex.Discovered(CodexCategories.Boss), Is.EqualTo(1));
        }

        [Test]
        public void BuildProgressText_ShowsDiscoveredOverTotal()
        {
            Fixture f = Create();

            f.Codex.ObserveBoss("boss_secret_01");

            Assert.That(f.Codex.BuildProgressText(CodexCategories.Boss),
                Is.EqualTo("1/" + f.Codex.Total(CodexCategories.Boss)));
        }

        [Test]
        public void BuildEntries_UnknownCategory_ReturnsEmpty()
        {
            Fixture f = Create();
            Assert.That(f.Codex.BuildEntries(42), Is.Empty);
        }
    }

    /// <summary>任务 / 图鉴与主循环的接线：打坐、炼丹、买货、秘境、塔、渡劫、飞升。</summary>
    public class QuestCodexSessionTests
    {
        static GameSession NewSession(GameSaveData save = null)
            => GameSession.Create(TestConfigs.Load(), save ?? new GameSaveData());

        /// <summary>把战力拉高到能秒杀测试 Boss（结算公式不变，只是给个夸张的倍率）。</summary>
        static void BoostCombatPower(GameSession session, double multiplier = 1e6)
            => session.Stats.All.GetOrCreate(StatIds.CombatPower)
                .AddModifier(StatModifier.Multiply(multiplier, "test:boost"));

        [Test]
        public void TapCultivate_AddsCultivationAndCountsTap()
        {
            var session = NewSession();
            GameConfigs configs = TestConfigs.Load();

            BigNumber gain = session.TapCultivate();

            Assert.That(gain.ToDouble(), Is.EqualTo(1.0).Within(1e-6));
            Assert.That(session.Currencies.Get(CurrencyIds.Cultivation).ToDouble(), Is.EqualTo(1.0).Within(1e-6));
            Assert.That(session.Quests.GetProgress(configs.Quests.Get("quest_ach_tap200")), Is.EqualTo(1));
        }

        [Test]
        public void TapCultivate_Multiplier_AppliesToGain()
        {
            var session = NewSession();

            BigNumber gain = session.TapCultivate(2);

            Assert.That(gain.ToDouble(), Is.EqualTo(2.0).Within(1e-6));
        }

        [Test]
        public void CraftPill_CountsPillQuest()
        {
            var session = NewSession();
            GameConfigs configs = TestConfigs.Load();
            session.Currencies.Add(CurrencyIds.SpiritStone, 1000);
            session.Inventory.TryAdd("herb_juqi", 2);

            Assert.That(session.CraftPill("pill_juqi"), Is.True);
            Assert.That(session.Quests.GetProgress(configs.Quests.Get("quest_ach_pill2")), Is.EqualTo(1));
        }

        [Test]
        public void BuyShopItem_PutsPillInInventory()
        {
            var session = NewSession();
            session.Currencies.Add(CurrencyIds.SpiritStone, 1000);

            Assert.That(session.BuyShopItem("shop_juqi"), Is.True);
            Assert.That(session.Inventory.Get("pill_juqi"), Is.EqualTo(1));
        }

        [Test]
        public void BreakthroughVictory_RecordsQuestAndCodex()
        {
            var session = NewSession();
            GameConfigs configs = TestConfigs.Load();
            session.Realms.SetSubLevel(session.Realms.SubLevelCount); // 渡劫前必须满层
            session.Currencies.Set(CurrencyIds.Cultivation, 100);

            BattleOutcome outcome = session.StartBreakthroughBattle();

            Assert.That(outcome.Victory, Is.True);
            Assert.That(session.Quests.GetProgress(configs.Quests.Get("quest_ach_breakthrough5")), Is.EqualTo(1));
            Assert.That(session.Codex.IsBossDiscovered("boss_lianqi"), Is.True, "渡劫 Boss 要进图鉴");
            Assert.That(session.Codex.MaxRealmOrder, Is.EqualTo(2), "新境界要收录");
        }

        [Test]
        public void SecretVictory_RecordsQuestAndCodexBoss()
        {
            var session = NewSession();
            GameConfigs configs = TestConfigs.Load();
            BoostCombatPower(session);
            BossRow boss = configs.Bosses.Get("boss_secret_01");

            BattleOutcome? outcome = session.ChallengeSecret(boss);

            Assert.That(outcome, Is.Not.Null);
            Assert.That(outcome.Value.Victory, Is.True);
            Assert.That(session.Codex.IsBossDiscovered("boss_secret_01"), Is.True);
            Assert.That(session.Quests.GetProgress(configs.Quests.Get("quest_ach_secret10")), Is.EqualTo(1));
        }

        [Test]
        public void TowerVictory_RaisesTowerMetric()
        {
            var session = NewSession();
            GameConfigs configs = TestConfigs.Load();
            BoostCombatPower(session);

            BattleOutcome? outcome = session.ChallengeTower();

            Assert.That(outcome, Is.Not.Null);
            Assert.That(outcome.Value.Victory, Is.True);
            Assert.That(session.Tower.ClearedFloor, Is.EqualTo(1));
            Assert.That(session.Quests.GetProgress(configs.Quests.Get("quest_ach_tower10")), Is.EqualTo(1));
        }

        [Test]
        public void Ascend_RecordsAscendMetric_AndClaimSurvives()
        {
            var session = NewSession();
            session.Realms.SetRealm("realm_05");                      // 飞升要化神
            session.Realms.SetSubLevel(session.Realms.SubLevelCount); // 且要满层
            session.Currencies.Set(CurrencyIds.Cultivation, new BigNumber(2e9));
            session.Tick(0.01); // 刷新峰值修为

            Assert.That(session.CanAscend, Is.True);
            session.Ascend();

            Assert.That(session.Quests.IsComplete(TestConfigs.Load().Quests.Get("quest_ach_ascend1")), Is.True);
            Assert.That(session.Quests.Claim("quest_ach_ascend1"), Is.True);
            Assert.That(session.Save.meta.claimedQuests.Contains("quest_ach_ascend1"), Is.True,
                "成就领取记录在 meta，飞升后仍保留");
        }

        [Test]
        public void SessionMetrics_UpgradeTalentCaveCritPillUse()
        {
            var session = NewSession();
            GameConfigs configs = TestConfigs.Load();

            // 功法升级 → upgrade（不属于 talent）
            session.Currencies.Add(CurrencyIds.SpiritStone, 1000000);
            Assert.That(session.Upgrades.TryUpgrade("skill_tuna_auto"), Is.True);
            Assert.That(session.Quests.GetProgress(configs.Quests.Get("quest_ach_upgrade25")), Is.EqualTo(1));
            Assert.That(session.Quests.GetProgress(configs.Quests.Get("quest_ach_talent50")), Is.Zero);

            // 天赋加点 → talent
            session.Currencies.Add(CurrencyIds.TalentPoints, 100);
            Assert.That(session.Talents.TryUpgrade("talent_insight"), Is.True);
            Assert.That(session.Quests.GetProgress(configs.Quests.Get("quest_ach_talent50")), Is.EqualTo(1));

            // 洞府扩建 → cave（峰值 = 已建成档位）
            session.Currencies.Set(CurrencyIds.SpiritStone, 1000000);
            Assert.That(session.TryExpandCave(), Is.True);
            Assert.That(session.Quests.GetProgress(configs.Quests.Get("quest_ach_cave3")), Is.EqualTo(1));

            // 暴击必定计数（无保底，用 100% 概率强制）
            session.Stats.All.GetOrCreate(StatIds.CultivationCritChance)
                .AddModifier(StatModifier.Add(1.0, "test:crit"));
            session.RandomSource = () => 0.0;
            session.TapCultivate();
            Assert.That(session.Quests.GetProgress(configs.Quests.Get("quest_ach_crit1000")), Is.EqualTo(1));

            // 服用丹药 → pill_use
            session.Inventory.TryAdd("pill_juqi", 1);
            Assert.That(session.UsePill("pill_juqi"), Is.True);
            Assert.That(session.Quests.GetProgress(configs.Quests.Get("quest_ach_use100")), Is.EqualTo(1));
        }

        [Test]
        public void LoadSave_BackfillsArtifactOwnPeak()
        {
            var save = new GameSaveData();
            for (int i = 0; i < 5; i++)
                save.meta.artifactInstances.Add(new ArtifactInstanceSave { uid = i + 1, id = "artifact_1_power" });

            GameSession session = GameSession.Create(TestConfigs.Load(), save);

            Assert.That(session.Quests.GetProgress(TestConfigs.Load().Quests.Get("quest_ach_own5")), Is.EqualTo(5),
                "读档时按现有库存补登记法宝件数峰值");
        }

        [Test]
        public void OldSave_WithoutQuestAndCodexFields_DoesNotThrow()
        {
            // 模拟"任务/图鉴上线前"的老存档：这些字段在 JSON 里根本不存在。
            var legacy = new GameSaveData();
            legacy.meta.questCounters = null;
            legacy.meta.claimedQuests = null;
            legacy.meta.seenArtifacts = null;
            legacy.meta.seenBosses = null;

            string json = JsonUtility.ToJson(legacy);
            GameSaveData loaded = JsonUtility.FromJson<GameSaveData>(json);

            // 实测：JsonUtility 建对象时会跑字段初始化，缺字段的集合是空集合而不是 null。
            // 这条断言把这个行为钉住 —— 以后换序列化方案（比如改成 System.Text.Json）就会红，提醒补迁移。
            Assert.That(loaded.meta.questCounters, Is.Not.Null);

            // 防御性归一化仍然要有：字段被外部置空（手写 JSON / 换序列化器）时不能崩
            loaded.meta.questCounters = null;
            loaded.meta.claimedQuests = null;
            loaded.meta.seenArtifacts = null;
            loaded.meta.seenBosses = null;

            GameSession session = null;
            Assert.DoesNotThrow(() => session = GameSession.Create(TestConfigs.Load(), loaded));
            Assert.That(session.Quests.ClaimableCount, Is.Zero);
            Assert.That(session.Quests.GetRows(QuestCategories.Achievement), Is.Not.Empty);
            Assert.That(session.Codex.Total(CodexCategories.Boss), Is.GreaterThan(0));
        }

        // ArtifactUpgrade_LightsUpCodexEntry 已删除（T1）：法宝升星路径废弃，
        // 掉落收录图鉴由 NumericalOptimizationTests.Codex_DroppedArtifact_DiscoveredOnPickup 覆盖。
    }

    /// <summary>
    /// 任务面板分组（2026-12-07）：同指标合成一组、组内保持表内顺序、
    /// 可领/已领计数、下一目标跳过已领取 —— 面板只显示这些聚合结果，逻辑必须先在纯逻辑层锁住。
    /// </summary>
    public class QuestGroupTests
    {
        static (QuestSystem quests, GameConfigs configs) Create()
        {
            var configs = TestConfigs.Load();
            var save = new GameSaveData();
            var currencies = new CurrencySystem(new EventBus());
            var realms = new RealmSystem(configs, save.run);
            return (new QuestSystem(configs, save.meta, currencies, realms), configs);
        }

        static QuestGroup Find(List<QuestGroup> groups, string metric)
        {
            foreach (QuestGroup group in groups)
            {
                if (group.Metric == metric) return group;
            }
            Assert.Fail("没有找到指标分组：" + metric);
            return null;
        }

        [Test]
        public void Build_GroupsSameMetricIntoOneRow()
        {
            var (quests, configs) = Create();

            List<QuestGroup> groups = QuestGroups.Build(quests, QuestCategories.Achievement);

            var seen = new HashSet<string>();
            int rows = 0;
            foreach (QuestGroup group in groups)
            {
                Assert.That(seen.Add(group.Metric), Is.True, "同一指标只能出现一组：" + group.Metric);
                rows += group.Total;
            }

            Assert.That(rows, Is.EqualTo(quests.GetRows(QuestCategories.Achievement).Count), "分组不能吞掉任务");
            Assert.That(rows, Is.EqualTo(configs.Quests.Rows.Count));
            Assert.That(Find(groups, QuestMetrics.Tap).Total, Is.EqualTo(4));
            Assert.That(Find(groups, QuestMetrics.Tap).Label, Is.EqualTo("打坐"));
        }

        [Test]
        public void Build_KeepsConfigOrderWithinGroup()
        {
            var (quests, _) = Create();

            List<QuestRow> taps = Find(QuestGroups.Build(quests, QuestCategories.Achievement), QuestMetrics.Tap).Rows;

            for (int i = 1; i < taps.Count; i++)
            {
                Assert.That(taps[i].target, Is.GreaterThan(taps[i - 1].target), "组内必须保持表内（目标值递增）顺序");
            }
        }

        [Test]
        public void Build_ReportsClaimableAndClaimedCounts()
        {
            var (quests, _) = Create();

            QuestGroup fresh = Find(QuestGroups.Build(quests, QuestCategories.Achievement), QuestMetrics.Tap);
            Assert.That(fresh.ClaimableCount, Is.Zero);
            Assert.That(fresh.ClaimedCount, Is.Zero);
            Assert.That(fresh.NextRow.id, Is.EqualTo("quest_ach_tap200"));

            quests.Advance(QuestMetrics.Tap, 200);

            QuestGroup claimable = Find(QuestGroups.Build(quests, QuestCategories.Achievement), QuestMetrics.Tap);
            Assert.That(claimable.ClaimableCount, Is.EqualTo(1));
            Assert.That(claimable.NextRow.id, Is.EqualTo("quest_ach_tap200"), "下一目标仍是未领取的那条");

            Assert.That(quests.Claim("quest_ach_tap200"), Is.True);

            QuestGroup claimed = Find(QuestGroups.Build(quests, QuestCategories.Achievement), QuestMetrics.Tap);
            Assert.That(claimed.ClaimedCount, Is.EqualTo(1));
            Assert.That(claimed.ClaimableCount, Is.Zero);
            Assert.That(claimed.NextRow.id, Is.EqualTo("quest_ach_tap2000"), "已领取的不能再当下一目标");
        }

        [Test]
        public void DisplayName_UnknownMetricFallsBackToRawId()
        {
            Assert.That(QuestMetrics.DisplayName(QuestMetrics.Secret), Is.EqualTo("秘境"));
            Assert.That(QuestMetrics.DisplayName("brand_new_metric"), Is.EqualTo("brand_new_metric"));
            Assert.That(QuestMetrics.DisplayName(string.Empty), Is.EqualTo("未分类"));
        }
    }

    /// <summary>测试共用的配置加载（缺表时给出明确的下一步提示）。</summary>
    internal static class TestConfigs
    {
        public static GameConfigs Load()
        {
            var manifest = AssetDatabase.LoadAssetAtPath<ConfigManifest>("Assets/_Project/Data/Json/ConfigManifest.asset");
            Assert.That(manifest, Is.Not.Null, "找不到 ConfigManifest，请先执行 Tools/配置/导出全部表");
            Assert.That(manifest.quest, Is.Not.Null, "找不到 Quest.json，请先执行 Tools/配置/导出全部表");
            return GameConfigs.Load(manifest);
        }
    }
}
