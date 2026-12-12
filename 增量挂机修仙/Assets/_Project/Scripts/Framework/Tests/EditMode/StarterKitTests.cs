using Game.Core;
using Game.Data;
using Game.Framework.Numbers;
using NUnit.Framework;
using UnityEditor;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 开局/飞升起步礼包（2026-12-10）：凡品功法与凡阶法宝各随机一件，功法自动入槽、法宝自动上阵。
    /// 只在真·新档与飞升重置后发放，读档不重复发。
    /// </summary>
    public class StarterKitTests
    {
        static GameConfigs LoadConfigs()
        {
            var manifest = AssetDatabase.LoadAssetAtPath<ConfigManifest>("Assets/_Project/Data/Json/ConfigManifest.asset");
            Assert.That(manifest, Is.Not.Null);
            return GameConfigs.Load(manifest);
        }

        static int OwnedSkillCount(GameSession session)
        {
            int count = 0;
            foreach (CounterEntry entry in session.Save.run.skillCopies)
            {
                if (entry != null && entry.value > 0) count++;
            }
            return count;
        }

        [Test]
        public void GrantStarterKit_GivesOneLowGradeSkillAndArtifact()
        {
            var session = GameSession.Create(LoadConfigs());
            session.GrantStarterKit();

            Assert.That(OwnedSkillCount(session), Is.EqualTo(1), "只送一本功法");
            string skillId = session.Save.run.skillCopies[0].id;
            Assert.That(session.Configs.Skills.TryGet(skillId, out SkillRow skillRow), Is.True);
            Assert.That(skillRow.quality, Is.EqualTo(1), "只送凡品功法");
            Assert.That(session.SkillLoadout.GetEquippedSlot(skillId), Is.GreaterThan(0), "功法自动进空槽");

            var inventory = session.GetArtifactInventory();
            Assert.That(inventory.Count, Is.EqualTo(1), "只送一件法宝");
            Assert.That(session.Configs.Artifacts.TryGet(inventory[0].id, out ArtifactRow artifactRow), Is.True);
            Assert.That(artifactRow.qualityTier, Is.EqualTo(1), "只送凡阶法宝");
            Assert.That(session.GetArtifactEquipSlot(inventory[0].uid), Is.EqualTo(-1), "法宝只入库存、不自动上阵");
            Assert.That(session.IsArtifactCollected(inventory[0].id), Is.True, "发放即收录图鉴");
        }

        [Test]
        public void LoadSave_DoesNotGrantStarterKitAgain()
        {
            var session = GameSession.Create(LoadConfigs());
            session.GrantStarterKit();

            var restored = GameSession.Create(LoadConfigs(), session.ExportSave());

            Assert.That(OwnedSkillCount(restored), Is.EqualTo(1), "读档不重复发功法");
            Assert.That(restored.GetArtifactInventory().Count, Is.EqualTo(1), "读档不重复发法宝");
        }

        [Test]
        public void Ascend_GrantsFreshStarterKit_AfterClearingLastRun()
        {
            var save = new GameSaveData
            {
                run = new RunData
                {
                    realmId = "realm_05",
                    subLevel = 4,
                    peakCultivation = BigNumberSave.From(new BigNumber(1e7))
                }
            };
            var session = GameSession.Create(LoadConfigs(), save);
            session.GrantStarterKit();
            string oldSkillId = session.Save.run.skillCopies[0].id;
            session.Upgrades.SetLevel(oldSkillId, 3);
            Assert.That(session.CanAscend, Is.True);

            session.Ascend();

            Assert.That(OwnedSkillCount(session), Is.EqualTo(1), "飞升后重发一套");
            Assert.That(session.SkillLoadout.GetEquippedSlot(session.Save.run.skillCopies[0].id), Is.GreaterThan(0));
            Assert.That(session.Upgrades.GetLevel(oldSkillId), Is.EqualTo(0), "旧功法等级清零");
            var inventory = session.GetArtifactInventory();
            Assert.That(inventory.Count, Is.EqualTo(1));
            Assert.That(session.Configs.Artifacts.TryGet(inventory[0].id, out ArtifactRow row), Is.True);
            Assert.That(row.qualityTier, Is.EqualTo(1), "飞升后同样只送凡阶");
        }
    }
}
