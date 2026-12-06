using Game.Core;
using Game.Data;
using Game.Framework.Numbers;
using NUnit.Framework;
using UnityEditor;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 法宝属性注入（T4）：上阵生效、未上阵不生效、主属性品级数值、词条档位数值、战力乘法区。
    /// 数值口径（设计 §3 占位）：产出/战力 凡 5/上 12/珍 25/仙 45；点击暴击概率 凡 5/上 10/珍 15/仙 20（百分点）；
    /// 词条产出 3/8/15，点击暴击概率 3/8/10（百分点）。
    /// </summary>
    public class ArtifactInjectionTests
    {
        static GameConfigs LoadConfigs()
        {
            var manifest = AssetDatabase.LoadAssetAtPath<ConfigManifest>("Assets/_Project/Data/Json/ConfigManifest.asset");
            Assert.That(manifest, Is.Not.Null);
            return GameConfigs.Load(manifest);
        }

        static GameSession SessionWith(params ArtifactInstanceSave[] instances)
        {
            var save = new GameSaveData();
            save.EnsureArtifactSlots(); // 新档装备位是空列表，先补齐 3 槽再按索引赋值
            save.meta.artifactInstances.AddRange(instances);
            for (int i = 0; i < instances.Length && i < ArtifactInstanceSave.EquippedSlotCount; i++)
                save.run.equippedArtifactIds[i] = instances[i].uid.ToString();
            return GameSession.Create(LoadConfigs(), save);
        }

        [Test]
        public void Main_Product_Tier1_MultipliesCultivationPerSec()
        {
            var session = SessionWith(new ArtifactInstanceSave { uid = 1, id = "artifact_1_cult_auto" });
            // realm_01 基础秒产 1.0，凡品修为·自动 +5% → 1 × 1.05
            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(1.05).Within(1e-6));
        }

        [Test]
        public void NotEquipped_NoEffect()
        {
            var save = new GameSaveData();
            save.meta.artifactInstances.Add(new ArtifactInstanceSave { uid = 1, id = "artifact_1_cult_auto" });
            var session = GameSession.Create(LoadConfigs(), save);
            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(1.0).Within(1e-6), "未上阵不生效");
        }

        [Test]
        public void Main_CultCritChance_Tier4_AddsChance()
        {
            var session = SessionWith(new ArtifactInstanceSave { uid = 1, id = "artifact_4_cult_crit" });
            Assert.That(session.Stats.CultivationCritChance, Is.EqualTo(0.20).Within(1e-9), "仙品修为暴击概率 +20%");
        }

        [Test]
        public void Main_StoneCritChance_Tier4_AddsChance()
        {
            var session = SessionWith(new ArtifactInstanceSave { uid = 1, id = "artifact_4_stone_crit" });
            Assert.That(session.Stats.SpiritStoneCritChance, Is.EqualTo(0.20).Within(1e-9), "仙品灵石暴击概率 +20%");
        }

        [Test]
        public void Main_Power_Tier4_MultiplyZone()
        {
            var session = SessionWith(new ArtifactInstanceSave { uid = 1, id = "artifact_4_power" });
            // 战力基值 = 秒产 1 × 系数 100 = 100，仙品战力主属性乘法区 ×1.45
            Assert.That(session.Stats.CombatPower.ToDouble(), Is.EqualTo(145).Within(1e-6));
        }

        [Test]
        public void Affix_Product_SumsIntoPercentZone_WithMain()
        {
            var inst = new ArtifactInstanceSave { uid = 1, id = "artifact_1_cult_auto" };
            inst.affixes.Add(new ArtifactAffixSave { statId = StatIds.CultivationPerSec, tier = 2 }); // 优秀 +8%
            var session = SessionWith(inst);
            // 主属性 5% + 词条 8% 同处加成区求和 → ×1.13
            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(1.13).Within(1e-6));
        }

        [Test]
        public void Affix_CritChance_Tier1_AddsChance()
        {
            var inst = new ArtifactInstanceSave { uid = 1, id = "artifact_1_power" };
            inst.affixes.Add(new ArtifactAffixSave { statId = StatIds.CultivationCritChance, tier = 1 }); // 普通 +3%
            var session = SessionWith(inst);
            Assert.That(session.Stats.CultivationCritChance, Is.EqualTo(0.03).Within(1e-9));
        }

        [Test]
        public void Affix_StoneCritChance_Tier3_AddsChance()
        {
            var inst = new ArtifactInstanceSave { uid = 1, id = "artifact_1_power" };
            inst.affixes.Add(new ArtifactAffixSave { statId = StatIds.SpiritStoneCritChance, tier = 3 }); // 完美 +10%
            var session = SessionWith(inst);
            Assert.That(session.Stats.SpiritStoneCritChance, Is.EqualTo(0.10).Within(1e-9));
        }

        [Test]
        public void ThreeSlots_AllContribute()
        {
            var session = SessionWith(
                new ArtifactInstanceSave { uid = 1, id = "artifact_1_cult_auto" },  // +5% 修为秒产
                new ArtifactInstanceSave { uid = 2, id = "artifact_2_stone_auto" }, // +12% 灵石秒产
                new ArtifactInstanceSave { uid = 3, id = "artifact_3_power" });     // ×1.25 战力

            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(1.05).Within(1e-6));
            Assert.That(session.Stats.SpiritStonePerSec.ToDouble(),
                Is.EqualTo(session.Configs.Settings.startSpiritStonePerSec * 1.12).Within(1e-6));
            // 战力基值 = 放大后的秒产 ×100 → 105，再被战力法宝 ×1.25 → 131.25
            Assert.That(session.Stats.CombatPower.ToDouble(), Is.EqualTo(105 * 1.25).Within(1e-6));
        }
    }
}
