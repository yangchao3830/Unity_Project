using System.Text;
using Game.Data;
using Game.Framework.Numbers;
using Game.Simulation;
using UnityEditor;
using UnityEngine;

namespace Game.Tools.Simulators
{
    /// <summary>
    /// 数值模拟器的编辑器入口。调数值时跑这个，不要靠手动试玩。
    /// 输出：每个境界的到达时间 + 该时刻的每秒产出，卡关点一眼就能看出来。
    /// </summary>
    public static class SimulationMenu
    {
        const string ManifestPath = "Assets/_Project/Data/Json/ConfigManifest.asset";

        [MenuItem("Tools/数值/模拟进度（24小时）", priority = 20)]
        public static void SimulateOneDay() => Run(24 * 3600);

        [MenuItem("Tools/数值/模拟进度（7天）", priority = 21)]
        public static void SimulateOneWeek() => Run(7 * 24 * 3600);

        [MenuItem("Tools/数值/模拟进度（30天）", priority = 22)]
        public static void SimulateOneMonth() => Run(30 * 24 * 3600);

        static void Run(double seconds)
        {
            var manifest = AssetDatabase.LoadAssetAtPath<ConfigManifest>(ManifestPath);
            if (manifest == null)
            {
                Debug.LogError($"[模拟] 找不到配置清单：{ManifestPath}");
                return;
            }

            GameConfigs configs = GameConfigs.Load(manifest);

            var sb = new StringBuilder();
            foreach (SimProfile profile in new[] { SimProfile.Idle, SimProfile.Active })
            {
                ProgressionResult result = ProgressionSimulator.Run(configs, seconds, profile: profile);

                sb.AppendLine();
                sb.AppendLine($"==================== 画像：{(profile == SimProfile.Idle ? "挂机（不点击）" : "活跃（点击/秘境/塔/奇遇自动接受）")} ====================");
                sb.AppendLine($"[模拟] 最长 {ProgressionSimulator.FormatDuration(seconds)}，实际跑 {ProgressionSimulator.FormatDuration(result.SimulatedSeconds)}");
                sb.AppendLine("境界\t到达时间\t每秒产出\t战力\t灵石余额");

                foreach (RealmArrival arrival in result.Arrivals)
                {
                    sb.AppendLine($"{arrival.RealmName}\t{ProgressionSimulator.FormatDuration(arrival.Seconds)}\t{NumberFormatter.FormatPerSecond(new BigNumber(arrival.CultivationPerSec), 1)}\t{NumberFormatter.Format(new BigNumber(arrival.CombatPower), 1)}\t{NumberFormatter.Format(new BigNumber(arrival.SpiritStoneBalance), 1)}");
                }

                sb.AppendLine(result.ReachedMaxRealm
                    ? "→ 已到最高境界"
                    : $"→ 卡在 {result.FinalRealmId}，产出 {NumberFormatter.FormatPerSecond(new BigNumber(result.FinalCultivationPerSec), 1)}");

                // 战斗体验指标：参考玩家（贪心投资）应胜、零投资应有败绩，中间才是强化空间
                if (result.BossChecks.Count > 0)
                {
                    sb.AppendLine();
                    sb.AppendLine("Boss\t类型\t参考境界\t击杀秒\t限时\t参考胜负\t零投资秒\t零投资胜负");
                    foreach (BossCheck check in result.BossChecks)
                    {
                        sb.AppendLine($"{check.BossName}\t{(check.Kind == 1 ? "渡劫" : "秘境")}\t{check.AnchorRealmName}\t{check.TimeToKill:0.0}\t{check.TimeLimit:0}\t{(check.Victory ? "胜" : "败")}\t{check.BaseTimeToKill:0.0}\t{(check.BaseVictory ? "胜" : "败")}");
                    }

                    int wins = 0, baseWins = 0;
                    foreach (BossCheck check in result.BossChecks)
                    {
                        if (check.Victory) wins++;
                        if (check.BaseVictory) baseWins++;
                    }
                    sb.AppendLine($"→ 参考玩家 {wins}/{result.BossChecks.Count} 胜；零投资 {baseWins}/{result.BossChecks.Count} 胜（期望：参考玩家全胜、零投资大多败）");
                }
            }

            Debug.Log(sb.ToString());
        }
    }
}
