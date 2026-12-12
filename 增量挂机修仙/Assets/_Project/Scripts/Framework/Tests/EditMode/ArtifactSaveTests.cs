using Game.Core;
using Game.Data;
using Game.Framework.Numbers;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 法宝存档层（T2）：实例（uid/模板/词条）与 3 装备位的存读往返、旧档兼容、飞升清零。
    /// </summary>
    public class ArtifactSaveTests
    {
        static GameConfigs LoadConfigs()
        {
            var manifest = AssetDatabase.LoadAssetAtPath<ConfigManifest>("Assets/_Project/Data/Json/ConfigManifest.asset");
            Assert.That(manifest, Is.Not.Null);
            return GameConfigs.Load(manifest);
        }

        [Test]
        public void NewSave_EquippedArtifactSlots_Length3()
        {
            var save = new GameSaveData();
            save.EnsureArtifactSlots();

            Assert.That(save.run.equippedArtifactIds, Has.Count.EqualTo(ArtifactInstanceSave.EquippedSlotCount));
            Assert.That(save.run.equippedArtifactIds, Has.All.EqualTo(string.Empty), "新档 3 个装备位全空");
            Assert.That(save.meta.artifactInstances, Is.Empty);
        }

        [Test]
        public void EnsureArtifactSlots_MigratesLegacyCritMultiplierAffixes_ToChance()
        {
            var save = new GameSaveData();
            var inst = new ArtifactInstanceSave { uid = 1, id = "artifact_1_power" };
            inst.affixes.Add(new ArtifactAffixSave { statId = StatIds.CultivationCritMultiplier, tier = 2 });
            inst.affixes.Add(new ArtifactAffixSave { statId = StatIds.SpiritStoneCritMultiplier, tier = 3 });
            save.meta.artifactInstances.Add(inst);

            save.EnsureArtifactSlots();

            Assert.That(inst.affixes[0].statId, Is.EqualTo(StatIds.CultivationCritChance), "旧修为倍率词条迁到概率");
            Assert.That(inst.affixes[0].tier, Is.EqualTo(2), "档位沿用");
            Assert.That(inst.affixes[1].statId, Is.EqualTo(StatIds.SpiritStoneCritChance), "旧灵石倍率词条迁到概率");
            Assert.That(inst.affixes[1].tier, Is.EqualTo(3), "档位沿用");
        }

        [Test]
        public void ArtifactInstances_JsonRoundTrip()
        {
            var save = new GameSaveData();
            save.EnsureArtifactSlots(); // 新档装备位默认空列表，先补齐 3 槽再引用索引

            var withAffix = new ArtifactInstanceSave { uid = 1, id = "artifact_1_cult_auto" };
            withAffix.affixes.Add(new ArtifactAffixSave { statId = StatIds.CultivationPerSec, tier = 2 });
            save.meta.artifactInstances.Add(withAffix);
            save.meta.artifactInstances.Add(new ArtifactInstanceSave { uid = 2, id = "artifact_4_power" });
            save.run.equippedArtifactIds[0] = "1";

            string json = JsonUtility.ToJson(save);
            GameSaveData loaded = JsonUtility.FromJson<GameSaveData>(json);

            Assert.That(loaded.meta.artifactInstances, Has.Count.EqualTo(2));
            Assert.That(loaded.meta.artifactInstances[0].uid, Is.EqualTo(1));
            Assert.That(loaded.meta.artifactInstances[0].id, Is.EqualTo("artifact_1_cult_auto"));
            Assert.That(loaded.meta.artifactInstances[0].affixes, Has.Count.EqualTo(1));
            Assert.That(loaded.meta.artifactInstances[0].affixes[0].statId, Is.EqualTo(StatIds.CultivationPerSec));
            Assert.That(loaded.meta.artifactInstances[0].affixes[0].tier, Is.EqualTo(2));
            Assert.That(loaded.meta.artifactInstances[1].affixes, Is.Empty);

            Assert.That(loaded.run.equippedArtifactIds, Has.Count.EqualTo(3));
            Assert.That(loaded.run.equippedArtifactIds[0], Is.EqualTo("1"));
            Assert.That(loaded.run.equippedArtifactIds[1], Is.Empty);
        }

        [Test]
        public void NextUid_AlwaysAboveExistingMax()
        {
            var inventory = new System.Collections.Generic.List<ArtifactInstanceSave>
            {
                new ArtifactInstanceSave { uid = 5, id = "artifact_1_cult_auto" },
                new ArtifactInstanceSave { uid = 2, id = "artifact_1_stone_tap" }
            };

            Assert.That(ArtifactInstanceSave.NextUid(inventory), Is.EqualTo(6));
            Assert.That(ArtifactInstanceSave.NextUid(null), Is.EqualTo(1), "空库存从 1 起号");
        }

        [Test]
        public void LegacySave_MissingArtifactFields_Tolerated()
        {
            // v1 档 JSON 没有 artifactInstances/equippedArtifactIds 字段：反序列化不崩、Ensure 补齐 3 空槽
            var legacy = new GameSaveData();
            legacy.run.artifactInstances = null;
            legacy.run.equippedArtifactIds = null;
            string json = JsonUtility.ToJson(legacy);

            GameSaveData loaded = JsonUtility.FromJson<GameSaveData>(json);
            Assert.DoesNotThrow(() => loaded.EnsureArtifactSlots());
            Assert.That(loaded.meta.artifactInstances, Is.Empty);
            Assert.That(loaded.run.equippedArtifactIds, Has.Count.EqualTo(ArtifactInstanceSave.EquippedSlotCount));
            Assert.That(loaded.run.equippedArtifactIds, Has.All.EqualTo(string.Empty));
        }

        [Test]
        public void LegacyRunInstances_MigratedToMeta()
        {
            // T2 曾把实例放 run 区（飞升清空）；2026-12-04 拍板改 meta 保留——Ensure 一次性搬移
            var save = new GameSaveData();
            save.run.artifactInstances.Add(new ArtifactInstanceSave { uid = 3, id = "artifact_3_cult_auto" });
            save.EnsureArtifactSlots(); // 搬移到 meta + 补齐 3 槽
            save.run.equippedArtifactIds[0] = "3";

            save.EnsureArtifactSlots();

            Assert.That(save.meta.artifactInstances, Has.Count.EqualTo(1));
            Assert.That(save.meta.artifactInstances[0].uid, Is.EqualTo(3));
            Assert.That(save.run.artifactInstances, Is.Empty, "run 区遗留字段搬空");
            Assert.That(save.run.equippedArtifactIds[0], Is.EqualTo("3"), "装备位 uid 引用不受迁移影响");
        }

        [Test]
        public void SessionCreate_RunsEnsureArtifactSlots()
        {
            var save = new GameSaveData();
            save.run.equippedArtifactIds = null;

            var session = GameSession.Create(LoadConfigs(), save);

            Assert.That(session.Save.run.equippedArtifactIds,
                Has.Count.EqualTo(ArtifactInstanceSave.EquippedSlotCount), "会话创建时旧档装备位补齐 3 槽");
        }

        [Test]
        public void Ascend_ClearsArtifactInstances()
        {
            var session = GameSession.Create(LoadConfigs(), new GameSaveData
            {
                run = new RunData
                {
                    // 飞升要「化神大圆满」——与 AscensionTests.SessionWithPeak 同口径
                    realmId = "realm_05",
                    subLevel = 4,
                    peakCultivation = BigNumberSave.From(new BigNumber(1e7))
                }
            });

            var inst = new ArtifactInstanceSave { uid = 7, id = "artifact_2_stone_tap" };
            inst.affixes.Add(new ArtifactAffixSave { statId = StatIds.SpiritStonePerTap, tier = 3 });
            session.Save.meta.artifactInstances.Add(inst);
            session.Save.run.equippedArtifactIds[0] = "7";
            session.Save.meta.seenArtifacts.Add("artifact_2_stone_tap");
            session.Save.meta.artifactDropProgress.Add(new CounterEntry { id = "boss_secret_01", value = 2 });

            session.Ascend();

            Assert.That(session.Save.meta.artifactInstances, Has.Count.EqualTo(1), "飞升清空旧实例后重发一件凡阶起步法宝");
            Assert.That(session.Save.meta.artifactInstances[0].uid, Is.Not.EqualTo(7), "旧实例不再存在");
            Assert.That(session.Save.meta.seenArtifacts, Has.Count.EqualTo(1), "只收录新发的起步法宝");
            Assert.That(session.Save.meta.seenArtifacts, Does.Not.Contain("artifact_2_stone_tap"), "旧法宝收录已清");
            Assert.That(session.Save.meta.artifactDropProgress, Is.Empty, "飞升清空秘境掉落垫刀进度");
            Assert.That(session.Save.run.equippedArtifactIds, Has.All.EqualTo(string.Empty), "装备位回到空槽");
            Assert.That(session.LastArtifactDrop, Is.Null, "上一件掉落提示不跨飞升");
            Assert.That(session.LastArtifactInstance, Is.Null, "上一件掉落实例不跨飞升");
        }
    }
}
