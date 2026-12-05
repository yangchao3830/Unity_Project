using System;
using Game.Core;
using Game.Data;
using Game.Framework.Numbers;
using NUnit.Framework;

namespace Game.Framework.Tests
{
    /// <summary>
    /// M1 数值止血（2026-11-24）：
    /// 1. 战力接经济线——CombatPower 基值 = 实际修为秒产 × combatPowerPerCultivation；
    /// 2. 判率突破连败保底——连败 2 次必成，失败返还 70% → 85% → 100% 递增；
    /// 3. 奖励动态定价——奇遇/日常任务按「当前秒产 × 时间当量」结算，不再被数值膨胀贬值。
    /// </summary>
    public class M1NumericalBalanceTests
    {
        static GameSession NewSession() => GameSession.Create(TestConfigs.Load());

        static void GiveStone(GameSession session, double amount)
            => session.Currencies.Add(CurrencyIds.SpiritStone, new BigNumber(amount));

        // ---------------- 战力接经济线 ----------------

        [Test]
        public void CombatPower_TracksActualCultivationPerSec()
        {
            var session = NewSession();
            double powerBefore = session.Stats.CombatPower.ToDouble();
            Assert.That(powerBefore, Is.EqualTo(100).Within(1e-6), "炼气零投资战力 = 1 秒产 × 100");

            GiveStone(session, 1000);
            Assert.That(session.Configs.Skills.TryGet("skill_tuna_auto", out var skillRow), Is.True);
            Assert.That(session.SkillLoadout.TryAcquire(skillRow), Is.True);
            Assert.That(session.Upgrades.TryUpgrade("skill_tuna_auto"), Is.True);

            Assert.That(session.Stats.CombatPower.ToDouble(),
                Is.EqualTo(powerBefore + 200).Within(1e-6),
                "功法投资直接转化为战力（吐纳术 1 级 +2 秒产 → 战力 +200）");
        }

        [Test]
        public void CombatPower_CultivationBuff_DoesNotLeakIntoCombat()
        {
            var session = NewSession();
            double powerBefore = session.Stats.CombatPower.ToDouble();

            // 灵气潮汐：修为秒产 ×2（乘法区）。秒产 buff 挂在 Rebuild 之后，不进战力基值——
            // 战斗加成由护劫丹 / 战意沸腾这类 CombatPower buff 专属提供，两条线保持分离
            Assert.That(session.TryTriggerEncounter("enc_lingqi_tide"), Is.True);
            Assert.That(session.AcceptEncounter(), Is.True);

            Assert.That(session.Stats.CultivationPerSec.ToDouble(),
                Is.EqualTo(2.0).Within(1e-6), "秒产 buff 本身生效");
            Assert.That(session.Stats.CombatPower.ToDouble(),
                Is.EqualTo(powerBefore).Within(1e-6), "秒产 buff 不外溢到战力");
        }

        // ---------------- 判率突破连败保底 ----------------

        [Test]
        public void SubBreakthrough_Pity_GuaranteesAfterTwoConsecutiveFails()
        {
            var session = NewSession();
            session.Realms.SetRealm("realm_02");   // 筑基：判率突破
            session.RandomSource = () => 0.99;     // 必败的骰子

            double cost = session.Realms.GetSubBreakthroughRequirement().ToDouble();
            session.Currencies.Set(CurrencyIds.Cultivation, new BigNumber(cost * 5));

            bool success;
            session.TrySubBreakthrough(out success);
            Assert.That(success, Is.False);
            Assert.That(session.SubBreakthroughFailStreak, Is.EqualTo(1));
            Assert.That(session.IsNextSubBreakthroughGuaranteed, Is.False, "第 1 败还没有保底");

            session.TrySubBreakthrough(out success);
            Assert.That(success, Is.False);
            Assert.That(session.SubBreakthroughFailStreak, Is.EqualTo(2));
            Assert.That(session.IsNextSubBreakthroughGuaranteed, Is.True, "连败 2 次后下次必成");

            // 第三次：骰子仍然必败，但保底生效
            session.TrySubBreakthrough(out success);
            Assert.That(success, Is.True, "保底必成，不看骰子");
            Assert.That(session.Realms.SubLevel, Is.EqualTo(2));
            Assert.That(session.SubBreakthroughFailStreak, Is.Zero, "成功后连败清零");
        }

        [Test]
        public void SubBreakthrough_Failure_ReturnEscalatesWithStreak()
        {
            var session = NewSession();
            session.Realms.SetRealm("realm_02");
            session.RandomSource = () => 0.99;

            double cost = session.Realms.GetSubBreakthroughRequirement().ToDouble();
            session.Currencies.Set(CurrencyIds.Cultivation, new BigNumber(cost * 3));
            double cultivation = session.Currencies.Get(CurrencyIds.Cultivation).ToDouble();

            // 第 1 败：返还基础比例 (1 - failLoss) = 70%
            bool success;
            session.TrySubBreakthrough(out success);
            cultivation -= cost;
            cultivation += cost * (1.0 - session.Realms.SubBreakthroughFailLoss);
            Assert.That(session.Currencies.Get(CurrencyIds.Cultivation).ToDouble(),
                Is.EqualTo(cultivation).Within(1e-6), "第 1 败返还 70%");

            // 第 2 败：连败加成 +15% → 返还 85%
            session.TrySubBreakthrough(out success);
            cultivation -= cost;
            cultivation += cost * (1.0 - session.Realms.SubBreakthroughFailLoss + 0.15);
            Assert.That(session.Currencies.Get(CurrencyIds.Cultivation).ToDouble(),
                Is.EqualTo(cultivation).Within(1e-6), "第 2 败返还 85%");
        }

        // ---------------- 奖励动态定价 ----------------

        [Test]
        public void Quest_DynamicReward_PricedByCurrentRate()
        {
            var session = NewSession();
            QuestRow row = session.Configs.Quests.Get("quest_daily_tap");
            Assert.That(row.rewardTimeSeconds, Is.GreaterThan(0), "日常任务应为动态定价");

            session.Quests.Advance(QuestMetrics.Tap, row.target);

            double expected = session.Stats.SpiritStonePerSec.ToDouble() * row.rewardTimeSeconds;
            Assert.That(session.Quests.Claim(row.id), Is.True);
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(),
                Is.EqualTo(expected).Within(1e-6), "奖励 = 当前灵石秒产 × 时间当量");
        }

        [Test]
        public void Encounter_DynamicReward_ScalesWithProgress()
        {
            var session = NewSession();
            // 大乘：无小境界、无下一境，接受后不会被自动进阶消耗掉，可精确断言
            session.Realms.SetRealm("realm_08");
            EncounterRow row = session.Configs.Encounters.Get("enc_zaohua");
            UnityEngine.Debug.Log($"[M1DIAG] order={session.Realms.Order} row={row?.id} min={row?.minRealmOrder} max={row?.maxRealmOrder} rt={row?.rewardTimeSeconds} pending={session.Encounters.HasPending} manual={session.Encounters.SecondsToManual}");
            Assert.That(row.rewardTimeSeconds, Is.GreaterThan(0), "造化灵雨应为动态定价");

            session.Currencies.Set(CurrencyIds.Cultivation, BigNumber.Zero);
            bool __t = session.TryTriggerEncounter(row.id);
            UnityEngine.Debug.Log($"[M1DIAG] tryTrigger={__t} pendingAfter={session.Encounters.Pending?.id ?? "(none)"}");
            Assert.That(__t, Is.True);
            Assert.That(session.AcceptEncounter(), Is.True);

            double expected = session.Stats.CultivationPerSec.ToDouble() * row.rewardTimeSeconds;
            Assert.That(session.Currencies.Get(CurrencyIds.Cultivation).ToDouble(),
                Is.EqualTo(expected).Within(1e-6),
                "造化灵雨 = 当前修为秒产 × 12 小时（境界分池后改用大乘池条目验证动态定价不贬值）");
        }

        [Test]
        public void DescribeReward_DynamicQuest_ShowsTimeEquivalent()
        {
            var session = NewSession();

            var dynamic = new QuestRow { rewardId = CurrencyIds.SpiritStone, rewardCount = 200, rewardTimeSeconds = 300 };
            Assert.That(session.Quests.DescribeReward(dynamic), Is.EqualTo("◆5分钟产出"));

            var fixedAmount = new QuestRow { rewardId = CurrencyIds.SpiritStone, rewardCount = 200 };
            Assert.That(session.Quests.DescribeReward(fixedAmount), Is.EqualTo("◆200"));
        }

        // ---------------- 配置常量进表 ----------------

        [Test]
        public void Constants_ComeFromGameConfig()
        {
            var session = NewSession();
            GameConfigRow settings = session.Configs.Settings;

            Assert.That(settings.combatPowerPerCultivation, Is.EqualTo(100).Within(1e-9), "战力换算系数来自表");
            Assert.That(settings.ascensionPeakPerPoint, Is.EqualTo(5e5).Within(1e-9), "飞升天赋点换算来自表");
            Assert.That(settings.ascensionKeptStoneRatio, Is.EqualTo(0.1).Within(1e-9), "飞升保石比例来自表");
            Assert.That(settings.breakthroughFailurePenalty, Is.EqualTo(0.3).Within(1e-9), "渡劫败罚比例来自表");

            // P0 批次新增常量进表（灵气余韵 + 判率保底，E2 残留清零）
            Assert.That(settings.lingQiEchoSeconds, Is.EqualTo(900).Within(1e-9), "灵气余韵时长来自表");
            Assert.That(settings.lingQiEchoMultiplier, Is.EqualTo(2).Within(1e-9), "灵气余韵倍率来自表");
            Assert.That(settings.subBreakthroughGuaranteeAfterFails, Is.EqualTo(2), "连败保底次数来自表");
            Assert.That(settings.subBreakthroughKeepEscalationPerFail, Is.EqualTo(0.15).Within(1e-9), "连败返还递增来自表");
        }
    }
}
