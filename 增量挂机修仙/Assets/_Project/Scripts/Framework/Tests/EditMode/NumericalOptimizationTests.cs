using System;
using Game.Battle;
using Game.Core;
using Game.Data;
using Game.Framework.Numbers;
using Game.Framework.Stats;
using NUnit.Framework;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 数值优化 v1.2：功法/洞府三线、第 10 下暴击、秘境 7 阶、法宝掉落。
    /// </summary>
    public class NumericalOptimizationTests
    {
        static GameSession NewSession() => GameSession.Create(TestConfigs.Load());

        static void BoostCombat(GameSession session)
            => session.Stats.All.GetOrCreate(StatIds.CombatPower)
                .AddModifier(StatModifier.FinalMultiply(1e9, "test"));

        static void GiveStone(GameSession session, double amount)
            => session.Currencies.Add(CurrencyIds.SpiritStone, new BigNumber(amount));

        // ---------------- 功法三线 ----------------

        [Test]
        public void Skills_ThreeTypes_TargetSeparateStats()
        {
            var session = NewSession();
            GiveStone(session, 1000);

            Assert.That(Acquire(session, "skill_tuna_auto"), Is.True);
            Assert.That(session.Upgrades.TryUpgrade("skill_tuna_auto"), Is.True);
            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(3.0).Within(1e-6),
                "自动产出线：修为秒产 每级 +2（个数平加，未成套）");
            Assert.That(session.Stats.CultivationPerTap, Is.EqualTo(0).Within(1e-9), "自动线不能加点击");

            Assert.That(Acquire(session, "skill_tuna_tap"), Is.True);
            Assert.That(session.Upgrades.TryUpgrade("skill_tuna_tap"), Is.True);
            Assert.That(session.Stats.CultivationPerTap, Is.EqualTo(1.2).Within(1e-9),
                "点击线：单次打坐 +1.2 修为（= 自动 2 × 0.6，未成套）");

            Assert.That(Acquire(session, "skill_tuna_crit"), Is.True);
            Assert.That(session.Upgrades.TryUpgrade("skill_tuna_crit"), Is.True);
            // 三槽此时都是 tuna 套 → 凡品套装暴击 +2%：0.01 × 1.02 = 0.0102
            Assert.That(session.Stats.CultivationCritChance, Is.EqualTo(0.0102).Within(1e-9),
                "暴击线：暴击概率 +1%/级，三件成套后套内暴击 +2%");
            Assert.That(session.Stats.CultivationCritMultiplier, Is.EqualTo(0).Within(1e-9),
                "概率功法不动暴击倍率（倍率由其他系统成长）");
        }

        static bool Acquire(GameSession session, string skillId)
            => session.Configs.Skills.TryGet(skillId, out var row) && session.SkillLoadout.TryAcquire(row);

        // ---------------- 洞府三线 ----------------

        [Test]
        public void Buildings_ThreeTypes_TargetSeparateStats()
        {
            var session = NewSession();
            GiveStone(session, 1000);

            Assert.That(session.Upgrades.TryUpgrade("building_juling"), Is.True);
            Assert.That(session.Stats.SpiritStonePerSec.ToDouble(), Is.EqualTo(2.5).Within(1e-9),
                "自动产出线：灵石秒产 每级 +2（个数平加）");

            Assert.That(session.Upgrades.TryUpgrade("building_kuangmai"), Is.True);
            Assert.That(session.Stats.SpiritStonePerTap, Is.EqualTo(2.0).Within(1e-9),
                "点击线：单次挖矿 +2 灵石");

            Assert.That(session.Upgrades.TryUpgrade("building_lingmai"), Is.True);
            Assert.That(session.Stats.SpiritStoneCritChance, Is.EqualTo(0.01).Within(1e-9),
                "暴击线：挖矿暴击概率 +1%/级");
        }

        // ---------------- 点击 / 暴击 ----------------

        [Test]
        public void Tap_NoCritWithoutChance_EveryTapIndependent()
        {
            var session = NewSession();

            // 2026-12-06 改版：移除每 10 次保底，无暴击概率时永不暴击。
            for (int i = 0; i < 20; i++)
            {
                BigNumber gain = session.TapCultivate();
                Assert.That(gain.ToDouble(), Is.EqualTo(1.0).Within(1e-6), "无概率时点击 = 基础 1 修为");
                Assert.That(session.LastTapCritical, Is.False, $"第 {i + 1} 下不暴击");
            }
        }

        [Test]
        public void Tap_CritMultiplier_AddsToBaseTwo()
        {
            var session = NewSession();
            GiveStone(session, 1000);
            Acquire(session, "skill_tuna_crit"); // 获得本体（0 级无效果）
            session.Upgrades.TryUpgrade("skill_tuna_crit"); // +1% 暴击概率，倍率保持基础 ×2

            session.RandomSource = () => 0.0; // 必定暴击
            BigNumber gain = session.TapCultivate();

            Assert.That(session.LastTapCritical, Is.True, "每次点击按概率独立判定，命中即暴击");
            Assert.That(gain.ToDouble(), Is.EqualTo(2.0).Within(1e-6), "基础暴击 = 1 × 2 = 2");
        }

        [Test]
        public void TapMine_AddsFlatStone_AndCrits()
        {
            var session = NewSession();
            GiveStone(session, 1000);
            session.Upgrades.TryUpgrade("building_kuangmai"); // 点击灵石 +2

            double before = session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble();
            session.TapMine();
            double normal = session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble() - before;
            Assert.That(normal, Is.EqualTo(3.0).Within(1e-6), "挖矿 = 秒产 + 点击加值 = 2.5，四舍五入取整发放 3");
            Assert.That(session.LastTapStoneCritical, Is.False);

            // 灵石暴击按独立的 SpiritStoneCritChance 判定，与修为暴击概率无关
            session.Stats.All.GetOrCreate(StatIds.SpiritStoneCritChance)
                .AddModifier(StatModifier.Add(1.0, "test:stone_crit")); // 100% 灵石暴击
            session.RandomSource = () => 0.0; // 必定暴击
            before = session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble();
            session.TapMine();
            double crit = session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble() - before;
            Assert.That(session.LastTapStoneCritical, Is.True);
            Assert.That(session.LastTapCritical, Is.False, "纯挖矿路径不触发修为暴击状态");
            Assert.That(crit, Is.EqualTo((0.5 + 2.0) * 2.0).Within(1e-6));
        }

        [Test]
        public void TapCultivate_CultAndStoneCrit_RollIndependently()
        {
            var session = NewSession();
            session.Stats.All.GetOrCreate(StatIds.CultivationCritChance)
                .AddModifier(StatModifier.Add(1.0, "test:cult_crit")); // 仅修为 100%
            session.RandomSource = () => 0.0;

            session.TapCultivate();
            Assert.That(session.LastTapCritical, Is.True, "修为暴击命中");
            Assert.That(session.LastTapStoneCritical, Is.False, "灵石概率为 0，不随修为暴击");

            var stoneSession = NewSession();
            stoneSession.Stats.All.GetOrCreate(StatIds.SpiritStoneCritChance)
                .AddModifier(StatModifier.Add(1.0, "test:stone_crit")); // 仅灵石 100%
            stoneSession.RandomSource = () => 0.0;

            stoneSession.TapCultivate();
            Assert.That(stoneSession.LastTapCritical, Is.False, "修为概率为 0，不随灵石暴击");
            Assert.That(stoneSession.LastTapStoneCritical, Is.True, "灵石暴击命中");
        }

        [Test]
        public void TapAndMine_BothRollIndependently()
        {
            var session = NewSession();

            // 无暴击概率时，打坐与挖矿各自独立判定，都不暴击（修为/灵石也不再共享一次掷骰）
            for (int i = 0; i < 5; i++)
            {
                session.TapCultivate();
                Assert.That(session.LastTapCritical, Is.False);
                Assert.That(session.LastTapStoneCritical, Is.False);
            }
            for (int i = 0; i < 5; i++)
            {
                session.TapMine();
                Assert.That(session.LastTapCritical, Is.False);
                Assert.That(session.LastTapStoneCritical, Is.False);
            }
        }

        // ---------------- 秘境 7 阶 ----------------

        [Test]
        public void Secret_SevenFloors_UnlockByRealm()
        {
            var session = NewSession();

            var all = session.Secrets.GetAllBosses();
            Assert.That(all.Count, Is.EqualTo(7), "秘境共 7 阶");
            Assert.That(session.Secrets.IsUnlocked(all[0]), Is.True, "炼气可挑战第一阶");
            Assert.That(session.Secrets.GetAvailableBosses().Count, Is.EqualTo(1));

            session.Realms.SetRealm("realm_03");
            Assert.That(session.Secrets.GetAvailableBosses().Count, Is.EqualTo(3), "结丹开放到第三阶");

            session.Realms.SetRealm("realm_07");
            Assert.That(session.Secrets.GetAvailableBosses().Count, Is.EqualTo(7), "合体开放全部 7 阶");
        }

        // ---------------- 法宝掉落 ----------------

        static BossRow SecretBoss(GameSession session, string bossId)
            => session.Configs.Bosses.Get(bossId);

        static void KillSecret(GameSession session, BossRow boss)
        {
            session.Secrets.ResetForAscension(System.DateTime.UtcNow.Ticks); // 回满各阶次数再打
            BoostCombat(session);
            BattleOutcome? outcome = session.ChallengeSecret(boss);
            Assert.That(outcome, Is.Not.Null, "应能挑战");
            Assert.That(outcome.Value.Victory, Is.True, "测试里战力足够，必须打赢");
        }

        /// <summary>固定序列随机源：按调用顺序返回给定值，耗尽后返回 0.0（词条生成等后续消耗）。</summary>
        static void PinRolls(GameSession session, params double[] rolls)
        {
            int index = 0;
            session.RandomSource = () => index < rolls.Length ? rolls[index++] : 0.0;
        }

        [Test]
        public void SecretLoot_Herb40_Skill25_Artifact25_Nothing10()
        {
            var session = NewSession();
            BossRow boss = SecretBoss(session, "boss_secret_01");

            PinRolls(session, 0.10);
            KillSecret(session, boss);
            Assert.That(session.LastHerbDrop.HasDrop, Is.True, "0~40% = 草药");

            PinRolls(session, 0.50);
            KillSecret(session, boss);
            Assert.That(session.LastSkillDrop, Is.Not.Null, "40~65% = 功法");

            PinRolls(session, 0.70);
            KillSecret(session, boss);
            Assert.That(session.LastArtifactDrop, Is.Not.Null, "65~90% = 法宝");

            PinRolls(session, 0.95);
            KillSecret(session, boss);
            Assert.That(session.LastHerbDrop.HasDrop, Is.False);
            Assert.That(session.LastSkillDrop, Is.Null);
            Assert.That(session.LastArtifactDrop, Is.Null, "90~100% = 只掉灵石");
        }

        [Test]
        public void SecretTier_FollowsBossRealmTable()
        {
            var session = NewSession();
            // boss_secret_03 = 结丹（60/30/8/2）：95% 落在珍品行
            PinRolls(session, 0.7, 0.95, 0.0);
            KillSecret(session, SecretBoss(session, "boss_secret_03"));

            Assert.That(session.LastArtifactDrop, Is.Not.Null);
            Assert.That(session.LastArtifactDrop.qualityTier, Is.EqualTo(3), "结丹行 95% = 珍品");
        }

        [Test]
        public void CollectingDroppedArtifact_MarksSeenAndStopsDropping()
        {
            var session = NewSession();
            BossRow boss = SecretBoss(session, "boss_secret_03");
            double before = session.Stats.CombatPower.ToDouble();

            PinRolls(session, 0.7, 0.0, 0.0); // 法宝 70% → 凡品 → 池内第一件
            KillSecret(session, boss);

            Assert.That(session.IsArtifactCollected("artifact_1_cult_auto"), Is.True);

            // 收集型战力%注入已废弃（T1）：收集后战力不变，属性注入由 T4 按上阵法宝实现
            Assert.That(session.Stats.CombatPower.ToDouble(), Is.EqualTo(before).Within(1e-6),
                "未上阵法宝不改变战力（T4 语义）");

            // T6 语义：重复件照常掉落，留库存作融合素材（不再"已收集即停掉"）
            PinRolls(session, 0.7, 0.0, 0.0);
            KillSecret(session, boss);
            Assert.That(session.LastArtifactDrop, Is.Not.Null, "重复件照常掉落作融合素材（T6）");
            Assert.That(session.Save.meta.artifactInstances, Has.Count.EqualTo(2), "两件实例都在库存");
        }

        [Test]
        public void Codex_DroppedArtifact_DiscoveredOnPickup()
        {
            var session = NewSession();
            BossRow boss = SecretBoss(session, "boss_secret_04");

            PinRolls(session, 0.7, 0.6, 0.0); // 法宝 70% → 元婴行 60% = 上品
            KillSecret(session, boss);

            Assert.That(session.LastArtifactDrop, Is.Not.Null);
            Assert.That(session.LastArtifactDrop.qualityTier, Is.EqualTo(2));
            Assert.That(session.Codex.IsArtifactDiscovered(session.LastArtifactDrop.id), Is.True);
        }

        [Test]
        public void OldSave_WithoutTapCounterOrDropProgress_DoesNotCrash()
        {
            var save = new GameSaveData();
            save.run.tapCounter = 0;
            save.meta.artifactDropProgress = null;

            var session = GameSession.Create(TestConfigs.Load(), save);

            BigNumber gain = session.TapCultivate();
            Assert.That(gain.IsZero, Is.False);
        }
    }
}
