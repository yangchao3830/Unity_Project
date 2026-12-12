using System;
using System;
using System.Collections.Generic;
using System.Globalization;
using Game.Battle;
using Game.Data;
using Game.Framework.Numbers;
using Game.Framework.Systems;

namespace Game.Core
{
    /// <summary>
    /// 秘境：7 阶资源向 Boss，炼气即可挑战。
    /// 2026-12-10 起每阶独立计数：上限 secretMaxAttempts（默认 3）、每 secretRecoverMinutes 分钟回 1，
    /// 时间戳按阶互不共享——打光高阶不影响低阶剩余次数。复用 BattleSystem 纯计算结算。
    /// </summary>
    public sealed class SecretRealmSystem
    {
        readonly GameConfigs _configs;
        readonly RunData _run;
        readonly CurrencySystem _currencies;
        readonly GameStats _stats;
        readonly RealmSystem _realms;

        public SecretRealmSystem(GameConfigs configs, RunData run, CurrencySystem currencies, GameStats stats, RealmSystem realms)
        {
            _configs = configs ?? throw new ArgumentNullException(nameof(configs));
            _run = run ?? throw new ArgumentNullException(nameof(run));
            _currencies = currencies ?? throw new ArgumentNullException(nameof(currencies));
            _stats = stats ?? throw new ArgumentNullException(nameof(stats));
            _realms = realms ?? throw new ArgumentNullException(nameof(realms));
            EnsureAttemptEntries();
        }

        /// <summary>每阶次数上限（配置 secretMaxAttempts，默认 3）。</summary>
        public int MaxAttempts
        {
            get
            {
                int limit = _configs.Settings.secretMaxAttempts;
                if (limit <= 0) limit = 3;
                return limit;
            }
        }

        /// <summary>兼容旧命名：每阶次数上限。</summary>
        public int DailyLimit => MaxAttempts;

        /// <summary>恢复 1 次需要的分钟数（配置 secretRecoverMinutes，默认 1；2026-11 由 30 调快）。</summary>
        public double RecoverMinutes
        {
            get
            {
                double minutes = _configs.Settings.secretRecoverMinutes;
                return minutes > 0 ? minutes : 1;
            }
        }

        /// <summary>按 Boss 表建各阶条目；老档只有全局次数时，把旧值一次性铺到全部 7 阶。</summary>
        void EnsureAttemptEntries()
        {
            if (_run.secretAttempts == null) _run.secretAttempts = new List<SecretAttemptEntry>();

            bool migrateLegacy = _run.secretAttempts.Count == 0
                && (_run.secretAttemptsUsed > 0 || _run.secretLastRecoverUtcTicks > 0);

            foreach (BossRow boss in GetAllBosses())
            {
                if (string.IsNullOrEmpty(boss.id) || FindEntry(boss.id) != null) continue;

                var entry = new SecretAttemptEntry { bossId = boss.id };
                if (migrateLegacy)
                {
                    entry.used = Math.Min(_run.secretAttemptsUsed, MaxAttempts);
                    entry.lastRecoverUtcTicks = _run.secretLastRecoverUtcTicks;
                }
                _run.secretAttempts.Add(entry);
            }

            if (!migrateLegacy) return;
            _run.secretAttemptsUsed = 0;
            _run.secretLastRecoverUtcTicks = 0;
        }

        SecretAttemptEntry FindEntry(string bossId)
        {
            if (string.IsNullOrEmpty(bossId) || _run.secretAttempts == null) return null;
            foreach (SecretAttemptEntry entry in _run.secretAttempts)
            {
                if (entry != null && entry.bossId == bossId) return entry;
            }
            return null;
        }

        SecretAttemptEntry FindEntry(BossRow boss) => boss == null ? null : FindEntry(boss.id);

        /// <summary>该阶剩余次数；配置新增但还没有存档条目时按满次数处理。</summary>
        public int AttemptsLeft(BossRow boss)
        {
            SecretAttemptEntry entry = FindEntry(boss);
            return entry == null ? MaxAttempts : Math.Max(0, MaxAttempts - entry.used);
        }

        /// <summary>该阶距离下一次恢复还有多少秒（满次数返回 0）。</summary>
        public double SecondsToNextAttempt(BossRow boss)
        {
            SecretAttemptEntry entry = FindEntry(boss);
            if (entry == null || AttemptsLeft(boss) >= MaxAttempts) return 0;
            if (entry.lastRecoverUtcTicks <= 0) return RecoverMinutes * 60;

            long elapsed = DateTime.UtcNow.Ticks - entry.lastRecoverUtcTicks;
            if (elapsed <= 0) return RecoverMinutes * 60;

            double minutes = elapsed / (double)TimeSpan.TicksPerMinute;
            return (RecoverMinutes - (minutes % RecoverMinutes)) * 60;
        }

        /// <summary>逐阶按时间恢复：每 RecoverMinutes 分钟回 1，used 降到 0 即停（不囤时间）。</summary>
        public void RefreshAttempts(long nowUtcTicks)
        {
            if (nowUtcTicks <= 0 || _run.secretAttempts == null) return;
            foreach (SecretAttemptEntry entry in _run.secretAttempts)
                RefreshEntry(entry, nowUtcTicks);
        }

        void RefreshEntry(SecretAttemptEntry entry, long nowUtcTicks)
        {
            if (entry == null) return;

            if (entry.lastRecoverUtcTicks <= 0)
            {
                entry.lastRecoverUtcTicks = nowUtcTicks;
                return;
            }

            // 满次数不囤时间：时间戳跟着 now 走，避免下次一次性回满
            if (entry.used <= 0)
            {
                entry.lastRecoverUtcTicks = nowUtcTicks;
                return;
            }

            long elapsed = nowUtcTicks - entry.lastRecoverUtcTicks;
            if (elapsed <= 0) return;

            double elapsedMinutes = elapsed / (double)TimeSpan.TicksPerMinute;
            int recovered = (int)(elapsedMinutes / RecoverMinutes);
            if (recovered <= 0) return;

            entry.used = Math.Max(0, entry.used - recovered);
            entry.lastRecoverUtcTicks += (long)(recovered * RecoverMinutes * TimeSpan.TicksPerMinute);
            if (entry.used <= 0) entry.lastRecoverUtcTicks = nowUtcTicks;
        }

        /// <summary>全部秘境 Boss，按解锁境界从低到高排序（UI 7 阶列表用）。</summary>
        public List<BossRow> GetAllBosses()
        {
            var result = new List<BossRow>();
            foreach (BossRow boss in _configs.Bosses.Rows)
            {
                if (boss.kind != BossKind.SecretRealm) continue;
                result.Add(boss);
            }

            result.Sort((a, b) => RealmOrder(a).CompareTo(RealmOrder(b)));
            return result;
        }

        /// <summary>当前境界可挑战的秘境 Boss（按解锁境界过滤）。</summary>
        public List<BossRow> GetAvailableBosses()
        {
            var result = new List<BossRow>();
            foreach (BossRow boss in GetAllBosses())
            {
                if (IsUnlocked(boss)) result.Add(boss);
            }
            return result;
        }

        /// <summary>该秘境怪是否已到解锁境界；没配 unlockRealm 视为开局可用。</summary>
        public bool IsUnlocked(BossRow boss)
        {
            if (boss == null) return false;
            if (string.IsNullOrEmpty(boss.unlockRealm)) return true;
            return _configs.Realms.TryGet(boss.unlockRealm, out RealmRow realm) && _realms.Order >= realm.order;
        }

        public int RealmOrder(BossRow boss)
        {
            if (boss == null || string.IsNullOrEmpty(boss.unlockRealm)) return 0;
            return _configs.Realms.TryGet(boss.unlockRealm, out RealmRow realm) ? realm.order : 0;
        }

        /// <summary>能否挑战：已解锁且该阶还有次数（阶与阶之间互不共享）。</summary>
        public bool CanChallenge(BossRow boss) => boss != null && IsUnlocked(boss) && AttemptsLeft(boss) > 0;

        public double EstimateSeconds(BossRow boss)
        {
            BattleOutcome preview = BattleSystem.Resolve(_stats.CombatPower, boss);
            return preview.TimeToKill;
        }

        /// <summary>
        /// 该 Boss 一次胜利的固定灵石奖励（UI 显示与实际发放同一口径）。
        /// 2026-12-06 起秘境不再按「当前秒产 × 时间当量」动态定价：次数每分钟恢复，
        /// 动态定价会把产出放大到远超洞府收益，故改为按境界曲线配置的固定值。
        /// </summary>
        public BigNumber GetReward(BossRow boss)
        {
            if (boss == null) return BigNumber.Zero;
            return new BigNumber(boss.rewardCount).Rounded();
        }

        /// <summary>最近一次挑战的实发奖励（UI 结算弹窗用）。</summary>
        public BigNumber LastReward { get; private set; }

        /// <summary>挑战：只消耗该阶一次次数；该阶用完返回 null，其它阶不受影响。</summary>
        public BattleOutcome? Challenge(BossRow boss)
        {
            if (boss == null) return null;

            RefreshAttempts(DateTime.UtcNow.Ticks);
            SecretAttemptEntry entry = FindEntry(boss);
            if (entry == null || AttemptsLeft(boss) <= 0) return null;

            entry.used++;
            if (AttemptsLeft(boss) <= 0) entry.lastRecoverUtcTicks = DateTime.UtcNow.Ticks;

            BattleOutcome outcome = BattleSystem.Resolve(_stats.CombatPower, boss);

            LastReward = BigNumber.Zero;
            if (outcome.Victory)
            {
                BigNumber reward = GetReward(boss);
                LastReward = reward;
                if (!reward.IsZero && !string.IsNullOrEmpty(boss.rewardId))
                    _currencies.Add(boss.rewardId, reward);
            }

            return outcome;
        }

        /// <summary>补秘境次数（奇遇「秘境裂隙」）：各阶各回 count 次，不超过每阶上限。</summary>
        public void AddAttempts(int count)
        {
            if (count <= 0 || _run.secretAttempts == null) return;

            RefreshAttempts(DateTime.UtcNow.Ticks);
            foreach (SecretAttemptEntry entry in _run.secretAttempts)
            {
                if (entry == null) continue;
                entry.used = Math.Max(0, entry.used - count);
                if (entry.used <= 0) entry.lastRecoverUtcTicks = DateTime.UtcNow.Ticks;
            }
        }

        /// <summary>飞升重置：所有阶次数回满、恢复计时归零。</summary>
        public void ResetForAscension(long nowUtcTicks)
        {
            if (_run.secretAttempts != null)
            {
                foreach (SecretAttemptEntry entry in _run.secretAttempts)
                {
                    if (entry == null) continue;
                    entry.used = 0;
                    entry.lastRecoverUtcTicks = nowUtcTicks;
                }
            }

            _run.secretAttemptsUsed = 0;
            _run.secretLastRecoverUtcTicks = nowUtcTicks;
        }
    }
    /// <summary>
    /// 镇妖塔：无限层，层数越高血量越高；每 5 层给永久战力加成。
    /// 「扫荡」按已通关最高层的奖励快速结算，省去重复点挑战。
    /// </summary>
    public sealed class TowerSystem
    {
        readonly GameConfigs _configs;
        readonly TowerRow _config;
        readonly RunData _run;
        readonly CurrencySystem _currencies;
        readonly GameStats _stats;

        public TowerSystem(GameConfigs configs, RunData run, CurrencySystem currencies, GameStats stats)
        {
            _configs = configs ?? throw new ArgumentNullException(nameof(configs));
            _config = configs.Towers.Get("tower_main");
            _run = run ?? throw new ArgumentNullException(nameof(run));
            _currencies = currencies ?? throw new ArgumentNullException(nameof(currencies));
            _stats = stats ?? throw new ArgumentNullException(nameof(stats));
        }

        /// <summary>扫荡限次的时钟源（测试可替换，默认系统 UTC 时间）。</summary>
        public Func<DateTime> UtcNowSource { get; set; }

        DateTime NowUtc => UtcNowSource != null ? UtcNowSource() : DateTime.UtcNow;

        public int ClearedFloor => Math.Max(0, _run.towerFloor);

        public int CurrentFloor => ClearedFloor + 1;

        /// <summary>永久战力加成（每 milestoneStep 层 +milestoneBonusPercent）。</summary>
        public double MilestoneBonusPercent
        {
            get
            {
                int step = _config.milestoneStep > 0 ? _config.milestoneStep : 5;
                return (ClearedFloor / step) * _config.milestoneBonusPercent;
            }
        }

        // ---------------- 快照口径（批次⑥ P1-2：塔跟人走） ----------------

        /// <summary>血量/奖励参考的滞后层数（GameConfig.towerSnapshotLag，未配置按 5）。</summary>
        public int SnapshotLag
        {
            get
            {
                int lag = _configs.Settings.towerSnapshotLag;
                return lag > 0 ? lag : 5;
            }
        }

        /// <summary>血量 = 参考战力 × 该倍率（GameConfig.towerSnapshotHpRatio，未配置按 1.2）。</summary>
        public double SnapshotHpRatio
        {
            get
            {
                double ratio = _configs.Settings.towerSnapshotHpRatio;
                return ratio > 0 ? ratio : 1.2;
            }
        }

        /// <summary>奖励 = 参考战力 × 该倍率（GameConfig.towerSnapshotRewardRatio，未配置按 0.3）。</summary>
        public double SnapshotRewardRatio
        {
            get
            {
                double ratio = _configs.Settings.towerSnapshotRewardRatio;
                return ratio > 0 ? ratio : 0.3;
            }
        }

        /// <summary>floor 层的参考战力：lag 层前清关时记录的战力；开局前几层没有历史时用当前战力兜底。</summary>
        double ReferencePower(int floor)
        {
            int snapshotIndex = floor - 1 - SnapshotLag;
            if (snapshotIndex >= 0 && _run.towerPowerLog != null && snapshotIndex < _run.towerPowerLog.Count)
                return _run.towerPowerLog[snapshotIndex];

            return _stats.CombatPower.ToDouble();
        }

        /// <summary>按层数生成一个 Boss（快照口径）：血量/奖励都从「玩家 5 层前战力快照」推算，塔跟人走。</summary>
        public BossRow BuildBoss(int floor)
        {
            double reference = ReferencePower(floor);

            return new BossRow
            {
                id = "tower_" + floor,
                name = $"镇妖塔 {floor} 层",
                kind = BossKind.Tower,
                hpBase = reference * SnapshotHpRatio,
                hpGrowth = 1,
                timeLimitSeconds = _config.timeLimitSeconds,
                rewardId = CurrencyIds.SpiritStone,
                rewardCount = reference * SnapshotRewardRatio
            };
        }

        /// <summary>预估击杀时间（UI 显示"能不能打"）。</summary>
        public double EstimateSeconds()
        {
            BattleOutcome preview = BattleSystem.Resolve(_stats.CombatPower, BuildBoss(CurrentFloor));
            return preview.TimeToKill;
        }

        /// <summary>当前层现在能不能打赢（主界面红点、按钮提示用）。</summary>
        public bool CanWinCurrentFloor
        {
            get
            {
                BossRow boss = BuildBoss(CurrentFloor);
                return EstimateSeconds() <= boss.timeLimitSeconds;
            }
        }

        /// <summary>最近一次挑战掉落的里程碑宝箱（灵石部分，UI 结算弹窗用；无宝箱为 0）。</summary>
        public BigNumber LastChestReward { get; private set; }

        /// <summary>每日挑战次数上限（GameConfig.towerDailyChallenges，批次⑥防洪闸；未配置按 20）。</summary>
        public int DailyChallengeLimit
        {
            get
            {
                int limit = _configs.Settings.towerDailyChallenges;
                return limit > 0 ? limit : 20;
            }
        }

        /// <summary>今天还能挑战几次（跨 UTC 日自动清零）。</summary>
        public int ChallengesLeftToday
        {
            get
            {
                RefreshChallengeDay();
                return Math.Max(0, DailyChallengeLimit - _run.towerChallengeCountToday);
            }
        }

        public bool CanChallenge => ChallengesLeftToday > 0;

        void RefreshChallengeDay()
        {
            string today = NowUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (_run.towerChallengeDayUtc != today)
            {
                _run.towerChallengeDayUtc = today;
                _run.towerChallengeCountToday = 0;
            }
        }

        /// <summary>
        /// 挑战当前层：胜利则层数 +1、记录战力快照并发奖励；跨过 10 层整点发里程碑宝箱。
        /// 每日限 towerDailyChallenges 次（快照奖励是战力换算的大额阀门，必须限流防复利钞机）。
        /// 次数用完返回 null。
        /// </summary>
        public BattleOutcome? Challenge()
        {
            RefreshChallengeDay();
            if (_run.towerChallengeCountToday >= DailyChallengeLimit) return null;

            BossRow boss = BuildBoss(CurrentFloor);
            BattleOutcome outcome = BattleSystem.Resolve(_stats.CombatPower, boss);

            LastChestReward = BigNumber.Zero;

            if (outcome.Victory)
            {
                // 记录本层战力快照：lag 层之后的血量/奖励都从它推算（塔跟人走）
                int index = CurrentFloor - 1;
                if (_run.towerPowerLog == null) _run.towerPowerLog = new List<double>();
                while (_run.towerPowerLog.Count <= index) _run.towerPowerLog.Add(0);
                _run.towerPowerLog[index] = _stats.CombatPower.ToDouble();

                _run.towerFloor = CurrentFloor;
                _run.towerChallengeCountToday++;

                BigNumber reward = new BigNumber(boss.rewardCount).Rounded(); // 快照奖励 = 战力 × 倍率，取整后入账
                _currencies.Add(boss.rewardId, reward);

                GrantChestIfMilestone(reward);
            }

            return outcome;
        }

        /// <summary>每 10 层一次性宝箱：灵石（当层奖励 ×3）。</summary>
        void GrantChestIfMilestone(BigNumber floorReward)
        {
            if (ClearedFloor <= 0 || ClearedFloor % 10 != 0) return;
            if (ClearedFloor <= _run.towerChestClaimedFloor) return;

            _run.towerChestClaimedFloor = ClearedFloor;

            LastChestReward = floorReward * 3;
            _currencies.Add(CurrencyIds.SpiritStone, LastChestReward);
        }

        /// <summary>每日扫荡上限（GameConfig.towerSweepsPerDay，批次③-3；未配置按 3 兜底）。</summary>
        public int SweepsPerDay
        {
            get
            {
                int limit = _configs.Settings.towerSweepsPerDay;
                return limit > 0 ? limit : 3;
            }
        }

        /// <summary>今天还剩几次扫荡（跨 UTC 日自动清零）。</summary>
        public int SweepsLeftToday
        {
            get
            {
                RefreshSweepDay();
                return Math.Max(0, SweepsPerDay - _run.towerSweepCountToday);
            }
        }

        void RefreshSweepDay()
        {
            string today = NowUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (_run.towerSweepDayUtc != today)
            {
                _run.towerSweepDayUtc = today;
                _run.towerSweepCountToday = 0;
            }
        }

        public bool CanSweep => ClearedFloor > 0 && SweepsLeftToday > 0;

        /// <summary>扫荡已通关最高层：直接发该层奖励；每日限 towerSweepsPerDay 次，超限返回 0。</summary>
        public BigNumber Sweep()
        {
            if (!CanSweep) return BigNumber.Zero;

            RefreshSweepDay();
            _run.towerSweepCountToday++;

            BossRow boss = BuildBoss(ClearedFloor);
            var reward = new BigNumber(boss.rewardCount).Rounded();
            _currencies.Add(CurrencyIds.SpiritStone, reward);
            return reward;
        }

        /// <summary>飞升重置：层数归零、战力快照清空、里程碑回退，塔从第 1 层重新爬。</summary>
        public void ResetForAscension()
        {
            _run.towerFloor = 0;
            _run.towerPowerLog?.Clear();
            _run.towerChestClaimedFloor = 0;
            _run.towerChallengeCountToday = 0;
            _run.towerSweepCountToday = 0;
            _run.towerChallengeDayUtc = string.Empty;
            _run.towerSweepDayUtc = string.Empty;
        }
    }
}
