using Game.Battle;
using Game.Core;
using Game.Data;
using NUnit.Framework;
using UnityEditor;

namespace Game.Framework.Tests
{
    /// <summary>秘境掉落（T6，设计 §5）：品级池映射、掉落产实例+词条、重复件照掉、垫刀进度。</summary>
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

        static void KillSecretForced(GameSession session, BossRow boss)
        {
            session.Save.run.secretAttemptsUsed = 0;
            BattleOutcome? outcome = session.ChallengeSecret(boss, SecretDoor.Safe);
            Assert.That(outcome, Is.Not.Null);
            Assert.That(outcome.Value.Victory, Is.True, "稳妥门必胜（测试只关心掉落）");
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
        public void Drop_CreatesInstance_WithAffixes_AndMarksSeen()
        {
            var session = NewSession();
            session.RandomSource = () => 0.0; // 必掉
            KillSecretForced(session, SecretBoss(session, "boss_secret_05")); // 珍品池

            Assert.That(session.Save.meta.artifactInstances, Has.Count.EqualTo(1));
            ArtifactInstanceSave inst = session.Save.meta.artifactInstances[0];
            Assert.That(inst.id, Does.StartWith("artifact_3_"), "珍品池内随机一件");
            Assert.That(inst.affixes.Count, Is.InRange(1, 2), "珍品词条 1~2 条");
            Assert.That(session.Save.meta.seenArtifacts, Does.Contain(inst.id), "掉落点亮图鉴");
            Assert.That(session.IsArtifactCollected(inst.id), Is.True);
        }

        [Test]
        public void Drop_DuplicatesKeepDropping_AsFusionMaterial()
        {
            var session = NewSession();
            session.RandomSource = () => 0.0;
            BossRow boss = SecretBoss(session, "boss_secret_01");

            KillSecretForced(session, boss);
            KillSecretForced(session, boss);

            Assert.That(session.Save.meta.artifactInstances, Has.Count.EqualTo(2), "重复件照常掉落作融合素材");
        }

        [Test]
        public void Drop_Miss_IncreasesPity()
        {
            var session = NewSession();
            session.RandomSource = () => 0.99; // 必不掉
            BossRow boss = SecretBoss(session, "boss_secret_01");

            KillSecretForced(session, boss);

            Assert.That(session.GetArtifactDropKills("boss_secret_01"), Is.EqualTo(1), "垫刀进度 +1");
            Assert.That(session.Save.meta.artifactInstances, Is.Empty);
        }
    }
}
