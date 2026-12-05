using System.Collections.Generic;
using System.Linq;
using Game.Core;
using Game.Data;
using NUnit.Framework;
using UnityEditor;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 法宝词条生成器（T3）：品级槽位/保底、词条数范围、statId 去重、档位加权边界与统计分布。
    /// </summary>
    public class ArtifactAffixTests
    {
        static GameConfigs LoadConfigs()
        {
            var manifest = AssetDatabase.LoadAssetAtPath<ConfigManifest>("Assets/_Project/Data/Json/ConfigManifest.asset");
            Assert.That(manifest, Is.Not.Null, "找不到 ConfigManifest，请先执行 Tools/配置/导出全部表");
            Assert.That(manifest.artifactAffixTier, Is.Not.Null, "找不到 ArtifactAffixTier.json，请先执行 Tools/配置/导出全部表");
            return GameConfigs.Load(manifest);
        }

        [TestCase(1, 1, 0)]
        [TestCase(2, 1, 1)]
        [TestCase(3, 2, 1)]
        [TestCase(4, 3, 2)]
        public void QualityTier_SlotCount_And_GuaranteeMin(int qualityTier, int slots, int guarantee)
        {
            Assert.That(ArtifactAffixGenerator.SlotCount(qualityTier), Is.EqualTo(slots), $"品级 {qualityTier} 槽位数");
            Assert.That(ArtifactAffixGenerator.GuaranteeMin(qualityTier), Is.EqualTo(guarantee), $"品级 {qualityTier} 保底下限");
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        public void Generate_CountWithinSlotRange_AndRespectsGuarantee(int qualityTier)
        {
            var configs = LoadConfigs();
            int slots = ArtifactAffixGenerator.SlotCount(qualityTier);
            int guarantee = ArtifactAffixGenerator.GuaranteeMin(qualityTier);
            var rng = new System.Random(20261204);

            for (int i = 0; i < 400; i++)
            {
                var affixes = ArtifactAffixGenerator.Generate(qualityTier, configs.ArtifactAffixTiers, rng);
                Assert.That(affixes.Count, Is.InRange(guarantee, slots), $"品级 {qualityTier} 第 {i} 次词条数越界");
            }
        }

        [Test]
        public void Generate_StatIds_UniqueAndFromPool()
        {
            var configs = LoadConfigs();
            var rng = new System.Random(42);
            var seen = new HashSet<string>();

            for (int i = 0; i < 400; i++)
            {
                // 仙品 2~3 条最密集，最容易撞属性
                var statIds = ArtifactAffixGenerator.Generate(4, configs.ArtifactAffixTiers, rng)
                    .Select(a => a.statId).ToList();

                Assert.That(statIds, Is.Unique, "同一件法宝内 statId 不得重复（同词条不叠加语义的前提）");
                Assert.That(statIds, Is.SubsetOf(ArtifactAffixGenerator.AffixStatIds), "词条属性必须来自 7 属性池");
                foreach (var id in statIds) seen.Add(id);
            }

            Assert.That(seen, Has.Count.EqualTo(ArtifactAffixGenerator.AffixStatIds.Length), "大样本应覆盖全部 7 种属性");
        }

        [Test]
        public void Generate_AffixTiers_AlwaysValid()
        {
            var configs = LoadConfigs();
            var rng = new System.Random(7);

            for (int i = 0; i < 400; i++)
            {
                foreach (var affix in ArtifactAffixGenerator.Generate(3, configs.ArtifactAffixTiers, rng))
                    Assert.That(affix.tier, Is.InRange(1, 3));
            }
        }

        [Test]
        public void ResolveTierByRoll_WeightBoundaries_ComeFromTable()
        {
            var configs = LoadConfigs();
            var rows = configs.ArtifactAffixTiers.Rows.OrderBy(r => r.tier).ToList();
            Assert.That(rows, Has.Count.EqualTo(3), "档位表应有 3 行");

            int weight1 = rows[0].weight;
            int weight2 = rows[1].weight;

            Assert.That(ArtifactAffixGenerator.ResolveTierByRoll(0, configs.ArtifactAffixTiers), Is.EqualTo(rows[0].tier), "roll=0 落最低档");
            Assert.That(ArtifactAffixGenerator.ResolveTierByRoll(weight1 - 1, configs.ArtifactAffixTiers), Is.EqualTo(rows[0].tier), "第一档权重区间内仍是最低档");
            Assert.That(ArtifactAffixGenerator.ResolveTierByRoll(weight1, configs.ArtifactAffixTiers), Is.EqualTo(rows[1].tier), "越过第一档权重即进第二档");
            Assert.That(ArtifactAffixGenerator.ResolveTierByRoll(weight1 + weight2 - 1, configs.ArtifactAffixTiers), Is.EqualTo(rows[1].tier), "第二档权重区间内仍是第二档");
            Assert.That(ArtifactAffixGenerator.ResolveTierByRoll(weight1 + weight2, configs.ArtifactAffixTiers), Is.EqualTo(rows[2].tier), "越过前两档权重即进第三档");
        }

        [Test]
        public void RollTier_Distribution_MatchesTableWeights()
        {
            var configs = LoadConfigs();
            var rows = configs.ArtifactAffixTiers.Rows.OrderBy(r => r.tier).ToList();
            double total = rows.Sum(r => (double)r.weight);
            var rng = new System.Random(20261204);
            var counts = new int[4];

            const int rolls = 20000;
            for (int i = 0; i < rolls; i++)
                counts[ArtifactAffixGenerator.RollTier(configs.ArtifactAffixTiers, rng)]++;

            for (int i = 0; i < rows.Count; i++)
            {
                double expected = rows[i].weight / total;
                double actual = counts[rows[i].tier] / (double)rolls;
                Assert.That(actual, Is.InRange(expected - 0.04, expected + 0.04),
                    $"档位 {rows[i].tier} 实际占比 {actual:P1} 偏离表权重期望 {expected:P1} 超过 4%");
            }
        }
    }
}
