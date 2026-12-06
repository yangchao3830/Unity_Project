using System;
using Game.Battle;
using Game.Core;
using Game.Data;
using Game.Framework.Stats;
using NUnit.Framework;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 批次⑥：P1-2 塔快照血量/奖励/里程碑宝箱；秘境固定奖励正常结算；P1-4 天劫疗伤。
    /// </summary>
    public class Batch6Tests
    {
        static GameSession NewSession() => GameSession.Create(TestConfigs.Load(), new GameSaveData());

        static void Boost(GameSession session, double multiplier = 1000)
            => session.Stats.All.GetOrCreate(StatIds.CombatPower)
                .AddModifier(StatModifier.FinalMultiply(multiplier, "test:boost"));

        // ---------------- P1-2 塔快照口径 ----------------

        [Test]
        public void Tower_FloorSix_UsesFiveFloorsAgoSnapshot()
        {
            var session = NewSession();
            Boost(session, 10); // 战力 1,000

            Assert.That(session.ChallengeTower().Value.Victory, Is.True); // 第 1 层：log[0] = 1000
            Assert.That(session.ChallengeTower().Value.Victory, Is.True); // 第 2 层

            // 第 6 层参考 = 第 1 层清关战力（log[0]）；血量 ×1.2、奖励 ×0.01（快照化 + 每日限次双防洪闸）
            BossRow boss6 = session.Tower.BuildBoss(6);
            Assert.That(boss6.hpBase, Is.EqualTo(1000 * 1.2).Within(1e-6), "血量 = 5 层前快照 × 1.2");
            Assert.That(boss6.rewardCount, Is.EqualTo(1000 * 0.01).Within(1e-6), "奖励 = 5 层前快照 × 0.01");
        }

        [Test]
        public void Tower_MilestoneChest_EveryTenFloors_Once()
        {
            var save = new GameSaveData();
            save.run.towerFloor = 9; // 直接摆到 9 层，下一战跨过第 10 层
            var session = GameSession.Create(TestConfigs.Load(), save);
            Boost(session);

            Assert.That(session.ChallengeTower().Value.Victory, Is.True);
            Assert.That(session.Tower.LastChestReward.ToDouble(), Is.GreaterThan(0), "第 10 层里程碑宝箱");

            Assert.That(session.ChallengeTower().Value.Victory, Is.True); // 第 11 层
            Assert.That(session.Tower.LastChestReward.IsZero, Is.True, "非里程碑层不发宝箱");
        }

        [Test]
        public void Tower_DailyChallengeLimit_TwentyPerDay()
        {
            var session = NewSession();

            int wins = 0;
            for (int i = 0; i < 25; i++)
            {
                // RebuildStats 会清测试修饰器：真实玩家战力来自投资不受影响，测试需每层重挂
                session.Stats.All.GetOrCreate(StatIds.CombatPower)
                    .AddModifier(StatModifier.FinalMultiply(1000, "test:boost" + i));

                BattleOutcome? outcome = session.ChallengeTower();
                if (outcome != null && outcome.Value.Victory) wins++;
            }

            Assert.That(session.Tower.ChallengesLeftToday, Is.Zero);
            Assert.That(wins, Is.EqualTo(20), "每日 20 次胜利上限（快照奖励防洪闸）");
        }

        // ---------------- 秘境正常结算（2026-12-06 移除三门） ----------------

        [Test]
        public void Secret_ZeroInvestment_LosesHighTierBoss_AndPaysNothing()
        {
            var session = NewSession(); // 零投资战力，正常打不过高阶
            BossRow boss = session.Configs.Bosses.Get("boss_secret_04");
            double before = session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble();

            BattleOutcome? outcome = session.ChallengeSecret(boss);
            Assert.That(outcome, Is.Not.Null);
            Assert.That(outcome.Value.Victory, Is.False, "没有稳妥门，战力不足就是失败");
            Assert.That(session.LastSecretReward.IsZero, Is.True);
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(), Is.EqualTo(before).Within(1e-6),
                "失败不发灵石");
        }

        [Test]
        public void Secret_Win_PaysFixedReward_Once()
        {
            var session = NewSession();
            Boost(session);
            session.RandomSource = () => 0.999; // 落在「只掉灵石」区间，避免掉落干扰断言
            BossRow boss = session.Configs.Bosses.Get("boss_secret_03");

            BattleOutcome? outcome = session.ChallengeSecret(boss);
            Assert.That(outcome, Is.Not.Null);
            Assert.That(outcome.Value.Victory, Is.True);
            Assert.That(session.LastSecretReward.ToDouble(), Is.EqualTo(boss.rewardCount).Within(1e-6),
                "固定奖励按表发放");
        }

        // ---------------- P1-4 天劫疗伤 ----------------

        [Test]
        public void Tribulation_Failure_StartsRecoveryCooldown()
        {
            var session = NewSession();
            long ticks = 6_371_000_000_000_000_000;
            session.TicksSource = () => ticks;

            session.Realms.SetSubLevel(session.Realms.SubLevelCount);
            session.Currencies.Set(CurrencyIds.Cultivation, 10_000);
            session.Stats.All.GetOrCreate(StatIds.CombatPower)
                .AddModifier(StatModifier.Multiply(1e-9, "test:weak")); // 强制失败

            Assert.That(session.CanChallengeBreakthrough, Is.True);
            BattleOutcome outcome = session.StartBreakthroughBattle();
            Assert.That(outcome.Victory, Is.False);

            Assert.That(session.InTribulationRecovery, Is.True, "渡劫失败进入疗伤期");
            Assert.That(session.CanChallengeBreakthrough, Is.False, "疗伤期内不能渡劫");

            ticks += (long)(61 * TimeSpan.TicksPerSecond);
            Assert.That(session.InTribulationRecovery, Is.False, "冷却随绝对时间戳自然结束");
            Assert.That(session.CanChallengeBreakthrough, Is.True);
        }

        [Test]
        public void Tribulation_Victory_DoesNotStartCooldown()
        {
            var session = NewSession();
            long ticks = 6_371_000_000_000_000_000;
            session.TicksSource = () => ticks;
            session.Realms.SetSubLevel(session.Realms.SubLevelCount);
            session.Currencies.Set(CurrencyIds.Cultivation, 10_000);
            Boost(session);

            Assert.That(session.StartBreakthroughBattle().Victory, Is.True);
            Assert.That(session.InTribulationRecovery, Is.False, "胜利不留疗伤冷却");
        }
    }
}
