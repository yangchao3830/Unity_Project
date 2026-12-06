using System;
using Game.Battle;
using Game.Core;
using Game.Data;
using Game.Framework.Stats;
using NUnit.Framework;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 批次③（08 清单 §7.4）：秘境固定奖励 + 塔扫荡每日限次。
    /// </summary>
    public class Batch3Tests
    {
        static GameSession NewSession() => GameSession.Create(TestConfigs.Load(), new GameSaveData());

        static void BoostCombatPower(GameSession session)
            => session.Stats.All.GetOrCreate(StatIds.CombatPower)
                .AddModifier(StatModifier.FinalMultiply(1000, "test:boost"));

        // ---------------- 秘境固定奖励（2026-12-06 改版：去掉动态定价） ----------------

        [Test]
        public void SecretReward_IsFixedPerRealmCurve()
        {
            var session = NewSession();

            // 固定奖励 = 境界基础秒产 × 100：100 / 400 / 1400 / 5000 / 17000 / 55000 / 170000
            double[] expected = { 100, 400, 1400, 5000, 17000, 55000, 170000 };
            for (int i = 0; i < expected.Length; i++)
            {
                BossRow boss = session.Configs.Bosses.Get("boss_secret_0" + (i + 1));
                Assert.That(boss.rewardTimeSeconds, Is.Zero, $"{boss.id} 应为固定奖励");
                Assert.That(session.Secrets.GetReward(boss).ToDouble(), Is.EqualTo(expected[i]).Within(1e-6),
                    $"{boss.id} 奖励应贴合境界曲线");
            }
        }

        [Test]
        public void SecretReward_DoesNotScaleWithStoneRate()
        {
            var session = NewSession();
            BossRow boss = session.Configs.Bosses.Get("boss_secret_01");
            double before = session.Secrets.GetReward(boss).ToDouble();

            session.Stats.All.GetOrCreate(StatIds.SpiritStonePerSec)
                .AddModifier(StatModifier.Multiply(10, "test:rate"));

            Assert.That(session.Secrets.GetReward(boss).ToDouble(), Is.EqualTo(before).Within(1e-6),
                "固定奖励不随灵石秒产变化");
        }

        [Test]
        public void SecretVictory_PaysFixedReward()
        {
            var session = NewSession();
            BoostCombatPower(session);
            BossRow boss = session.Configs.Bosses.Get("boss_secret_01");

            BattleOutcome? outcome = session.ChallengeSecret(boss);
            Assert.That(outcome, Is.Not.Null);
            Assert.That(outcome.Value.Victory, Is.True);

            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(),
                Is.EqualTo(boss.rewardCount).Within(1e-6), "胜利发放固定奖励");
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
