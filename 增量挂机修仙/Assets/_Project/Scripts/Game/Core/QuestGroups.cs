using System;
using System.Collections.Generic;
using Game.Data;

namespace Game.Core
{
    /// <summary>
    /// 同一指标下的成就集合（任务面板的一行分组）。
    /// 组本身不推进进度：进度与领取仍然按组内的 QuestRow 走，组只负责聚合展示。
    /// </summary>
    public sealed class QuestGroup
    {
        public string Metric;

        /// <summary>界面分组名，如「打坐」「秘境」。</summary>
        public string Label;

        /// <summary>组内任务，保持配置表顺序（目标值由小到大）。</summary>
        public readonly List<QuestRow> Rows = new List<QuestRow>();

        public int ClaimedCount;
        public int ClaimableCount;

        /// <summary>表内顺序里第一条未领取的任务（可能是已完成待领，也可能是进行中/未解锁）。</summary>
        public QuestRow NextRow;

        public int Total => Rows.Count;
    }

    /// <summary>
    /// 成就任务按「指标类型」分组。表里同一 metric 天然是同一类递进档位
    /// （打坐 200/2000/10000/50000），平铺 59 条时玩家很难找到同一类里可领的那条。
    ///
    /// 分组顺序取配置表首次出现顺序，不加额外排序字段：策划调整表顺序就等于调整界面顺序。
    /// </summary>
    public static class QuestGroups
    {
        public static List<QuestGroup> Build(QuestSystem quests, int category)
        {
            var groups = new List<QuestGroup>();
            if (quests == null) return groups;

            var byMetric = new Dictionary<string, QuestGroup>(StringComparer.Ordinal);

            foreach (QuestRow row in quests.GetRows(category))
            {
                if (row == null) continue;

                string metric = row.metric ?? string.Empty;
                if (!byMetric.TryGetValue(metric, out QuestGroup group))
                {
                    group = new QuestGroup
                    {
                        Metric = metric,
                        Label = QuestMetrics.DisplayName(metric)
                    };
                    byMetric.Add(metric, group);
                    groups.Add(group);
                }

                group.Rows.Add(row);

                if (quests.IsClaimed(row))
                {
                    group.ClaimedCount++;
                    continue;
                }

                if (quests.CanClaim(row)) group.ClaimableCount++;
                if (group.NextRow == null) group.NextRow = row;
            }

            return groups;
        }
    }
}
