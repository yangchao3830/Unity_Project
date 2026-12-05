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
            Assert.That(session.Stats.CultivationPerTap, Is.EqualTo(4.0).Within(1e-9),
                "点击线：单次打坐 +4 修为（个数平加，未成套）");

            Assert.That(Acquire(session, "skill_tuna_crit"), Is.True);
            Assert.That(session.Upgrades.TryUpgrade("skill_tuna_crit"), Is.True);
            // 三槽此时都是 tuna 套 → 凡品套装 +10% 生效：0.01 × 1.1 = 0.011
            Assert.That(session.Stats.CultivationCritChance, Is.EqualTo(0.011).Within(1e-9),
                "暴击线：暴击概率 +1%/级，三件成套后套内效果 +10%");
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
            Assert.That(session.Stats.SpiritStoneCritMultiplier, Is.EqualTo(0.1).Within(1e-9),
                "暴击线：挖矿暴击额外倍率 +0.1");
        }

        // ---------------- 点击 / 暴击 ----------------

        [Test]
        public void Tap_EveryTenthTapCrits_AndResetsCounter()
        {
            var session = NewSession();

            for (int i = 1; i <= 9; i++)
            {
                BigNumber gain = session.TapCultivate();
                Assert.That(gain.ToDouble(), Is.EqualTo(1.0).Within(1e-6), $"第 {i} 下不暴击");
                Assert.That(session.LastTapCritical, Is.False);
            }

            BigNumber critGain = session.TapCultivate();
            Assert.That(session.LastTapCritical, Is.True, "第 10 下必暴击");
            Assert.That(critGain.ToDouble(), Is.EqualTo(2.0).Within(1e-6), "基础暴击 = ×2");
            Assert.That(session.Save.run.tapCounter, Is.Zero, "暴击后计数归零");

            // 第 11 下重新从 0 开始，不暴击
            session.TapCultivate();
            Assert.That(session.LastTapCritical, Is.False);
            Assert.That(session.Save.run.tapCounter, Is.EqualTo(1));
        }

        [Test]
        public void Tap_CritMultiplier_AddsToBaseTwo()
        {
            var session = NewSession();
            GiveStone(session, 1000);
            Acquire(session, "skill_tuna_crit"); // 获得本体（0 级无效果）
            session.Upgrades.TryUpgrade("skill_tuna_crit"); // +1% 暴击概率，倍率保持基础 ×2

            session.Save.run.tapCounter = 9;
            BigNumber gain = session.TapCultivate();

            Assert.That(session.LastTapCritical, Is.True, "第 10 下概率或保底必暴击");
            Assert.That(gain.ToDouble(), Is.EqualTo(2.0).Within(1e-6), "暴击倍率 = 2，四舍五入取整发放 2");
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
            Assert.That(session.LastTapCritical, Is.False);

            session.Save.run.tapCounter = 9;
            before = session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble();
            session.TapMine();
            double crit = session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble() - before;
            Assert.That(session.LastTapCritical, Is.True);
            Assert.That(crit, Is.EqualTo((0.5 + 2.0) * 2.0).Within(1e-6));
        }

        [Test]
        public void TapAndMine_ShareCounter()
        {
            var session = NewSession();

            for (int i = 0; i < 5; i++) session.TapCultivate();
            Assert.That(session.Save.run.tapCounter, Is.EqualTo(5));

            // 挖矿 5 次：第 5 次正好是第 10 下 → 暴击
            for (int i = 0; i < 4; i++)
            {
                session.TapMine();
                Assert.That(session.LastTapCritical, Is.False);
            }

            session.TapMine();
            Assert.That(session.LastTapCritical, Is.True, "打坐 5 + 挖矿 5 应触发一次暴击");
            Assert.That(session.Save.run.tapCounter, Is.Zero);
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
            session.Save.run.secretAttemptsUsed = 0;
            BoostCombat(session);
            BattleOutcome? outcome = session.ChallengeSecret(boss);
            Assert.That(outcome, Is.Not.Null, "应能挑战");
            Assert.That(outcome.Value.Victory, Is.True, "测试里战力足够，必须打赢");
        }

        [Test]
        public void DropChance_GrowsTenPercent_AndResetsOnHit()
        {
            var session = NewSession();
            BossRow boss = SecretBoss(session, "boss_secret_03"); // 上品品级池

            session.RandomSource = () => 0.99; // 前几次必不掉
            Assert.That(session.GetArtifactDropChance(boss.id), Is.EqualTo(0.1).Within(1e-9));

            KillSecret(session, boss);
            Assert.That(session.GetArtifactDropKills(boss.id), Is.EqualTo(1));
            Assert.That(session.GetArtifactDropChance(boss.id), Is.EqualTo(0.2).Within(1e-9));

            // 垫到 9 次：概率 100%
            for (int i = 1; i < 9; i++) KillSecret(session, boss);
            Assert.That(session.GetArtifactDropKills(boss.id), Is.EqualTo(9));
            Assert.That(session.GetArtifactDropChance(boss.id), Is.EqualTo(1.0).Within(1e-9));

            // 第 10 次必掉，命中后进度清零（T6：品级池随机一件）
            KillSecret(session, boss);
            Assert.That(session.LastArtifactDrop, Is.Not.Null);
            Assert.That(session.LastArtifactDrop.id, Does.StartWith("artifact_2_"), "掉落上品池内随机一件");
            Assert.That(session.GetArtifactDropPool(boss.id),
                Has.Some.Matches<ArtifactRow>(r => r.id == session.LastArtifactDrop.id), "落在品级池内");
            Assert.That(session.IsArtifactCollected(session.LastArtifactDrop.id), Is.True, "掉落即收录");
            Assert.That(session.GetArtifactDropKills(boss.id), Is.Zero, "命中后概率重置");
            Assert.That(session.GetArtifactDropChance(boss.id), Is.EqualTo(0.1).Within(1e-9));
        }

        [Test]
        public void DropProgress_IsPerBoss()
        {
            var session = NewSession();
            BossRow boss3 = SecretBoss(session, "boss_secret_03");
            BossRow boss4 = SecretBoss(session, "boss_secret_04");

            session.RandomSource = () => 0.99;
            KillSecret(session, boss3);

            Assert.That(session.GetArtifactDropKills(boss3.id), Is.EqualTo(1));
            Assert.That(session.GetArtifactDropKills(boss4.id), Is.Zero, "A 怪垫刀不影响 B 法宝");
        }

        [Test]
        public void CollectingDroppedArtifact_MarksSeenAndStopsDropping()
        {
            var session = NewSession();
            BossRow boss = SecretBoss(session, "boss_secret_03");
            double before = session.Stats.CombatPower.ToDouble();

            session.RandomSource = () => 0.0; // 必定命中
            KillSecret(session, boss);

            Assert.That(session.IsArtifactCollected("artifact_2_cult_auto"), Is.True);

            // 收集型战力%注入已废弃（T1）：收集后战力不变，属性注入由 T4 按上阵法宝实现
            Assert.That(session.Stats.CombatPower.ToDouble(), Is.EqualTo(before).Within(1e-6),
                "未上阵法宝不改变战力（T4 语义）");

            // T6 语义：重复件照常掉落，留库存作融合素材（不再"已收集即停掉"）
            session.RandomSource = () => 0.0;
            KillSecret(session, boss);
            Assert.That(session.LastArtifactDrop, Is.Not.Null, "重复件照常掉落作融合素材（T6）");
            Assert.That(session.Save.meta.artifactInstances, Has.Count.EqualTo(2), "两件实例都在库存");
        }

        [Test]
        public void Codex_DroppedArtifact_DiscoveredOnPickup()
        {
            var session = NewSession();
            BossRow boss = SecretBoss(session, "boss_secret_04");

            session.RandomSource = () => 0.0;
            KillSecret(session, boss);

            Assert.That(session.Codex.IsArtifactDiscovered("artifact_2_stone_tap"), Is.True);
        }

        [Test]
        public void OldSave_WithoutTapCounterOrDropProgress_DoesNotCrash()
        {
            var save = new GameSaveData();
            save.run.tapCounter = 0;
            save.meta.artifactDropProgress = null;

            var session = GameSession.Create(TestConfigs.Load(), save);

            Assert.That(session.GetArtifactDropKills("boss_secret_03"), Is.Zero);
            BigNumber gain = session.TapCultivate();
            Assert.That(gain.IsZero, Is.False);
            Assert.That(session.Save.run.tapCounter, Is.EqualTo(1));
        }
    }
}
