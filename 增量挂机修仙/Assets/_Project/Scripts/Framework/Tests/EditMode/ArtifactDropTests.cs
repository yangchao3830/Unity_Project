using Game.Battle;
using Game.Core;
using Game.Data;
using Game.Framework.Stats;
using NUnit.Framework;
using UnityEditor;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 秘境掉落（2026-12-06 改版）：胜利后一次三选一——草药 40% / 功法 25% / 法宝 25%，其余 10% 只掉灵石；
    /// 功法与法宝的品级按 Boss 阶序查 8 行境界权重表（凡;上;珍;仙），不再使用垫刀。
    /// </summary>
    public class ArtifactDropTests
    {
        static GameConfigs LoadConfigs()
        {
            var manifest = AssetDatabase.LoadAssetAtPath<ConfigManifest>("Assets/_Project/Data/Json/ConfigManifest.asset");
            Assert.That(manifest, Is.Not.Null);
            return GameConfigs.Load(manifest);
        }

        static GameSession NewSession()
        {
            var save = new GameSaveData();
            save.EnsureArtifactSlots();
            return GameSession.Create(LoadConfigs(), save);
        }

        static BossRow SecretBoss(GameSession session, string id) => session.Configs.Bosses.Get(id);

        /// <summary>固定序列随机源：按调用顺序返回给定值，耗尽后返回 0.0（词条生成等后续消耗）。</summary>
        static void PinRolls(GameSession session, params double[] rolls)
        {
            int index = 0;
            session.RandomSource = () => index < rolls.Length ? rolls[index++] : 0.0;
        }

        static void KillSecretForced(GameSession session, BossRow boss)
        {
            session.Secrets.ResetForAscension(System.DateTime.UtcNow.Ticks); // 回满各阶次数再打
            // 秘境已无「必胜门」：用超大战力直接压过任一阶 Boss（合体 2160 万血 / 45 秒限时）
            session.Stats.All.GetOrCreate(StatIds.CombatPower)
                .AddModifier(StatModifier.FinalMultiply(1e6, "test:secret-boost"));
            BattleOutcome? outcome = session.ChallengeSecret(boss);
            Assert.That(outcome, Is.Not.Null);
            Assert.That(outcome.Value.Victory, Is.True, "测试用战力加成保证胜利（只关心掉落）");
        }

        [Test]
        public void DropPool_MapsTierByBoss()
        {
            var session = NewSession();

            var pool01 = session.GetArtifactDropPool("boss_secret_01");
            Assert.That(pool01, Has.Count.EqualTo(4), "凡品池前 4 件绑 boss_secret_01");
            Assert.That(pool01, Has.All.Matches<ArtifactRow>(r => r.qualityTier == 1));

            var pool07 = session.GetArtifactDropPool("boss_secret_07");
            Assert.That(pool07, Has.Count.EqualTo(7), "仙品 7 件全绑 boss_secret_07");
            Assert.That(pool07, Has.All.Matches<ArtifactRow>(r => r.qualityTier == 4));
        }

        [Test]
        public void HerbSlot_DropsHerb_WhenRollBelow40()
        {
            var session = NewSession();
            PinRolls(session, 0.0);
            BossRow boss = SecretBoss(session, "boss_secret_01");

            KillSecretForced(session, boss);

            Assert.That(session.LastHerbDrop.HasDrop, Is.True);
            Assert.That(session.LastHerbDrop.Herb.id, Is.EqualTo(boss.herbDropId));
            Assert.That(session.Inventory.Get(boss.herbDropId), Is.EqualTo(boss.herbDropCount));
            Assert.That(session.LastSkillDrop, Is.Null);
            Assert.That(session.LastArtifactDrop, Is.Null);
        }

        [Test]
        public void SkillSlot_DropsSkill_WhenRollBetween40And65()
        {
            var session = NewSession();
            PinRolls(session, 0.5, 0.0, 0.0); // 种类 50% → 功法；品级 0 → 凡品；选件 0
            KillSecretForced(session, SecretBoss(session, "boss_secret_01"));

            Assert.That(session.LastSkillDrop, Is.Not.Null);
            Assert.That(session.LastSkillDrop.quality, Is.EqualTo(1), "品级 roll 0 = 凡品");
            Assert.That(session.SkillLoadout.GetCopies(session.LastSkillDrop.id), Is.GreaterThanOrEqualTo(1));
            Assert.That(session.SkillLoadout.GetEquippedSlot(session.LastSkillDrop.id), Is.Not.Zero, "首次获得自动上槽");
            Assert.That(session.LastHerbDrop.HasDrop, Is.False);
            Assert.That(session.LastArtifactDrop, Is.Null);
        }

        [Test]
        public void SkillSlot_DuplicateDrop_AddsCopy()
        {
            var session = NewSession();
            BossRow boss = SecretBoss(session, "boss_secret_01");

            PinRolls(session, 0.5, 0.0, 0.0);
            KillSecretForced(session, boss);
            string skillId = session.LastSkillDrop.id;

            PinRolls(session, 0.5, 0.0, 0.0);
            KillSecretForced(session, boss);

            Assert.That(session.LastSkillDrop.id, Is.EqualTo(skillId));
            Assert.That(session.SkillLoadout.GetCopies(skillId), Is.EqualTo(2), "重复掉落只加副本");
        }

        [Test]
        public void ArtifactSlot_DropsArtifact_WhenRollBetween65And90()
        {
            var session = NewSession();
            // 种类 70% → 法宝；boss_secret_05 阶序 5（20/40/33/7），品级 70% → 珍品；选件 0
            PinRolls(session, 0.7, 0.7, 0.0);
            KillSecretForced(session, SecretBoss(session, "boss_secret_05"));

            Assert.That(session.LastArtifactDrop, Is.Not.Null);
            Assert.That(session.LastArtifactDrop.qualityTier, Is.EqualTo(3), "品级 roll 70 = 珍品");
            Assert.That(session.Save.meta.artifactInstances, Has.Count.EqualTo(1));
            ArtifactInstanceSave inst = session.Save.meta.artifactInstances[0];
            Assert.That(inst.id, Does.StartWith("artifact_3_"));
            Assert.That(inst.affixes.Count, Is.InRange(1, 2), "珍品词条 1~2 条");
            Assert.That(session.Save.meta.seenArtifacts, Does.Contain(inst.id), "掉落点亮图鉴");
            Assert.That(session.LastSkillDrop, Is.Null);
        }

        [Test]
        public void ArtifactSlot_DuplicatesKeepDropping_AsFusionMaterial()
        {
            var session = NewSession();
            BossRow boss = SecretBoss(session, "boss_secret_01");

            PinRolls(session, 0.7, 0.0, 0.0);
            KillSecretForced(session, boss);
            PinRolls(session, 0.7, 0.0, 0.0);
            KillSecretForced(session, boss);

            Assert.That(session.Save.meta.artifactInstances, Has.Count.EqualTo(2), "重复件照常掉落作融合素材");
        }

        [Test]
        public void NothingSlot_DropsNoExtraLoot_WhenRollAbove90()
        {
            var session = NewSession();
            PinRolls(session, 0.95);
            KillSecretForced(session, SecretBoss(session, "boss_secret_01"));

            Assert.That(session.LastHerbDrop.HasDrop, Is.False);
            Assert.That(session.LastSkillDrop, Is.Null);
            Assert.That(session.LastArtifactDrop, Is.Null);
            Assert.That(session.Save.meta.artifactInstances, Is.Empty);
        }

        [Test]
        public void ArtifactQuality_FollowsBossRealmTable()
        {
            var lowBoss = NewSession();
            // boss_secret_01 = 炼气（80/19/0.9/0.1）：85% 落在上品行
            PinRolls(lowBoss, 0.7, 0.85, 0.0);
            KillSecretForced(lowBoss, SecretBoss(lowBoss, "boss_secret_01"));
            Assert.That(lowBoss.LastArtifactDrop.qualityTier, Is.EqualTo(2));

            var highBoss = NewSession();
            // boss_secret_07 = 合体（10/40/50/10）：85% 落在珍品行
            PinRolls(highBoss, 0.7, 0.85, 0.0);
            KillSecretForced(highBoss, SecretBoss(highBoss, "boss_secret_07"));
            Assert.That(highBoss.LastArtifactDrop.qualityTier, Is.EqualTo(3));

            var immortal = NewSession();
            // boss_secret_07：99.5% 落在仙品行
            PinRolls(immortal, 0.7, 0.995, 0.0);
            KillSecretForced(immortal, SecretBoss(immortal, "boss_secret_07"));
            Assert.That(immortal.LastArtifactDrop.qualityTier, Is.EqualTo(4));
        }
    }
}
