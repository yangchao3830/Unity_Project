using Game.Data;
using Game.Simulation;
using NUnit.Framework;
using UnityEditor;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 数值模拟器测试：验证模拟能跑出合理曲线，避免"卡死在某境界"或"卡关点不可见"。
    /// </summary>
    public class ProgressionSimulatorTests
    {
        static GameConfigs LoadConfigs()
        {
            var manifest = AssetDatabase.LoadAssetAtPath<ConfigManifest>("Assets/_Project/Data/Json/ConfigManifest.asset");
            Assert.That(manifest, Is.Not.Null);
            return GameConfigs.Load(manifest);
        }

        [Test]
        public void Simulation_ReachesSecondRealmWithinThreeHours()
        {
            // 2026-11-28 数值重做（炼气层耗 100~2200 直配）后，模拟玩家约 2 小时 25 分到筑基
            var result = ProgressionSimulator.Run(LoadConfigs(), maxSeconds: 3 * 3600);

            Assert.That(result.Arrivals.Count, Is.GreaterThanOrEqualTo(2),
                "三小时内应该至少突破一次；否则开局卡关太严重");
            Assert.That(result.Arrivals[0].RealmId, Is.EqualTo("realm_01"));
            Assert.That(result.Arrivals[1].Seconds, Is.GreaterThan(0));
        }

        [Test]
        public void Simulation_ArrivalTimesAreMonotonic()
        {
            // 到达时间必须递增，否则说明记录逻辑或突破逻辑有问题
            var result = ProgressionSimulator.Run(LoadConfigs(), maxSeconds: 7 * 24 * 3600);

            for (int i = 1; i < result.Arrivals.Count; i++)
            {
                Assert.That(result.Arrivals[i].Seconds, Is.GreaterThan(result.Arrivals[i - 1].Seconds));
            }
        }

        [Test]
        public void Simulation_ProductionGrowsEachRealm()
        {
            var result = ProgressionSimulator.Run(LoadConfigs(), maxSeconds: 7 * 24 * 3600);

            for (int i = 1; i < result.Arrivals.Count; i++)
            {
                Assert.That(result.Arrivals[i].CultivationPerSec,
                    Is.GreaterThan(result.Arrivals[i - 1].CultivationPerSec),
                    "每个境界的秒产应比上一个境界高");
            }
        }

        [Test]
        public void Simulation_IdealPlayerEquipsSkills_AndActuallyInvests()
        {
            var result = ProgressionSimulator.Run(LoadConfigs(), maxSeconds: 3 * 3600);

            // 功法 v2 下只有「已装备」的功法生效。模拟器必须真的装满槽并升级，
            // 否则钱花了战力不涨，BossChecks 会退化成零投资对照（2026-12-10 失真回归）。
            Assert.That(result.FinalCultivationPerSec, Is.GreaterThan(8.0),
                "3 小时后理想玩家秒产应显著高于境界裸值 4，说明功法投资真正生效");

            int comparable = 0;
            foreach (var check in result.BossChecks)
                if (check.Victory != check.BaseVictory) comparable++;
            Assert.That(comparable, Is.GreaterThan(0),
                "至少一场 Boss 的参考玩家结果应与零投资不同，否则模拟器没有反映投资价值");
        }

        [Test]
        public void FormatDuration_IsHumanReadable()
        {
            Assert.That(ProgressionSimulator.FormatDuration(90), Is.EqualTo("1分30秒"));
            Assert.That(ProgressionSimulator.FormatDuration(3700), Is.EqualTo("1小时1分"));
            Assert.That(ProgressionSimulator.FormatDuration(90_000), Is.EqualTo("1天1小时"));
        }
    }
}
