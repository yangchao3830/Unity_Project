using System.Collections.Generic;
using System.IO;
using System.Text;
using Game.Data;
using Game.Framework.Config;
using NUnit.Framework;
using UnityEngine;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 真实配置表的集成测试：直接读 ConfigSource/Export 下的 CSV。
    /// 目的不是测解析器（那有单独用例），而是守住"表本身现在能不能用"：
    /// 列名写错、ID 重复、境界顺序错乱、Boss 引用不存在，都要在提交前被拦下。
    /// </summary>
    public class GameDataConfigTests
    {
        static string ProjectRoot => Path.GetFullPath(Path.Combine(Application.dataPath, ".."));

        static CsvTable LoadCsv(string tableName)
        {
            string path = Path.Combine(ProjectRoot, "ConfigSource", "Export", tableName + ".csv");
            Assert.That(File.Exists(path), Is.True, $"找不到配置表：{path}");
            return CsvTableReader.Parse(File.ReadAllText(path, Encoding.UTF8), tableName);
        }

        static List<T> LoadRows<T>(string tableName) where T : class, new()
            => CsvRowMapper.MapAll<T>(LoadCsv(tableName), strict: true);

        [Test]
        public void AllTables_ParseWithUniqueIds()
        {
            var realms = LoadRows<RealmRow>("Realm");
            var skills = LoadRows<SkillRow>("Skill");
            var artifacts = LoadRows<ArtifactRow>("Artifact");
            var bosses = LoadRows<BossRow>("Boss");
            var buildings = LoadRows<BuildingRow>("Building");
            var config = LoadRows<GameConfigRow>("GameConfig");

            // 复用运行时校验：重复/空 ID 会抛异常
            _ = new ConfigTable<RealmRow>("Realm", realms.ToArray(), r => r.id);
            _ = new ConfigTable<SkillRow>("Skill", skills.ToArray(), r => r.id);
            _ = new ConfigTable<ArtifactRow>("Artifact", artifacts.ToArray(), r => r.id);
            _ = new ConfigTable<BossRow>("Boss", bosses.ToArray(), r => r.id);
            _ = new ConfigTable<BuildingRow>("Building", buildings.ToArray(), r => r.id);
            _ = new ConfigTable<GameConfigRow>("GameConfig", config.ToArray(), r => r.id);

            Assert.That(realms.Count, Is.GreaterThanOrEqualTo(2), "至少要有两个境界才能验证突破");
            Assert.That(skills.Count, Is.GreaterThan(0));
            Assert.That(artifacts.Count, Is.GreaterThan(0));
            Assert.That(bosses.Count, Is.GreaterThan(0));
            Assert.That(buildings.Count, Is.GreaterThan(0));
        }

        [Test]
        public void RealmOrders_AreStrictlyIncreasing()
        {
            var realms = LoadRows<RealmRow>("Realm");
            realms.Sort((a, b) => a.order.CompareTo(b.order));

            for (int i = 1; i < realms.Count; i++)
            {
                Assert.That(realms[i].order, Is.GreaterThan(realms[i - 1].order),
                    $"境界顺序必须递增：{realms[i - 1].id}({realms[i - 1].order}) → {realms[i].id}({realms[i].order})");
            }
        }

        [Test]
        public void CultivationPerSec_IncreasesByRealm()
        {
            // 产出必须逐境界上涨，否则玩家没有 Advancement 的动力
            var realms = LoadRows<RealmRow>("Realm");
            realms.Sort((a, b) => a.order.CompareTo(b.order));

            for (int i = 1; i < realms.Count; i++)
            {
                Assert.That(realms[i].baseCultivationPerSec, Is.GreaterThan(realms[i - 1].baseCultivationPerSec),
                    $"{realms[i].id} 的产出应高于 {realms[i - 1].id}");
            }
        }

        [Test]
        public void RealmBossIds_ExistInBossTable()
        {
            // 境界表引用了不存在的 Boss，会导致突破时直接卡死
            var realms = LoadRows<RealmRow>("Realm");
            var bossTable = new ConfigTable<BossRow>("Boss", LoadRows<BossRow>("Boss").ToArray(), r => r.id);

            foreach (var realm in realms)
            {
                if (string.IsNullOrEmpty(realm.bossId)) continue;
                Assert.That(bossTable.Contains(realm.bossId), Is.True,
                    $"境界 {realm.id} 引用的 Boss「{realm.bossId}」不在 Boss 表中");
            }
        }

        [Test]
        public void Artifacts_HaveQualityTierAndMainStatId()
        {
            // 28 件法宝 = 4 品级 × 7 主属性（设计文档 §7）；升星列已废弃
            var artifacts = LoadRows<ArtifactRow>("Artifact");
            Assert.That(artifacts.Count, Is.EqualTo(28), "法宝总数应为 4 品级 × 7 主属性");

            string[] validStats =
            {
                "CultivationPerSec", "CultivationPerTap", "CultivationCritMultiplier",
                "SpiritStonePerSec", "SpiritStonePerTap", "SpiritStoneCritMultiplier", "CombatPower"
            };

            foreach (var artifact in artifacts)
            {
                Assert.That(artifact.qualityTier, Is.InRange(1, 4), $"{artifact.id} 品级越界");
                Assert.That(artifact.rarity, Is.EqualTo(artifact.qualityTier), $"{artifact.id} rarity 与 qualityTier 不同值");
                Assert.That(artifact.mainStatId, Is.Not.Empty, $"{artifact.id} 缺少主属性");
                Assert.That(validStats, Does.Contain(artifact.mainStatId), $"{artifact.id} 主属性 {artifact.mainStatId} 不在七种 StatId 之列");
                Assert.That(artifact.acquireType, Is.EqualTo(2), $"{artifact.id} 应为掉落收集型");
            }
        }

        [Test]
        public void GameConfig_HasDefaultRowWithEightHourOfflineCap()
        {
            // 离线 8 小时是已定决策，配置里必须能查到
            var config = new ConfigTable<GameConfigRow>("GameConfig", LoadRows<GameConfigRow>("GameConfig").ToArray(), r => r.id);

            Assert.That(config.Contains("default"), Is.True);
            Assert.That(config.Get("default").offlineCapHours, Is.EqualTo(8.0).Within(1e-9));
            Assert.That(config.Get("default").offlineEfficiencyPercent, Is.EqualTo(0.5).Within(1e-9),
                "离线效率 50%（2026-12-06 下调）");
            Assert.That(config.Get("default").autoSaveIntervalSeconds, Is.GreaterThan(0));
        }
    }
}
