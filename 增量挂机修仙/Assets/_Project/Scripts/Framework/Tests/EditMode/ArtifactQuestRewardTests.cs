using Game.Core;
using Game.Data;
using NUnit.Framework;
using UnityEditor;

namespace Game.Framework.Tests
{
    /// <summary>任务奖励发法宝实例（T8）：Claim 走 ArtifactRewardHandler，发放带词条实例并点亮图鉴。</summary>
    public class ArtifactQuestRewardTests
    {
        static GameConfigs LoadConfigs()
        {
            var manifest = AssetDatabase.LoadAssetAtPath<ConfigManifest>("Assets/_Project/Data/Json/ConfigManifest.asset");
            Assert.That(manifest, Is.Not.Null);
            return GameConfigs.Load(manifest);
        }

        [Test]
        public void Quest_ArtifactReward_GrantsInstance_WithAffixes()
        {
            var save = new GameSaveData();
            save.EnsureArtifactSlots();
            var session = GameSession.Create(LoadConfigs(), save);

            for (int i = 0; i < 25; i++) session.Quests.Advance(QuestMetrics.Secret);
            QuestRow row = session.Configs.Quests.Get("quest_ach_secret25");
            Assert.That(row, Is.Not.Null, "Quest.csv 应含法宝奖励任务");
            Assert.That(session.Quests.CanClaim(row), Is.True);

            Assert.That(session.Quests.Claim("quest_ach_secret25"), Is.True);

            Assert.That(session.Save.meta.artifactInstances, Has.Count.EqualTo(1));
            Assert.That(session.Save.meta.artifactInstances[0].id, Is.EqualTo("artifact_3_power"));
            Assert.That(session.Save.meta.artifactInstances[0].affixes, Is.Not.Empty, "奖励实例带随机词条");
            Assert.That(session.Save.meta.seenArtifacts, Does.Contain("artifact_3_power"), "图鉴点亮");

            Assert.That(session.Quests.Claim("quest_ach_secret25"), Is.False, "不可重复领取");
        }

        [Test]
        public void Quest_CurrencyReward_Unchanged()
        {
            var save = new GameSaveData();
            save.EnsureArtifactSlots();
            var session = GameSession.Create(LoadConfigs(), save);

            session.Quests.RefreshDaily("2026-12-04"); // 先对齐日期，再累计当日进度
            for (int i = 0; i < 200; i++) session.Quests.Advance(QuestMetrics.Tap);

            double stonesBefore = session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble();
            Assert.That(session.Quests.Claim("quest_daily_tap"), Is.True);
            // 每日任务奖励是动态定价（rewardTimeSeconds=300 → 灵石秒产 × 300）
            double expected = session.Stats.SpiritStonePerSec.ToDouble() * 300;
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(),
                Is.EqualTo(stonesBefore + expected).Within(expected * 1e-6), "货币奖励路径不受影响");
        }
    }
}
