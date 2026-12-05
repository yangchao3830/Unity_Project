using Game.Battle;
using Game.Core;
using Game.Data;
using Game.Framework.Numbers;
using Game.Framework.Stats;
using NUnit.Framework;
using UnityEditor;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 战斗结算与突破流程测试。
    /// 战斗是纯计算，所以「跳过战斗」「扫荡」「服务端校验」全都复用这里的结果。
    /// </summary>
    public class BattleSystemTests
    {
        static BossRow MakeBoss(double hp, int limitSeconds = 60)
            => new BossRow { id = "test_boss", name = "测试劫", hpBase = hp, hpGrowth = 1, timeLimitSeconds = limitSeconds };

        [Test]
        public void Resolve_WinsWhenKillTimeWithinLimit()
        {
            // 1000 血 / 100 DPS = 10 秒，限时 60 秒 → 胜
            BattleOutcome outcome = BattleSystem.Resolve(new BigNumber(100), MakeBoss(1000));

            Assert.That(outcome.Victory, Is.True);
            Assert.That(outcome.TimeToKill, Is.EqualTo(10).Within(1e-6));
        }

        [Test]
        public void Resolve_LosesWhenTooSlow()
        {
            // 1000 血 / 1 DPS = 1000 秒，限时 60 秒 → 败
            BattleOutcome outcome = BattleSystem.Resolve(new BigNumber(1), MakeBoss(1000));

            Assert.That(outcome.Victory, Is.False);
            Assert.That(outcome.TimeToKill, Is.EqualTo(1000).Within(1e-3));
        }

        [Test]
        public void Resolve_ExactlyAtLimit_Wins()
        {
            // 边界：正好等于限时算胜利
            BattleOutcome outcome = BattleSystem.Resolve(new BigNumber(10), MakeBoss(600, limitSeconds: 60));

            Assert.That(outcome.Victory, Is.True);
        }

        [Test]
        public void Resolve_ZeroDps_IsInfiniteTime()
        {
            BattleOutcome outcome = BattleSystem.Resolve(BigNumber.Zero, MakeBoss(1000));

            Assert.That(outcome.Victory, Is.False);
            Assert.That(double.IsInfinity(outcome.TimeToKill), Is.True);
        }

        [Test]
        public void Resolve_LargeNumbers_DoNotOverflow()
        {
            // 1e50 血 / 1e45 DPS = 1e5 秒，不能被 double 溢出掉
            BattleOutcome outcome = BattleSystem.Resolve(new BigNumber(1.0, 45), MakeBoss(1e50, limitSeconds: 100000));

            Assert.That(outcome.Victory, Is.True);
            Assert.That(outcome.TimeToKill, Is.EqualTo(1e5).Within(1e-3));
        }

        // ---------------- 突破流程 ----------------

        static GameSession NewSession()
        {
            var manifest = AssetDatabase.LoadAssetAtPath<ConfigManifest>("Assets/_Project/Data/Json/ConfigManifest.asset");
            Assert.That(manifest, Is.Not.Null);
            return GameSession.Create(GameConfigs.Load(manifest));
        }

        /// <summary>把会话推进到「本境界满层 + 修为够」，满足渡劫前置条件。</summary>
        static GameSession ReadyForTribulation(double cultivation)
        {
            var session = NewSession();
            session.Realms.SetSubLevel(session.Realms.SubLevelCount);
            session.Currencies.Set(CurrencyIds.Cultivation, cultivation);
            return session;
        }

        [Test]
        public void Breakthrough_RequiresSubLevelMax_AndCultivationThreshold()
        {
            var session = NewSession();
            // 用当前配置的大境界门槛，避免调数值后测试跟着挂
            session.Currencies.Set(CurrencyIds.Cultivation, session.Realms.GetBreakthroughRequirement());

            Assert.That(session.CanChallengeBreakthrough, Is.False, "没满层不能渡劫（先做小境界突破）");

            session.Realms.SetSubLevel(session.Realms.SubLevelCount);
            Assert.That(session.CanChallengeBreakthrough, Is.True);
        }

        [Test]
        public void Breakthrough_ThrowsWhenSubLevelNotMax()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.Cultivation, 100);

            Assert.Throws<System.InvalidOperationException>(() => session.StartBreakthroughBattle());
        }

        [Test]
        public void Breakthrough_Victory_AdvancesRealmAndRewards()
        {
            var session = ReadyForTribulation(100);

            BattleOutcome outcome = session.StartBreakthroughBattle();

            Assert.That(outcome.Victory, Is.True);
            Assert.That(session.Realms.CurrentRealmId, Is.EqualTo("realm_02"));
            Assert.That(session.Realms.SubLevel, Is.EqualTo(1), "新大境界从小境界一层重新开始");
            Assert.That(session.Currencies.Get(CurrencyIds.Cultivation).IsZero, Is.True, "突破后修为清零重新积累");
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(), Is.EqualTo(100).Within(1e-6),
                "应发放 Boss 奖励灵石 100");
        }

        [Test]
        public void Breakthrough_Failure_LosesPartialCultivationButKeepsRealm()
        {
            var session = ReadyForTribulation(1000);

            // 把战力压到极低，强制失败
            session.Stats.All.GetOrCreate(StatIds.CombatPower).AddModifier(StatModifier.Multiply(1e-9, "test"));

            BattleOutcome outcome = session.StartBreakthroughBattle();

            Assert.That(outcome.Victory, Is.False);
            Assert.That(session.Realms.CurrentRealmId, Is.EqualTo("realm_01"), "失败不掉境界");
            Assert.That(session.Realms.SubLevel, Is.EqualTo(session.Realms.SubLevelCount), "失败也不掉层");
            Assert.That(session.Currencies.Get(CurrencyIds.Cultivation).ToDouble(), Is.EqualTo(700).Within(1e-6),
                "失败损失 30% 修为");
        }

        [Test]
        public void Breakthrough_PublishesBattleFinished()
        {
            var session = ReadyForTribulation(100);

            BattleFinished received = default;
            bool got = false;
            session.Events.Subscribe<BattleFinished>(e => { received = e; got = true; });

            session.StartBreakthroughBattle();

            Assert.That(got, Is.True);
            Assert.That(received.Victory, Is.True);
        }
    }
}
