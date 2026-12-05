using System;
using Game.Battle;
using Game.Core;
using Game.Data;
using Game.Framework.Stats;
using NUnit.Framework;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 批次③（08 清单 §7.4）：秘境奖励动态定价 + 塔扫荡每日限次。
    /// </summary>
    public class Batch3Tests
    {
        static GameSession NewSession() => GameSession.Create(TestConfigs.Load(), new GameSaveData());

        static void BoostCombatPower(GameSession session)
            => session.Stats.All.GetOrCreate(StatIds.CombatPower)
                .AddModifier(StatModifier.FinalMultiply(1000, "test:boost"));

        // ---------------- 秘境奖励动态定价（批次③-2） ----------------

        [Test]
        public void SecretReward_ScalesWithStoneRate()
        {
            var session = NewSession();
            BossRow boss = session.Configs.Bosses.Get("boss_secret_01");
            Assert.That(boss.rewardTimeSeconds, Is.GreaterThan(0), "秘境 Boss 应为动态定价");

            // 炼气基础灵石秒产 0.5 → 奖励 = 0.5 × 1200 = 600
            Assert.That(session.Secrets.GetReward(boss).ToDouble(), Is.EqualTo(600).Within(1e-6));

            session.Stats.All.GetOrCreate(StatIds.SpiritStonePerSec)
                .AddModifier(StatModifier.Multiply(10, "test:rate"));

            Assert.That(session.Secrets.GetReward(boss).ToDouble(), Is.EqualTo(6000).Within(1e-6),
                "奖励 = 当前灵石秒产 × rewardTimeSeconds");
        }

        [Test]
        public void SecretReward_FallsBackToFixedCount_WithoutResolver()
        {
            var session = NewSession();
            session.Secrets.RewardResolver = null;
            BossRow boss = session.Configs.Bosses.Get("boss_secret_01");

            Assert.That(session.Secrets.GetReward(boss).ToDouble(), Is.EqualTo(boss.rewardCount).Within(1e-6),
                "未注入 resolver 时回退固定 rewardCount");
        }

        [Test]
        public void SecretVictory_PaysDynamicReward()
        {
            var session = NewSession();
            BoostCombatPower(session);
            BossRow boss = session.Configs.Bosses.Get("boss_secret_01");

            BattleOutcome? outcome = session.ChallengeSecret(boss);
            Assert.That(outcome, Is.Not.Null);
            Assert.That(outcome.Value.Victory, Is.True);

            double expected = session.Stats.SpiritStonePerSec.ToDouble() * boss.rewardTimeSeconds;
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(),
                Is.EqualTo(expected).Within(1e-6), "胜利发放动态奖励");
        }

        // ---------------- 塔扫荡每日限次（批次③-3） ----------------

        [Test]
        public void TowerSweep_LimitedThreePerDay()
        {
            var session = NewSession();
            BoostCombatPower(session);
            Assert.That(session.ChallengeTower().Value.Victory, Is.True, "前提：先打上第 1 层");

            Assert.That(session.Tower.Sweep().ToDouble(), Is.GreaterThan(0), "第 1 次扫荡有奖励");
            Assert.That(session.Tower.Sweep().ToDouble(), Is.GreaterThan(0), "第 2 次扫荡有奖励");
            Assert.That(session.Tower.Sweep().ToDouble(), Is.GreaterThan(0), "第 3 次扫荡有奖励");

            Assert.That(session.Tower.Sweep().IsZero, Is.True, "当日第 4 次扫荡应被拒绝");
            Assert.That(session.Tower.SweepsLeftToday, Is.Zero);
            Assert.That(session.Tower.CanSweep, Is.False, "超限后扫荡不可用");
        }

        [Test]
        public void TowerSweep_ResetsNextUtcDay()
        {
            var session = NewSession();
            DateTime now = new DateTime(2026, 11, 29, 10, 0, 0, DateTimeKind.Utc);
            session.Tower.UtcNowSource = () => now;

            BoostCombatPower(session);
            Assert.That(session.ChallengeTower().Value.Victory, Is.True);

            session.Tower.Sweep();
            session.Tower.Sweep();
            session.Tower.Sweep();
            Assert.That(session.Tower.Sweep().IsZero, Is.True, "当日第 4 次被拒");

            now = now.AddDays(1);
            Assert.That(session.Tower.SweepsLeftToday, Is.EqualTo(3), "跨 UTC 日自动重置");
            Assert.That(session.Tower.Sweep().ToDouble(), Is.GreaterThan(0), "新的一天可以再扫");
        }

        [Test]
        public void TowerSweep_UnclearedFloor_CannotSweep()
        {
            var session = NewSession();
            Assert.That(session.Tower.CanSweep, Is.False, "没通关过不能扫荡");
            Assert.That(session.Tower.Sweep().IsZero, Is.True);
        }
    }
}
