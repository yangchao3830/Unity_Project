using System;
using System.Collections.Generic;
using Game.Data;
using Game.Framework.Numbers;
using Game.Framework.Systems;

namespace Game.Core
{
    /// <summary>
    /// 成就任务系统（2026-12-06 起只保留成就，日常/周常已下线）。
    ///
    /// 设计要点：
    /// 1. **只存计数，不存进度**：存档里是「指标 → 次数」，任务进度 = min(计数, 目标值)。
    ///    策划改目标值不会让老存档出现"进度 180/100"这类脏数据，也不会丢玩家已做的事。
    /// 2. **单作用域**：计数与领取记录都在 meta 上，飞升不清空（成就永久累积）。
    /// 3. **层数/境界/飞升次数/法宝件数/洞府档位取峰值**：这类是指标状态而不是行为次数，累加会算错。
    /// </summary>
    public sealed class QuestSystem
    {
        readonly GameConfigs _configs;
        readonly MetaData _meta;
        readonly CurrencySystem _currencies;
        readonly RealmSystem _realms;

        public QuestSystem(GameConfigs configs, MetaData meta,
            CurrencySystem currencies, RealmSystem realms)
        {
            _configs = configs ?? throw new ArgumentNullException(nameof(configs));
            _meta = meta ?? throw new ArgumentNullException(nameof(meta));
            _currencies = currencies ?? throw new ArgumentNullException(nameof(currencies));
            _realms = realms ?? throw new ArgumentNullException(nameof(realms));

            NormalizeSaveFields();
        }

        /// <summary>
        /// 动态奖励定价器（GameSession 注入）：按货币 ID 返回当前每秒产出。
        /// 表里 rewardTimeSeconds &gt; 0 时，奖励 = 该产出 × 秒数，随进度自动保值，不再被数值膨胀贬值。
        /// </summary>
        public Func<string, BigNumber> RateResolver { get; set; }

        /// <summary>法宝奖励发放器（T8，GameSession 注入）：rewardId 命中 Artifact.csv 模板 id 时调用，
        /// 发放带词条的实例入库存并点亮图鉴。</summary>
        public Action<string> ArtifactRewardHandler { get; set; }

        /// <summary>
        /// 任务达成回调（GameSession 注入，转发成 QuestAchieved 事件）：进度首次跨过目标值时触发。
        /// 一次推进只回调第一条，其余达成靠任务入口红点提示。
        /// </summary>
        public Action<QuestRow> AchievedHandler { get; set; }

        /// <summary>
        /// 老存档没有任务字段：JsonUtility 反序列化不会执行字段初始化，
        /// 缺字段的集合会留成 null，这里统一补一遍，避免读老档直接空引用。
        /// </summary>
        void NormalizeSaveFields()
        {
            if (_meta.questCounters == null) _meta.questCounters = new List<CounterEntry>();
            if (_meta.claimedQuests == null) _meta.claimedQuests = new List<string>();
        }

        // ---------------- 计数 ----------------

        /// <summary>
        /// 行为发生一次并累加到成就计数。
        /// amount &lt;= 0 时忽略（避免负进度）。
        /// </summary>
        public void Advance(string metric, int amount = 1)
        {
            if (string.IsNullOrEmpty(metric) || amount <= 0) return;

            if (QuestMetrics.IsPeak(metric))
            {
                Raise(metric, amount);
                return;
            }

            int before = GetCounter(_meta.questCounters, metric);
            Bump(_meta.questCounters, metric, amount);
            NotifyAchieved(metric, before, before + amount);
        }

        /// <summary>把指标抬到某个值（取较大者）。层数/境界这类"状态型"指标用这个。</summary>
        public void Raise(string metric, int value)
        {
            if (string.IsNullOrEmpty(metric) || value <= 0) return;

            int before = GetCounter(_meta.questCounters, metric);
            RaiseTo(_meta.questCounters, metric, value);
            NotifyAchieved(metric, before, GetCounter(_meta.questCounters, metric));
        }

        // ---------------- 查询 ----------------

        /// <summary>按分类取任务行（表内顺序）。category 之外的值返回空列表。</summary>
        public List<QuestRow> GetRows(int category)
        {
            var rows = new List<QuestRow>();
            foreach (QuestRow row in _configs.Quests.Rows)
            {
                if (row.category == category) rows.Add(row);
            }
            return rows;
        }

        /// <summary>任务是否已解锁（境界门槛）。配错的境界 ID 视为已解锁，避免整块界面变灰。</summary>
        public bool IsUnlocked(QuestRow row)
        {
            if (row == null || string.IsNullOrEmpty(row.unlockRealm)) return true;
            if (!_configs.Realms.TryGet(row.unlockRealm, out RealmRow realm)) return true;
            return _realms.Order >= realm.order;
        }

        /// <summary>当前进度（已按目标值截断，不会超过 target）。</summary>
        public int GetProgress(QuestRow row)
        {
            if (row == null || row.target <= 0) return 0;
            int counter = GetCounter(CountersOf(row), row.metric);
            return Math.Min(counter, row.target);
        }

        public bool IsComplete(QuestRow row)
            => row != null && row.target > 0 && GetCounter(CountersOf(row), row.metric) >= row.target;

        public bool IsClaimed(QuestRow row)
            => row != null && !string.IsNullOrEmpty(row.id) && ClaimedOf(row).Contains(row.id);

        public bool CanClaim(QuestRow row)
            => row != null && !IsClaimed(row) && IsUnlocked(row) && IsComplete(row);

        /// <summary>可领取数量（红点/入口提示用）。</summary>
        public int ClaimableCount
        {
            get
            {
                int count = 0;
                foreach (QuestRow row in _configs.Quests.Rows)
                {
                    if (CanClaim(row)) count++;
                }
                return count;
            }
        }

        /// <summary>领取奖励。不满足条件返回 false，且不会改任何状态。</summary>
        public bool Claim(string questId)
        {
            if (!_configs.Quests.TryGet(questId, out QuestRow row)) return false;
            if (!CanClaim(row)) return false;

            ClaimedOf(row).Add(questId);

            if (!string.IsNullOrEmpty(row.rewardId))
            {
                // 法宝奖励（T8）：rewardId 命中 Artifact.csv 时发实例（默认 1 件，rewardCount 可配多件），不走货币通道
                if (_configs.Artifacts.TryGet(row.rewardId, out _))
                {
                    int count = row.rewardCount > 0 ? (int)row.rewardCount : 1;
                    for (int i = 0; i < count; i++) ArtifactRewardHandler?.Invoke(row.rewardId);
                }
                else
                {
                    BigNumber amount = ComputeReward(row);
                    if (!amount.IsZero) _currencies.Add(row.rewardId, amount);
                }
            }

            return true;
        }

        /// <summary>一键领取某分类下所有可领奖励，返回实际领取条数。</summary>
        public int ClaimAll(int category)
        {
            int claimed = 0;
            foreach (QuestRow row in GetRows(category))
            {
                if (Claim(row.id)) claimed++;
            }
            return claimed;
        }

        /// <summary>某分类下已领取的任务数（页签完成度文案用）。</summary>
        public int ClaimedCount(int category)
        {
            int count = 0;
            foreach (QuestRow row in GetRows(category))
            {
                if (IsClaimed(row)) count++;
            }
            return count;
        }

        /// <summary>结算奖励数量：配了 rewardTimeSeconds 就按「当前秒产 × 秒数」动态定价，否则用固定 rewardCount。四舍五入取整。</summary>
        BigNumber ComputeReward(QuestRow row)
        {
            if (row.rewardTimeSeconds > 0)
            {
                BigNumber rate = RateResolver != null ? RateResolver(row.rewardId) : BigNumber.Zero;
                if (!rate.IsZero) return (rate * row.rewardTimeSeconds).Rounded();
            }

            return new BigNumber(row.rewardCount).Rounded();
        }

        /// <summary>奖励文案，如「◆200」「天赋点 ×10」「紫电青霜剑 ×1」。动态定价的任务显示时间当量，如「◆5分钟产出」。</summary>
        public string DescribeReward(QuestRow row)
        {
            if (row == null || string.IsNullOrEmpty(row.rewardId)) return "无奖励";

            // 动态定价：按「领取时刻秒产 × 时间」结算，界面只说时间当量，不写死会贬值的数字
            if (row.rewardTimeSeconds > 0 && IsRateCurrency(row.rewardId))
            {
                string time = FormatTimeEquivalent(row.rewardTimeSeconds);
                return row.rewardId == CurrencyIds.SpiritStone ? "◆" + time + "产出" : "修为 " + time + "产出";
            }

            if (row.rewardCount <= 0) return "无奖励";

            string amount = NumberFormatter.Format(new BigNumber(row.rewardCount), 0);
            switch (row.rewardId)
            {
                case CurrencyIds.SpiritStone: return "◆" + amount;
                case CurrencyIds.Cultivation: return "修为 ×" + amount;
                case CurrencyIds.TalentPoints: return "天赋点 ×" + amount;
                default:
                    // 法宝奖励：显示 Artifact.csv 中文名，避免把内部 ID（artifact_3_power）暴露给玩家
                    if (_configs.Artifacts != null && _configs.Artifacts.TryGet(row.rewardId, out ArtifactRow artifact))
                        return artifact.name + " ×" + amount;
                    return row.rewardId + " ×" + amount;
            }
        }

        /// <summary>该货币支持动态定价（有「每秒产出」可查）。</summary>
        static bool IsRateCurrency(string rewardId)
            => rewardId == CurrencyIds.SpiritStone || rewardId == CurrencyIds.Cultivation;

        /// <summary>时间当量文案：300 → 「5分钟」，7200 → 「2小时」。</summary>
        static string FormatTimeEquivalent(double seconds)
        {
            if (seconds >= 3600 && seconds % 3600 == 0) return (seconds / 3600) + "小时";
            if (seconds >= 60 && seconds % 60 == 0) return (seconds / 60) + "分钟";
            return seconds + "秒";
        }

        // ---------------- 内部 ----------------

        /// <summary>
        /// 计数从 before 涨到 after 后，找出首次跨过目标值的任务并回调一次。
        /// 只回调第一条：挂机时一次 amount 可能越过多个目标，全部弹提示会刷屏。
        /// 已领取的任务跳过——老存档或改表导致计数低于目标时，不该重复提示。
        /// </summary>
        void NotifyAchieved(string metric, int before, int after)
        {
            if (after <= before || AchievedHandler == null) return;

            foreach (QuestRow row in _configs.Quests.Rows)
            {
                if (row == null || row.target <= 0) continue;
                if (!string.Equals(row.metric, metric, StringComparison.Ordinal)) continue;
                if (before >= row.target || after < row.target) continue;
                if (IsClaimed(row)) continue;

                AchievedHandler(row);
                return;
            }
        }

        List<CounterEntry> CountersOf(QuestRow row) => _meta.questCounters;

        List<string> ClaimedOf(QuestRow row) => _meta.claimedQuests;

        /// <summary>线性查找。指标种类只有个位数，不值得为它维护字典与序列化的两套结构。</summary>
        static int GetCounter(List<CounterEntry> counters, string metric)
        {
            if (counters == null || string.IsNullOrEmpty(metric)) return 0;

            for (int i = 0; i < counters.Count; i++)
            {
                CounterEntry entry = counters[i];
                if (entry != null && string.Equals(entry.id, metric, StringComparison.Ordinal)) return entry.value;
            }
            return 0;
        }

        static void SetCounter(List<CounterEntry> counters, string metric, int value)
        {
            for (int i = 0; i < counters.Count; i++)
            {
                CounterEntry entry = counters[i];
                if (entry != null && string.Equals(entry.id, metric, StringComparison.Ordinal))
                {
                    entry.value = value;
                    return;
                }
            }

            counters.Add(new CounterEntry { id = metric, value = value });
        }

        static void Bump(List<CounterEntry> counters, string metric, int amount)
            => SetCounter(counters, metric, GetCounter(counters, metric) + amount);

        static void RaiseTo(List<CounterEntry> counters, string metric, int value)
        {
            int current = GetCounter(counters, metric);
            if (value > current) SetCounter(counters, metric, value);
        }
    }
}
