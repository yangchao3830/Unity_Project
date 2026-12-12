using System;
using System.Collections.Generic;
using Game.Core;
using Game.Data;
using Game.Framework.Numbers;
using Game.Framework.Stats;
using NUnit.Framework;
using UnityEditor;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 丹药 / 坊市 / 秘境 / 镇妖塔 的经济系统测试。
    /// 重点守住：花费必须真实扣除、次数与层数要落地、丹药到期加成必须消失。
    /// </summary>
    public class EconomySystemsTests
    {
        static GameConfigs LoadConfigs()
        {
            var manifest = AssetDatabase.LoadAssetAtPath<ConfigManifest>("Assets/_Project/Data/Json/ConfigManifest.asset");
            Assert.That(manifest, Is.Not.Null);
            return GameConfigs.Load(manifest);
        }

        static GameSession NewSession() => GameSession.Create(LoadConfigs());

        static void GrantStone(GameSession session, double amount)
            => session.Currencies.Add(CurrencyIds.SpiritStone, new BigNumber(amount));

        // ---------------- 丹药 ----------------

        [Test]
        public void Pill_Craft_SpendsStoneAndAddsToBag()
        {
            var session = NewSession();
            GrantStone(session, 1000);
            session.Inventory.TryAdd("herb_juqi", 2);

            Assert.That(session.Pills.Craft("pill_juqi"), Is.True);

            Assert.That(session.Pills.Count("pill_juqi"), Is.EqualTo(1));
            // 2026-12-06 起全部丹药固定价：聚气丹 80
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(), Is.EqualTo(920).Within(1e-6));
        }

        [Test]
        public void Pill_Craft_FailsWithoutStone()
        {
            var session = NewSession();
            session.Inventory.TryAdd("herb_juqi", 2);
            Assert.That(session.Pills.Craft("pill_juqi"), Is.False);
            Assert.That(session.Pills.Count("pill_juqi"), Is.EqualTo(0));
        }

        [Test]
        public void Pill_Use_AppliesBuffToStats()
        {
            var session = NewSession();
            GrantStone(session, 1000);
            session.Inventory.TryAdd("herb_juqi", 2);
            session.Pills.Craft("pill_juqi");

            double before = session.Stats.CultivationPerSec.ToDouble();
            Assert.That(session.UsePill("pill_juqi"), Is.True);

            // 聚气丹：修为产出 +10%（2026-12-01 数值梯度重调）
            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(before * 1.1).Within(1e-6));
            Assert.That(session.Pills.Count("pill_juqi"), Is.EqualTo(0), "服用后背包应减少");
        }

        [Test]
        public void Pill_BuffExpiresAndStatReturns()
        {
            var session = NewSession();
            GrantStone(session, 1000);
            session.Inventory.TryAdd("herb_juqi", 2);
            session.Pills.Craft("pill_juqi");

            double before = session.Stats.CultivationPerSec.ToDouble();
            session.UsePill("pill_juqi");
            session.Tick(1801); // 超过 30 分钟

            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(before).Within(1e-6));
        }

        [Test]
        public void Pill_SameStatBuffs_ReplaceNotStack()
        {
            var session = NewSession();
            session.Inventory.TryAdd("pill_juqi", 1);
            session.Inventory.TryAdd("pill_hundun", 1);

            double before = session.Stats.CultivationPerSec.ToDouble();
            session.UsePill("pill_juqi");
            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(before * 1.1).Within(1e-6));

            // 同属性（修为产出）丹药互相顶替：混沌丹 +30% 覆盖聚气丹 +10%，不叠成 +40%
            session.UsePill("pill_hundun");
            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(before * 1.3).Within(1e-6));
            // 混沌丹四槽同时生效（修为/灵石/点击灵石/点击修为），修为槽是覆盖不是新增
            Assert.That(session.Buffs.Active, Has.Count.EqualTo(4), "四个属性槽，同属性用覆盖");
        }

        [Test]
        public void ApplyOffline_ExcludesPillBuffs()
        {
            var session = NewSession();
            GrantStone(session, 1000);
            session.Inventory.TryAdd("herb_juqi", 2);
            session.Pills.Craft("pill_juqi");
            session.UsePill("pill_juqi"); // 聚气丹 +10% 生效中

            long now = 1_800_000_000;
            var result = session.ApplyOffline(now - 3600, now);

            // 离线结算不吃丹药加成：按无 buff 的基础秒产（炼气 1/秒）× 离线效率 50% 结算
            Assert.That(result.Gain.ToDouble(), Is.EqualTo(1_800).Within(1e-3));
            Assert.That(session.Buffs.Active, Has.Count.EqualTo(1), "结算后在线 buff 状态应恢复");
        }

        // ---------------- 坊市 ----------------

        [Test]
        public void Shop_BuyAndSell()
        {
            var session = NewSession();
            GrantStone(session, 1000);

            Assert.That(session.Shop.Buy("shop_juqi"), Is.True);
            Assert.That(session.Inventory.Get("pill_juqi"), Is.EqualTo(1));
            // 应急价 = 炼制价 ×4（批次④-N5）：80 × 4 = 320
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(), Is.EqualTo(680).Within(1e-6));

            Assert.That(session.Shop.Sell("pill_juqi", 1), Is.True);
            // 卖出回收 30% 按炼制价计（不随商店涨价）：80 * 0.3 = 24
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(), Is.EqualTo(704).Within(1e-6));
            Assert.That(session.Inventory.Get("pill_juqi"), Is.EqualTo(0));
        }

        // ---------------- 秘境 ----------------

        [Test]
        public void Secret_AttemptsRecoverEveryMinute()
        {
            var session = NewSession();
            long baseTicks = System.DateTime.UtcNow.Ticks;
            session.Secrets.RefreshAttempts(baseTicks);

            var bosses = session.Secrets.GetAvailableBosses();
            Assert.That(bosses.Count, Is.GreaterThan(0), "炼气期就应有可挑战的秘境（7 阶第一阶）");
            BossRow boss = bosses[0];
            Assert.That(session.Secrets.AttemptsLeft(boss), Is.EqualTo(session.Secrets.MaxAttempts));

            for (int i = 0; i < session.Secrets.MaxAttempts; i++)
            {
                Assert.That(session.ChallengeSecret(boss), Is.Not.Null, $"第 {i + 1} 次应能挑战");
            }

            Assert.That(session.Secrets.AttemptsLeft(boss), Is.Zero);
            Assert.That(session.ChallengeSecret(boss), Is.Null, "这一阶次数用完后不能再挑战");

            // 1 分钟恢复 1 次：31 分钟远超 3 次恢复所需，应直接回满
            session.Secrets.RefreshAttempts(baseTicks + System.TimeSpan.FromMinutes(31).Ticks);
            Assert.That(session.Secrets.AttemptsLeft(boss), Is.EqualTo(session.Secrets.MaxAttempts));
        }

        [Test]
        public void Secret_RecoveryDoesNotExceedCap()
        {
            var session = NewSession();
            session.Secrets.RefreshAttempts(System.DateTime.UtcNow.Ticks);
            BossRow boss = session.Secrets.GetAllBosses()[0];

            // 攒 10 小时，也只回满到上限
            session.Secrets.RefreshAttempts(System.DateTime.UtcNow.Ticks + System.TimeSpan.FromHours(10).Ticks);

            Assert.That(session.Secrets.AttemptsLeft(boss), Is.EqualTo(session.Secrets.MaxAttempts));
        }

        [Test]
        public void Secret_CanChallenge_OnlyDependsOnAttempts()
        {
            var session = NewSession();
            session.Secrets.RefreshAttempts(System.DateTime.UtcNow.Ticks);

            var bosses = session.Secrets.GetAvailableBosses();
            Assert.That(bosses.Count, Is.GreaterThan(0), "炼气期就应有可挑战的秘境（7 阶第一阶）");
            BossRow boss = bosses[0];

            // 同一只怪连续挑战：没有单怪独立冷却，只要有次数就能继续打
            for (int i = 0; i < session.Secrets.MaxAttempts; i++)
            {
                Assert.That(session.Secrets.CanChallenge(boss), Is.True, $"第 {i + 1} 次挑战前应可挑战");
                Assert.That(session.ChallengeSecret(boss), Is.Not.Null, $"第 {i + 1} 次应能挑战");
            }

            Assert.That(session.Secrets.CanChallenge(boss), Is.False, "次数用完后不能再挑战");
        }

        [Test]
        public void Secret_AttemptsAreCountedPerTier()
        {
            var session = NewSession();
            session.Realms.SetRealm("realm_07");
            session.Secrets.RefreshAttempts(System.DateTime.UtcNow.Ticks);

            List<BossRow> bosses = session.Secrets.GetAllBosses();
            Assert.That(bosses.Count, Is.EqualTo(7));
            BossRow low = bosses[0];
            BossRow high = bosses[6];

            // 打光第一阶的次数，高阶不应被扣
            for (int i = 0; i < session.Secrets.MaxAttempts; i++)
                Assert.That(session.ChallengeSecret(low), Is.Not.Null);

            Assert.That(session.Secrets.AttemptsLeft(low), Is.Zero);
            Assert.That(session.Secrets.CanChallenge(low), Is.False);
            Assert.That(session.Secrets.AttemptsLeft(high), Is.EqualTo(session.Secrets.MaxAttempts));
            Assert.That(session.Secrets.CanChallenge(high), Is.True, "低阶次数用尽不该占用高阶次数");
            Assert.That(session.ChallengeSecret(high), Is.Not.Null, "高阶仍可挑战");
        }

        [Test]
        public void Secret_LegacyGlobalAttempts_MigrateToEveryTier()
        {
            var save = new GameSaveData();
            save.run.secretAttemptsUsed = 2;
            save.run.secretLastRecoverUtcTicks = System.DateTime.UtcNow.Ticks;

            var session = GameSession.Create(LoadConfigs(), save);

            foreach (BossRow boss in session.Secrets.GetAllBosses())
                Assert.That(session.Secrets.AttemptsLeft(boss), Is.EqualTo(session.Secrets.MaxAttempts - 2),
                    $"{boss.id} 应继承老档已用次数");
            Assert.That(save.run.secretAttemptsUsed, Is.Zero, "迁移后不再写老字段");
        }

        // ---------------- 镇妖塔 ----------------

        [Test]
        public void Tower_ChallengeWinAdvancesFloor()
        {
            var session = NewSession();
            // 把战力拉高，确保第一层能过
            session.Stats.All.GetOrCreate(StatIds.CombatPower).AddModifier(StatModifier.FinalMultiply(1000, "test"));

            var outcome = session.ChallengeTower();

            Assert.That(outcome, Is.Not.Null);
            Assert.That(outcome.Value.Victory, Is.True);
            Assert.That(session.Tower.ClearedFloor, Is.EqualTo(1));
        }

        [Test]
        public void Tower_MilestoneGrantsPermanentBonus()
        {
            var session = NewSession();
            var save = session.Save;
            save.run.towerFloor = 10; // 直接摆到 10 层，验证 2 个里程碑

            var rebuilt = GameSession.Create(LoadConfigs(), save);
            Assert.That(rebuilt.Tower.MilestoneBonusPercent, Is.EqualTo(0.04).Within(1e-9));
        }

        [Test]
        public void Tower_HpFollowsPlayerSnapshot()
        {
            var session = NewSession();
            // 快照口径（批次⑥）：开局前几层没有历史，参考战力 = 当前战力，血量 = 参考 × 1.2
            double hpBefore = session.Tower.BuildBoss(1).hpBase;
            Assert.That(hpBefore, Is.EqualTo(session.Stats.CombatPower.ToDouble() * 1.2).Within(1e-6),
                "开局层血量跟当前战力走");

            session.Stats.All.GetOrCreate(StatIds.CombatPower).AddModifier(StatModifier.FinalMultiply(10, "test"));
            Assert.That(session.Tower.BuildBoss(1).hpBase, Is.EqualTo(hpBefore * 10).Within(1e-6),
                "战力涨塔血量跟涨（塔跟人走，何时解锁都平衡）");
            Assert.That(session.Tower.CanWinCurrentFloor, Is.True, "快照口径下当前层永远可挑战");
        }

        [Test]
        public void Tower_SweepRequiresClearedFloor()
        {
            var session = NewSession();
            Assert.That(session.Tower.CanSweep, Is.False);
            Assert.That(session.SweepTower().IsZero, Is.True);

            session.Stats.All.GetOrCreate(StatIds.CombatPower).AddModifier(StatModifier.FinalMultiply(1000, "test"));
            session.ChallengeTower();

            Assert.That(session.Tower.CanSweep, Is.True);
            Assert.That(session.SweepTower().IsZero, Is.False);
        }
    }
}
