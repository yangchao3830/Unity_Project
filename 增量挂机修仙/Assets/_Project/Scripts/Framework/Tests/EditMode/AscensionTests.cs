using System.Collections.Generic;
using Game.Core;
using Game.Data;
using Game.Framework.Numbers;
using NUnit.Framework;
using UnityEditor;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 飞升与天赋测试。核心守住：
    /// 1. 奖励公式 = floor(累计获得修为 / ascensionPeakPerPoint)（表值 5e5，门槛 1e7 → 20 点）；
    /// 2. 飞升清 run 与任务（日常+成就）；任务/奇遇/秘境/镇妖塔进度全部清零，只留天赋与飞升次数；
    /// 3. 天赋加成真实生效（且飞升后不清空）。
    /// </summary>
    public class AscensionTests
    {
        static GameConfigs LoadConfigs()
        {
            var manifest = AssetDatabase.LoadAssetAtPath<ConfigManifest>("Assets/_Project/Data/Json/ConfigManifest.asset");
            Assert.That(manifest, Is.Not.Null);
            return GameConfigs.Load(manifest);
        }

        static GameSession SessionWithPeak(double peak)
            => GameSession.Create(LoadConfigs(), new GameSaveData
            {
                run = new RunData
                {
                    // 飞升要「化神大圆满」——第 5 大境界修满（化神分初/中/后期/大圆满）
                    realmId = "realm_05",
                    subLevel = 4,
                    // 老档只有峰值字段：读档时累计修为按峰值兜底，因此这些用例等价于「累计 = 峰值」
                    peakCultivation = BigNumberSave.From(new BigNumber(peak))
                }
            });

        [Test]
        public void Reward_IsLinearInCumulativeGain()
        {
            // 累计 1e6 → 1e6 / 5e5 = 2 点
            var session = SessionWithPeak(1e6);
            Assert.That(session.ComputeAscensionReward().ToDouble(), Is.EqualTo(2).Within(1e-6));

            // 累计 1e7（飞升门槛）→ 20 点
            var bigger = SessionWithPeak(1e7);
            Assert.That(bigger.ComputeAscensionReward().ToDouble(), Is.EqualTo(20).Within(1e-6));
        }

        [Test]
        public void CanAscend_RequiresCumulativeGainAboveRequirement()
        {
            // 配置门槛 1e7
            Assert.That(SessionWithPeak(1e6).CanAscend, Is.False);
            Assert.That(SessionWithPeak(1e7).CanAscend, Is.True);
        }

        [Test]
        public void CanAscend_UsesCumulativeGain_NotHeldPeak()
        {
            var session = SessionWithPeak(1e6);

            // 直接把累计补到门槛（不经过 Tick，持有峰值仍是 1e6）
            session.Currencies.Add(CurrencyIds.Cultivation, new BigNumber(9e6));

            Assert.That(session.PeakCultivation.ToDouble(), Is.EqualTo(1e6).Within(1e-6), "峰值不涨");
            Assert.That(session.TotalCultivationGained.ToDouble(), Is.EqualTo(1e7).Within(1e-6), "累计达到门槛");
            Assert.That(session.CanAscend, Is.True, "飞升按累计获得修为判定");
            Assert.That(session.ComputeAscensionReward().ToDouble(), Is.EqualTo(20).Within(1e-6));
        }

        [Test]
        public void SubBreakthroughRefund_DoesNotInflateCumulativeGain()
        {
            var session = GameSession.Create(LoadConfigs(), new GameSaveData
            {
                run = new RunData { realmId = "realm_02" }
            });
            session.RandomSource = () => 1.0; // 必失败

            BigNumber cost = session.Realms.GetSubBreakthroughRequirement();
            session.Currencies.Add(CurrencyIds.Cultivation, cost * 2);
            double before = session.TotalCultivationGained.ToDouble();

            Assert.That(session.TrySubBreakthrough(out bool success), Is.True);
            Assert.That(success, Is.False);
            Assert.That(session.TotalCultivationGained.ToDouble(), Is.EqualTo(before).Within(1e-6),
                "突破失败返还的修为不计入累计获得");
        }

        [Test]
        public void CumulativeGain_SurvivesSaveRoundTrip_AndResetsOnAscend()
        {
            // 大乘：没有下一境，读档自动进阶不会把修为消耗掉，便于精确断言
            var session = GameSession.Create(LoadConfigs(), new GameSaveData
            {
                run = new RunData { realmId = "realm_08" }
            });
            session.Currencies.Add(CurrencyIds.Cultivation, new BigNumber(4e6));
            Assert.That(session.TotalCultivationGained.ToDouble(), Is.EqualTo(4e6).Within(1e-6));

            var restored = GameSession.Create(LoadConfigs(), session.ExportSave());
            Assert.That(restored.TotalCultivationGained.ToDouble(), Is.EqualTo(4e6).Within(1e-6),
                "累计获得修为随存档往返保留");

            restored.Currencies.Add(CurrencyIds.Cultivation, new BigNumber(6e6));
            Assert.That(restored.CanAscend, Is.True);
            restored.Ascend();
            Assert.That(restored.TotalCultivationGained.IsZero, Is.True, "飞升后累计获得修为清零");
        }

        [Test]
        public void Talents_AllCappedAtTen_FortuneUnlockedAtZero()
        {
            var configs = LoadConfigs();
            foreach (var row in configs.Talents.Rows)
            {
                Assert.That(row.maxLevel, Is.EqualTo(10), row.id + " 天赋上限应为 10");
            }

            Assert.That(configs.Talents.Get("talent_fortune").unlockAscension, Is.EqualTo(0),
                "财运：0 次飞升即可解锁");
        }

        [Test]
        public void Ascend_ThrowsWhenNotReady()
        {
            var session = SessionWithPeak(1e6);
            Assert.Throws<System.InvalidOperationException>(() => session.Ascend());
        }

        [Test]
        public void Ascend_ResetsRunAndGrantsTalents()
        {
            var session = SessionWithPeak(1e7);
            session.Currencies.Set(CurrencyIds.SpiritStone, 10000);

            AscensionResult result = session.Ascend();

            Assert.That(result.TalentPointsGained.ToDouble(), Is.EqualTo(20).Within(1e-6));
            Assert.That(result.AscensionCount, Is.EqualTo(1));
            Assert.That(session.Currencies.Get(CurrencyIds.TalentPoints).ToDouble(), Is.EqualTo(20).Within(1e-6));

            // 本轮重置
            Assert.That(session.Realms.CurrentRealmId, Is.EqualTo("realm_01"));
            Assert.That(session.Currencies.Get(CurrencyIds.Cultivation).IsZero, Is.True);
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(), Is.EqualTo(1000).Within(1e-6),
                "灵石保留 10%");
            Assert.That(session.PeakCultivation.IsZero, Is.True, "峰值修为重置");
        }

        [Test]
        public void Ascend_ClearsUpgradeLevels()
        {
            var session = SessionWithPeak(1e7);
            session.Currencies.Add(CurrencyIds.SpiritStone, 100000);
            Assert.That(session.Configs.Skills.TryGet("skill_tuna_auto", out var skillRow), Is.True);
            Assert.That(session.SkillLoadout.TryAcquire(skillRow), Is.True);
            session.Upgrades.TryUpgrade("skill_tuna_auto");

            session.Ascend();

            Assert.That(session.Upgrades.GetLevel("skill_tuna_auto"), Is.EqualTo(0), "飞升后功法等级清零");
            Assert.That(session.Save.run.skillCopies.FindAll(c => c != null && c.value > 0), Has.Count.EqualTo(1),
                "飞升后重发一本凡品功法");
            Assert.That(session.SkillLoadout.GetEquippedIds(), Has.Count.EqualTo(1), "新功法自动进空槽");
        }

        [Test]
        public void Ascend_KeepsAchievements()
        {
            var session = SessionWithPeak(1e7);

            // 任务：成就计数攒起来；先领一条成就，验证计数与领取记录跨飞升保留
            session.Quests.Advance(QuestMetrics.Tap, 2000);
            Assert.That(session.Save.meta.questCounters, Is.Not.Empty);
            Assert.That(session.Quests.Claim("quest_ach_tap2000"), Is.True);

            // 镇妖塔：爬到 7 层，有战力快照与里程碑记录
            session.Save.run.towerFloor = 7;
            session.Save.run.towerPowerLog = new List<double> { 1d, 2d, 3d };
            session.Save.run.towerChestClaimedFloor = 10;

            // 秘境：打光第一阶的次数（只影响这一阶）
            BossRow secretBoss = session.Configs.Bosses.Get("boss_secret_01");
            for (int i = 0; i < session.Secrets.MaxAttempts; i++) session.ChallengeSecret(secretBoss);
            Assert.That(session.Secrets.AttemptsLeft(secretBoss), Is.Zero);

            // 奇遇：抛一条待处理
            session.Encounters.Tick(session.Encounters.Interval + 1);
            Assert.That(session.Encounters.HasPending, Is.True);

            session.Ascend();

            // 成就跨飞升保留：计数与领取记录都不清空，奖励不可重复领取
            Assert.That(session.Save.meta.questCounters.Exists(c => c.id == QuestMetrics.Tap), Is.True,
                "成就计数跨飞升保留");
            Assert.That(session.Save.meta.claimedQuests, Does.Contain("quest_ach_tap2000"),
                "成就领取记录跨飞升保留");
            Assert.That(session.Quests.Claim("quest_ach_tap2000"), Is.False, "成就奖励不可重复领取");
            Assert.That(session.Save.meta.ascensionCount, Is.EqualTo(1));

            // 秘境：所有阶次数回满
            Assert.That(session.Secrets.AttemptsLeft(secretBoss), Is.EqualTo(session.Secrets.MaxAttempts));

            // 镇妖塔：层数/快照/里程碑归零
            Assert.That(session.Tower.ClearedFloor, Is.EqualTo(0), "飞升后镇妖塔层数清零");
            Assert.That(session.Save.run.towerPowerLog, Is.Empty);
            Assert.That(session.Save.run.towerChestClaimedFloor, Is.EqualTo(0));

            // 奇遇：待处理与冷却清空
            Assert.That(session.Encounters.HasPending, Is.False);
        }

        [Test]
        public void Talent_PurchaseRaisesStats()
        {
            var session = SessionWithPeak(1e7);
            session.Ascend();

            double before = session.Stats.CultivationPerSec.ToDouble();
            Assert.That(session.Talents.TryUpgrade("talent_insight"), Is.True,
                "天赋点足够时应该能买悟性");

            // 悟性每级 +2% 修为产出
            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(before * 1.02).Within(1e-6));
        }

        [Test]
        public void Talent_ProductionBonus_AppliesToAutoAndTap()
        {
            var session = SessionWithPeak(1e7);
            session.Ascend();
            session.RandomSource = () => 1.0; // 固定不暴击，点击结算可精确断言
            session.Currencies.Set(CurrencyIds.TalentPoints, new BigNumber(100000));

            // 悟性：修为产出 +2%/级，自动秒产与点击容器同步 +10%
            double cultPerSecBefore = session.Stats.CultivationPerSec.ToDouble();
            double cultPerTapBefore = session.Stats.CultivationPerTapTotal.ToDouble();
            for (int i = 0; i < 5; i++)
                Assert.That(session.Talents.TryUpgrade("talent_insight"), Is.True, "天赋点足够时应能升悟性");

            Assert.That(session.Stats.CultivationPerSec.ToDouble(),
                Is.EqualTo(cultPerSecBefore * 1.10).Within(1e-6), "修为产出天赋必须作用于自动修为");
            Assert.That(session.Stats.CultivationPerTapTotal.ToDouble(),
                Is.EqualTo(cultPerTapBefore * 1.10).Within(1e-6), "修为产出天赋必须作用于点击修为");

            // 财运：灵石产出 +5%/级，秒产与点击加值同步 +20%（点击灵石 = 秒产 + 点击加值净值）
            double stonePerSecBefore = session.Stats.SpiritStonePerSec.ToDouble();
            double stoneClickBefore = stonePerSecBefore + session.Stats.SpiritStonePerTap;
            for (int i = 0; i < 4; i++)
                Assert.That(session.Talents.TryUpgrade("talent_fortune"), Is.True, "天赋点足够时应能升财运");

            Assert.That(session.Stats.SpiritStonePerSec.ToDouble(),
                Is.EqualTo(stonePerSecBefore * 1.20).Within(1e-6), "灵石产出天赋必须作用于自动灵石");
            double stoneClickAfter = session.Stats.SpiritStonePerSec.ToDouble() + session.Stats.SpiritStonePerTap;
            // 点击灵石 = 秒产 +（点击容器 1 × (1 + 财运 %) − 1）：秒产部分 +20%，点击加值基值也 +20%
            Assert.That(stoneClickAfter - stoneClickBefore,
                Is.EqualTo(stonePerSecBefore * 0.20 + 0.20).Within(1e-6),
                "灵石产出天赋必须作用于点击灵石");

            // 点击真实入账：单次点击修为 = 加成后的点击容器（与自动线同一加成口径）
            double tapGainBefore = session.TapCultivate().ToDouble();
            Assert.That(tapGainBefore,
                Is.EqualTo(session.Stats.CultivationPerTapTotal.Rounded().ToDouble()).Within(1e-6),
                "点击修为按点击容器入账");

            for (int i = 0; i < 10; i++)
                Assert.That(session.Talents.TryUpgrade("talent_daoxin"), Is.True, "天赋点足够时应能升道心");
            for (int i = 0; i < 10; i++)
                Assert.That(session.Talents.TryUpgrade("talent_void"), Is.True, "天赋点足够时应能升虚空之体");

            BigNumber expectedStoneTap = session.Stats.SpiritStonePerSec
                                         + new BigNumber(session.Stats.SpiritStonePerTap);
            double tapGainAfter = session.TapCultivate().ToDouble();

            Assert.That(tapGainAfter, Is.GreaterThan(tapGainBefore), "道心提高修为产出后点击修为应更高");
            Assert.That(tapGainAfter,
                Is.EqualTo(session.Stats.CultivationPerTapTotal.Rounded().ToDouble()).Within(1e-6),
                "点击修为实时读取天赋加成后的容器");
            Assert.That(session.LastTapStoneGain.ToDouble(),
                Is.EqualTo(expectedStoneTap.Rounded().ToDouble()).Within(1e-6),
                "点击灵石按加成后的秒产+点击加值入账");
        }

        [Test]
        public void Talent_SurvivesAscension()
        {
            var session = SessionWithPeak(1e7);
            session.Ascend();
            session.Talents.TryUpgrade("talent_insight");
            int levelBefore = session.Talents.GetLevel("talent_insight");

            // 再攒够一次飞升
            var save = session.ExportSave();
            save.run.realmId = "realm_05";
            save.run.subLevel = 4;
            save.run.                    peakCultivation = BigNumberSave.From(new BigNumber(1e7));
            var second = GameSession.Create(LoadConfigs(), save);
            second.Ascend();

            Assert.That(second.Talents.GetLevel("talent_insight"), Is.EqualTo(levelBefore), "天赋等级必须跨飞升保留");
        }

        [Test]
        public void Codex_PurchaseDeductsTalentPointsAndBlocksDuplicate()
        {
            var session = SessionWithPeak(1e6);
            session.Currencies.Set(CurrencyIds.TalentPoints, 100);

            Assert.That(session.AscensionCodex.TryPurchase("codex_qinglian"), Is.True);

            Assert.That(session.Currencies.Get(CurrencyIds.TalentPoints).ToDouble(),
                Is.EqualTo(95).Within(1e-6), "青莲道种定价 5 点");
            Assert.That(session.AscensionCodex.IsOwned("codex_qinglian"), Is.True);

            // 一次性买断：重复购买不允许，也不重复扣费
            Assert.That(session.AscensionCodex.TryPurchase("codex_qinglian"), Is.False);
            Assert.That(session.Currencies.Get(CurrencyIds.TalentPoints).ToDouble(), Is.EqualTo(95).Within(1e-6));
        }

        [Test]
        public void Codex_BuffAppliesToStats()
        {
            var session = SessionWithPeak(1e6);
            double before = session.Stats.CultivationPerSec.ToDouble();

            session.Currencies.Set(CurrencyIds.TalentPoints, 10000);
            Assert.That(session.AscensionCodex.TryPurchase("codex_qinglian"), Is.True, "修为产出 +5%");
            Assert.That(session.AscensionCodex.TryPurchase("codex_jiuzhuan"), Is.True, "修为产出 +15%");
            session.RebuildStats();

            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(before * 1.2).Within(1e-6));
        }

        [Test]
        public void Codex_FailsWithoutPointsOrUnknownId()
        {
            var session = SessionWithPeak(1e6);

            Assert.That(session.AscensionCodex.TryPurchase("codex_zhenyue"), Is.False, "余额不足");
            Assert.That(session.AscensionCodex.IsOwned("codex_zhenyue"), Is.False);
            Assert.That(session.Currencies.Get(CurrencyIds.TalentPoints).IsZero, Is.True, "失败不扣费");

            Assert.That(session.AscensionCodex.TryPurchase("codex_not_exist"), Is.False, "未知 ID 不生效");
        }

        [Test]
        public void Codex_SurvivesAscensionAndSaveRoundTrip()
        {
            var session = SessionWithPeak(1e7);
            session.Currencies.Set(CurrencyIds.TalentPoints, 10);
            Assert.That(session.AscensionCodex.TryPurchase("codex_qinglian"), Is.True);

            session.Ascend();
            Assert.That(session.AscensionCodex.IsOwned("codex_qinglian"), Is.True, "图鉴跨飞升保留");

            var restored = GameSession.Create(LoadConfigs(), session.ExportSave());
            Assert.That(restored.AscensionCodex.IsOwned("codex_qinglian"), Is.True, "存档往返后图鉴保留");
        }

        [Test]
        public void Codex_DrawRandom_GrantsUnownedAndSpendsCost()
        {
            var session = SessionWithPeak(1e6);
            var cost = session.AscensionCodex.DrawCost;
            session.Currencies.Set(CurrencyIds.TalentPoints, cost * new BigNumber(2));
            session.AscensionCodex.RandomSource = () => 0.0; // 首行权重最大，0 必中第一件

            CodexRow first = session.AscensionCodex.Definitions[0];
            AscensionCodexSystem.DrawResult result = session.AscensionCodex.TryDrawRandom();

            Assert.That(result, Is.Not.Null);
            Assert.That(result.IsNew, Is.True);
            Assert.That(result.Row.id, Is.EqualTo(first.id));
            Assert.That(session.AscensionCodex.IsOwned(first.id), Is.True);
            Assert.That(session.Currencies.Get(CurrencyIds.TalentPoints).ToDouble(),
                Is.EqualTo(cost.ToDouble()).Within(1e-6), "抽中新图鉴按单次花费扣点");
        }

        [Test]
        public void Codex_DrawRandom_DuplicateRefundsConfiguredRatio()
        {
            var session = SessionWithPeak(1e6);
            CodexRow first = session.AscensionCodex.Definitions[0];

            session.Currencies.Set(CurrencyIds.TalentPoints, new BigNumber(1000));
            Assert.That(session.AscensionCodex.TryPurchase(first.id), Is.True);

            session.Currencies.Set(CurrencyIds.TalentPoints, new BigNumber(1000));
            session.AscensionCodex.RandomSource = () => 0.0; // 再抽中同一件

            AscensionCodexSystem.DrawResult result = session.AscensionCodex.TryDrawRandom();

            double cost = session.AscensionCodex.DrawCost.ToDouble();
            double refund = cost * session.AscensionCodex.DrawRefundRatio;
            Assert.That(result, Is.Not.Null);
            Assert.That(result.IsNew, Is.False);
            Assert.That(result.Row.id, Is.EqualTo(first.id));
            Assert.That(session.AscensionCodex.OwnedCount, Is.EqualTo(1), "重复收录不重复计数");
            Assert.That(session.Currencies.Get(CurrencyIds.TalentPoints).ToDouble(),
                Is.EqualTo(1000 - cost + refund).Within(1e-6), "重复按配置比例返还天赋点");
        }

        [Test]
        public void Codex_DrawRandom_FailsWithoutPointsAndKeepsState()
        {
            var session = SessionWithPeak(1e6);
            double cost = session.AscensionCodex.DrawCost.ToDouble();
            session.Currencies.Set(CurrencyIds.TalentPoints, new BigNumber(cost - 1));
            session.AscensionCodex.RandomSource = () => 0.0;

            Assert.That(session.AscensionCodex.TryDrawRandom(), Is.Null, "余额不足不得开抽");
            Assert.That(session.Currencies.Get(CurrencyIds.TalentPoints).ToDouble(),
                Is.EqualTo(cost - 1).Within(1e-6), "失败不扣费");
            Assert.That(session.AscensionCodex.OwnedCount, Is.EqualTo(0), "失败不发图鉴");
        }

        [Test]
        public void Codex_DrawRandom_FailsWhenComplete()
        {
            var session = SessionWithPeak(1e6);
            session.Currencies.Set(CurrencyIds.TalentPoints, new BigNumber(1e6));
            foreach (CodexRow row in session.AscensionCodex.Definitions)
            {
                Assert.That(session.AscensionCodex.TryPurchase(row.id), Is.True);
            }

            double before = session.Currencies.Get(CurrencyIds.TalentPoints).ToDouble();
            session.AscensionCodex.RandomSource = () => 0.0;

            Assert.That(session.AscensionCodex.IsComplete, Is.True);
            Assert.That(session.AscensionCodex.TryDrawRandom(), Is.Null, "集齐后不得开抽");
            Assert.That(session.Currencies.Get(CurrencyIds.TalentPoints).ToDouble(),
                Is.EqualTo(before).Within(1e-6), "集齐后拒绝不得白扣费");
        }

        [Test]
        public void SaveRoundTrip_KeepsTalentAndAscensionCount()
        {
            var session = SessionWithPeak(1e7);
            session.Ascend();
            session.Talents.TryUpgrade("talent_insight");

            var exported = session.ExportSave();
            var restored = GameSession.Create(LoadConfigs(), exported);

            Assert.That(restored.Talents.GetLevel("talent_insight"), Is.EqualTo(1));
            Assert.That(restored.Save.meta.ascensionCount, Is.EqualTo(1));
            Assert.That(restored.Currencies.Get(CurrencyIds.TalentPoints).ToDouble(),
                Is.EqualTo(session.Currencies.Get(CurrencyIds.TalentPoints).ToDouble()).Within(1e-6));
        }
    }
}
