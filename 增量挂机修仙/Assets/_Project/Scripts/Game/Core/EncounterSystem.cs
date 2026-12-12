using System;
using System.Collections.Generic;
using Game.Data;
using Game.Framework.Core;

namespace Game.Core
{
    /// <summary>奇遇出现事件：UI 收到后弹窗询问玩家。</summary>
    public readonly struct EncounterOffered
    {
        public readonly EncounterRow Row;

        public EncounterOffered(EncounterRow row)
        {
            Row = row;
        }
    }

    /// <summary>
    /// 奇遇系统：按间隔随机抽一条「机缘」丢给玩家，接受就立刻结算，拒绝就进冷却。
    ///
    /// 这个类只管「什么时候给、给哪条、冷却多久、有没有选项」；
    /// 效果怎么结算在 GameSession.AcceptEncounter / AcceptEncounterOption 里
    /// （和任务计数一样，业务写在一处，UI 不碰规则）。
    ///
    /// 冷却、待处理与保底计数都是运行时状态，不写存档：关掉游戏再打开，奇遇从零开始计时，
    /// 避免"攒着不领多份奖励"的存档漏洞。
    /// </summary>
    public sealed class EncounterSystem
    {
        public const double DefaultIntervalSeconds = 90;
        public const double DefaultManualCooldownSeconds = 60;

        /// <summary>保底阈值兜底：连续这么多次没出珍品，下一次必出珍品。</summary>
        public const int DefaultPityThreshold = 10;

        readonly GameConfigs _configs;
        readonly RealmSystem _realms;
        readonly IEventBus _events;
        readonly Random _random;

        /// <summary>本轮存档（事件链进度落在这里；null 时链进度仅本次运行有效）。</summary>
        readonly RunData _run;
        readonly Dictionary<string, double> _cooldowns = new Dictionary<string, double>(StringComparer.Ordinal);
        readonly List<string> _cooldownKeys = new List<string>(8);

        double _timer;
        double _manualCooldown;
        int _pityCounter;

        public EncounterSystem(GameConfigs configs, RealmSystem realms, IEventBus events = null, Random random = null, RunData run = null)
        {
            _configs = configs ?? throw new ArgumentNullException(nameof(configs));
            _realms = realms ?? throw new ArgumentNullException(nameof(realms));
            _events = events;
            _random = random ?? new Random(unchecked(Environment.TickCount));
            _run = run;

            PendingOptions = Array.Empty<EncounterOptionRow>();
            PityThreshold = configs.Settings.encounterPityRare > 0
                ? configs.Settings.encounterPityRare
                : DefaultPityThreshold;
        }

        /// <summary>当前正在等待玩家选择的奇遇，没有则为 null（同一时间只给一条）。</summary>
        public EncounterRow Pending { get; private set; }

        /// <summary>当前奇遇的选项（按 order 升序）；没有选项时为空列表（退回二选一）。</summary>
        public IReadOnlyList<EncounterOptionRow> PendingOptions { get; private set; }

        public bool HasPending => Pending != null;

        public bool HasPendingOptions => PendingOptions != null && PendingOptions.Count > 0;

        /// <summary>自动出现间隔（秒）。配置缺失或非法时用 90 秒兜底。</summary>
        public double Interval
        {
            get
            {
                double value = _configs.Settings.encounterIntervalSeconds;
                return value > 0 ? value : DefaultIntervalSeconds;
            }
        }

        /// <summary>手动「感应机缘」的冷却（秒）。</summary>
        public double ManualCooldownSeconds
        {
            get
            {
                double value = _configs.Settings.encounterManualCooldownSeconds;
                return value > 0 ? value : DefaultManualCooldownSeconds;
            }
        }

        /// <summary>保底阈值：连续这么多次没出珍品（rarity ≥ 3），下一次必出珍品。0 = 关闭保底。</summary>
        public int PityThreshold { get; set; }

        /// <summary>当前保底计数（距上次珍品的抽取次数）。</summary>
        public int PityCounter => _pityCounter;

        /// <summary>距下一次自动出现还有多久（UI 倒计时）。</summary>
        public double SecondsToNext => Pending != null ? 0 : Math.Max(0, Interval - _timer);

        /// <summary>距可以再手动感应还有多久。</summary>
        public double SecondsToManual => Math.Max(0, _manualCooldown);

        // ---------------- 推进 ----------------

        /// <summary>推进时间。到点且没有待处理的奇遇时，随机抛一条出去（并发布 EncounterOffered）。</summary>
        public void Tick(double deltaSeconds)
        {
            if (deltaSeconds <= 0) return;

            if (_manualCooldown > 0)
            {
                _manualCooldown -= deltaSeconds;
                if (_manualCooldown < 0) _manualCooldown = 0;
            }

            TickCooldowns(deltaSeconds);

            if (Pending != null) return; // 一次只给一条，等玩家处理完再计时

            _timer += deltaSeconds;
            if (_timer < Interval) return;

            _timer = 0;
            Offer(PickWeighted());
        }

        /// <summary>手动感应指定奇遇（调试 / 测试用）。受手动冷却与条目冷却限制。</summary>
        public bool TryTrigger(string encounterId)
        {
            if (Pending != null || _manualCooldown > 0) return false;
            if (!_configs.Encounters.TryGet(encounterId, out EncounterRow row)) return false;
            if (!IsUnlocked(row) || IsCoolingDown(row)) return false;

            _manualCooldown = ManualCooldownSeconds;
            Offer(row);
            return true;
        }

        /// <summary>
        /// 手动感应（奇遇面板的「感应」按钮）：随机从当前池抽一条机缘，不指定条目。
        /// 与自动触发共用权重与保底，受「一次只给一条」与手动冷却限制。
        /// 面板不再提供定向触发，想复现某条只能等它自己再来。
        /// </summary>
        public bool TryTriggerRandom()
        {
            if (Pending != null || _manualCooldown > 0) return false;

            EncounterRow row = PickWeighted();
            if (row == null) return false;

            _manualCooldown = ManualCooldownSeconds;
            Offer(row);
            return true;
        }

        /// <summary>
        /// 境界突破必出：进境瞬间强制抛一条当前池的机缘（忽略自动间隔，仍受「一次只给一条」限制）。
        /// 由 GameSession.AdvanceRealmSilently 调用，让玩家跨境界立刻感知到新池内容。
        /// </summary>
        public bool OfferGuaranteed()
        {
            if (Pending != null) return false;

            EncounterRow row = PickWeighted();
            if (row == null) return false;

            Offer(row);
            return true;
        }

        /// <summary>
        /// 玩家接受了当前奇遇：记录事件链进度 → 消耗（上冷却）→ 立即抛下一环。
        /// 拒绝走 Consume()（不推进链、不抛下一环）。
        /// </summary>
        public void OnAccepted()
        {
            EncounterRow row = Pending;
            if (row == null) return;

            if (!string.IsNullOrEmpty(row.chainId) && row.chainStep > 0)
                SetChainProgress(row.chainId, Math.Max(GetChainProgress(row.chainId), row.chainStep));

            Consume();

            if (!string.IsNullOrEmpty(row.chainId)) OfferNextChainStep(row);
        }

        /// <summary>该奇遇是否属于事件链。</summary>
        public static bool HasChain(EncounterRow row) => row != null && !string.IsNullOrEmpty(row.chainId);

        /// <summary>事件链已完成的最大步数（0 = 尚未开始）。</summary>
        public int GetChainProgress(string chainId)
        {
            if (_run?.encounterChainProgress == null || string.IsNullOrEmpty(chainId)) return 0;

            foreach (CounterEntry entry in _run.encounterChainProgress)
            {
                if (entry != null && entry.id == chainId) return entry.value;
            }
            return 0;
        }

        /// <summary>链门控：只有「上一步已完成」的这一环可抽/可显示；已完成与未到的环都退场。</summary>
        public bool IsChainAvailable(EncounterRow row)
        {
            if (row == null || string.IsNullOrEmpty(row.chainId)) return true;

            int step = row.chainStep > 0 ? row.chainStep : 1;
            return GetChainProgress(row.chainId) == step - 1;
        }

        void SetChainProgress(string chainId, int step)
        {
            if (_run == null || string.IsNullOrEmpty(chainId) || step <= 0) return;

            _run.encounterChainProgress ??= new List<CounterEntry>();

            foreach (CounterEntry entry in _run.encounterChainProgress)
            {
                if (entry != null && entry.id == chainId)
                {
                    if (step > entry.value) entry.value = step;
                    return;
                }
            }

            _run.encounterChainProgress.Add(new CounterEntry { id = chainId, value = step });
        }

        void OfferNextChainStep(EncounterRow completed)
        {
            if (completed == null || string.IsNullOrEmpty(completed.chainId)) return;

            EncounterRow next = FindChainStep(completed.chainId, completed.chainStep + 1);
            if (next == null || !IsUnlocked(next) || IsCoolingDown(next)) return;

            Offer(next);
        }

        EncounterRow FindChainStep(string chainId, int step)
        {
            foreach (EncounterRow row in _configs.Encounters.Rows)
            {
                if (row != null && row.chainId == chainId && row.chainStep == step) return row;
            }
            return null;
        }

        /// <summary>玩家已处理（接受或拒绝）：清掉待处理项并给这条奇遇上冷却。</summary>
        public void Consume()
        {
            EncounterRow row = Pending;
            Pending = null;
            PendingOptions = Array.Empty<EncounterOptionRow>();
            _timer = 0;

            if (row != null) _cooldowns[row.id] = Math.Max(1.0, row.cooldownSeconds);
        }

        /// <summary>飞升重置：清掉待处理奇遇、计时、保底与全部冷却，飞升后从零重新感应。</summary>
        public void ResetForAscension()
        {
            Pending = null;
            PendingOptions = Array.Empty<EncounterOptionRow>();
            _timer = 0;
            _manualCooldown = 0;
            _pityCounter = 0;
            _cooldowns.Clear();
            _run?.encounterChainProgress?.Clear();
        }

        // ---------------- 查询 ----------------

        /// <summary>当前境界池内的奇遇（面板只列这些；抽取与手动感应同用这一条门槛）。</summary>
        public List<EncounterRow> GetRows()
        {
            var rows = new List<EncounterRow>();
            foreach (EncounterRow row in _configs.Encounters.Rows)
            {
                if (IsUnlocked(row)) rows.Add(row);
            }
            return rows;
        }

        /// <summary>该奇遇配置的选项（按 order 升序）；没有选项返回空列表。</summary>
        public List<EncounterOptionRow> GetOptions(EncounterRow row)
        {
            var options = new List<EncounterOptionRow>();
            if (row == null || _configs.EncounterOptions == null) return options;

            foreach (EncounterOptionRow option in _configs.EncounterOptions.Rows)
            {
                if (option != null && option.encounterId == row.id) options.Add(option);
            }

            options.Sort((a, b) => a.order.CompareTo(b.order));
            return options;
        }

        public bool HasOptions(EncounterRow row) => GetOptions(row).Count > 0;

        /// <summary>
        /// 是否可进池/可显示：事件链门控（只有下一步）+ 境界区间
        /// （minRealmOrder ≤ 当前境界 ≤ maxRealmOrder；maxRealmOrder=0 表示永不过期）。
        /// </summary>
        public bool IsUnlocked(EncounterRow row)
            => row != null && IsChainAvailable(row) && _realms.Order >= row.minRealmOrder
               && (row.maxRealmOrder == 0 || _realms.Order <= row.maxRealmOrder);

        public bool IsCoolingDown(EncounterRow row)
            => row != null && CooldownRemaining(row) > 0;

        public double CooldownRemaining(EncounterRow row)
            => row != null && _cooldowns.TryGetValue(row.id, out double remaining) ? remaining : 0;

        /// <summary>当前可触发（已解锁且不在冷却）的奇遇数量。</summary>
        public int AvailableCount
        {
            get
            {
                int count = 0;
                foreach (EncounterRow row in _configs.Encounters.Rows)
                {
                    if (IsUnlocked(row) && !IsCoolingDown(row)) count++;
                }
                return count;
            }
        }

        /// <summary>稀有度归一化（0/非法值 → 凡品），供 UI 与保底共用。</summary>
        public static int RarityOf(EncounterRow row) => EncounterRarity.Normalize(row != null ? row.rarity : 0);

        // ---------------- 内部 ----------------

        void Offer(EncounterRow row)
        {
            if (row == null) return;

            Pending = row;
            PendingOptions = GetOptions(row);
            _timer = 0;

            // 事件链是脚本化内容，不消耗/推进随机保底
            if (string.IsNullOrEmpty(row.chainId)) UpdatePity(row);

            _events?.Publish(new EncounterOffered(row));
        }

        /// <summary>保底计数：抽到珍品以上清零，否则累加（手动感应同样计数）。</summary>
        void UpdatePity(EncounterRow row)
        {
            if (RarityOf(row) >= EncounterRarity.Rare) _pityCounter = 0;
            else _pityCounter++;
        }

        EncounterRow PickWeighted()
        {
            bool forceRare = PityThreshold > 0 && _pityCounter >= PityThreshold;

            EncounterRow picked = PickWeighted(rareOnly: forceRare);
            if (picked == null && forceRare) picked = PickWeighted(rareOnly: false);
            return picked;
        }

        EncounterRow PickWeighted(bool rareOnly)
        {
            int total = 0;
            foreach (EncounterRow row in _configs.Encounters.Rows)
            {
                if (!IsEligible(row)) continue;
                if (rareOnly && RarityOf(row) < EncounterRarity.Rare) continue;
                total += WeightOf(row);
            }
            if (total <= 0) return null;

            int roll = _random.Next(total);
            foreach (EncounterRow row in _configs.Encounters.Rows)
            {
                if (!IsEligible(row)) continue;
                if (rareOnly && RarityOf(row) < EncounterRarity.Rare) continue;

                int weight = WeightOf(row);
                if (roll < weight) return row;
                roll -= weight;
            }

            return null;
        }

        bool IsEligible(EncounterRow row) => IsUnlocked(row) && !IsCoolingDown(row);

        static int WeightOf(EncounterRow row) => row.weight > 0 ? row.weight : 1;

        void TickCooldowns(double deltaSeconds)
        {
            if (_cooldowns.Count == 0) return;

            _cooldownKeys.Clear();
            foreach (var pair in _cooldowns) _cooldownKeys.Add(pair.Key);

            for (int i = 0; i < _cooldownKeys.Count; i++)
            {
                string id = _cooldownKeys[i];
                double remaining = _cooldowns[id] - deltaSeconds;
                if (remaining <= 0) _cooldowns.Remove(id);
                else _cooldowns[id] = remaining;
            }
        }
    }
}
