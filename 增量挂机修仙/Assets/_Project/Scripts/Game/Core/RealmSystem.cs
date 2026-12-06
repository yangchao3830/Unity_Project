using System;
using System.Collections.Generic;
using System.Globalization;
using Game.Data;
using Game.Framework.Numbers;

namespace Game.Core
{
    /// <summary>
    /// 境界系统：大境界（炼气/筑基/结丹/元婴/化神/炼虚/合体/大乘）× 小境界。
    ///
    /// 细分规则（见 Realm.csv 的 subLevelCount / subLevelNames）：
    /// - 炼气：十三层（一层…十三层）；
    /// - 筑基~合体：初期 / 中期 / 后期 / 大圆满；
    /// - 大乘：不再细分（subLevelCount = -1）。
    ///
    /// 设计稿把突破拆成两级：
    /// 1. **小境界突破**（修为够 + 成功率判定，失败只损失部分修为，不掉段）—— 走随机，靠筑基丹加成功率；
    /// 2. **大境界渡劫**（必须修满 + 修为够 + 打赢 Boss）—— 走 BattleSystem，胜负已定。
    ///
    /// 这个类只管「状态与门槛/成功率」，不掷骰子、不结算战斗：
    /// 掷骰子在 GameSession.TrySubBreakthrough，战斗在 BattleSystem。
    /// </summary>
    public sealed class RealmSystem
    {
        readonly GameConfigs _configs;
        readonly RunData _run;
        readonly List<RealmRow> _orderedRealms;
        readonly Dictionary<string, double[]> _subCostsCache;

        public RealmSystem(GameConfigs configs, RunData run)
        {
            _configs = configs ?? throw new ArgumentNullException(nameof(configs));
            _run = run ?? throw new ArgumentNullException(nameof(run));

            _orderedRealms = new List<RealmRow>(configs.Realms.Rows);
            _orderedRealms.Sort((a, b) => a.order.CompareTo(b.order));
            _subCostsCache = new Dictionary<string, double[]>();

            CurrentRealmId = string.IsNullOrEmpty(run.realmId) ? _orderedRealms[0].id : run.realmId;
            _configs.Realms.Get(CurrentRealmId); // 校验存在，配错立刻炸
            NormalizeSubLevel();
        }

        public string CurrentRealmId { get; private set; }

        public RealmRow Current => _configs.Realms.Get(CurrentRealmId);

        /// <summary>大境界序号，从 1 开始。</summary>
        public int Order => Current.order;

        // ---------------- 小境界 ----------------

        /// <summary>
        /// 当前大境界的细分段数：炼气 13、筑基~合体 3、大乘 0（不细分）。
        /// Realm.csv 填 0 时退回 GameConfig 的全局默认值；填负数表示不细分。
        /// </summary>
        public int SubLevelCount => SubLevelCountOf(Current);

        /// <summary>本大境界是否有小境界细分（大乘境没有）。</summary>
        public bool HasSubLevels => SubLevelCount > 0;

        /// <summary>当前小境界段数（1 起，已按上限夹紧）；不细分时返回 0。</summary>
        public int SubLevel
        {
            get
            {
                if (!HasSubLevels) return 0;

                int level = _run.subLevel;
                if (level < 1) return 1;
                return level > SubLevelCount ? SubLevelCount : level;
            }
        }

        public bool IsMaxSubLevel => !HasSubLevels || SubLevel >= SubLevelCount;

        /// <summary>本大境界是否算修满：修满本境，或已经是没有下一个的最高大境界。</summary>
        public bool IsRealmComplete => IsMaxSubLevel || !HasNextRealm;

        /// <summary>
        /// 界面文案：炼气七层 / 筑基中期 / 大乘境。
        /// 段名来自 Realm.csv 的 subLevelNames（初/中/后期/大圆满），留空则用「一层…十三层」。
        /// </summary>
        public string DisplayName => FormatRealm(Current, SubLevel);

        /// <summary>突破成功后要去的那一段，弹窗标题用：「炼气八层」「筑基中期」「大乘境」。</summary>
        public string NextDisplayName
        {
            get
            {
                if (HasSubLevels && !IsMaxSubLevel) return FormatRealm(Current, SubLevel + 1);

                RealmRow next = GetNextRealm();
                return next != null ? FormatRealm(next, 1) : "飞升";
            }
        }

        /// <summary>指定段数（调试/读档兼容用，会按 1~SubLevelCount 夹紧）。</summary>
        public void SetSubLevel(int level)
        {
            if (!HasSubLevels)
            {
                _run.subLevel = 1;
                return;
            }

            if (level < 1) level = 1;
            if (level > SubLevelCount) level = SubLevelCount;
            _run.subLevel = level;
        }

        public void AdvanceSubLevel()
        {
            if (!HasSubLevels || IsMaxSubLevel) return;
            _run.subLevel = SubLevel + 1;
        }

        /// <summary>
        /// 第 step 层 → step+1 层的修为消耗。
        /// 2026-11-28 起优先读 Realm.csv 的 subCosts 直配（整数序列，策划可直接维护）；
        /// 未配置时回退旧公式：权重按 subCostGrowth 等比递增，
        /// 整体归一化到「大境界门槛 × subCostTotalRatio」。
        /// </summary>
        public BigNumber GetSubStepCost(int step)
        {
            int steps = SubLevelCount - 1;
            if (steps <= 0) return BigNumber.Zero;
            if (step < 1) step = 1;
            if (step > steps) step = steps;

            double[] configured = GetConfiguredSubCosts();
            if (configured != null)
                return new BigNumber(configured[Math.Min(step - 1, configured.Length - 1)]);

            BigNumber major = GetBreakthroughRequirement();
            if (major.IsZero) return BigNumber.Zero;

            double growth = _configs.Settings.subCostGrowth > 0 ? _configs.Settings.subCostGrowth : 1.45;
            double ratio = _configs.Settings.subCostTotalRatio > 0 ? _configs.Settings.subCostTotalRatio : 0.8;

            double weightSum = 0;
            for (int i = 0; i < steps; i++) weightSum += Math.Pow(growth, i);

            double weight = Math.Pow(growth, step - 1);
            return major * (ratio * weight / weightSum);
        }

        /// <summary>
        /// 当前境界 subCosts 直配表（已解析缓存）；未配置或解析不出有效数值时返回 null，走公式回退。
        /// </summary>
        double[] GetConfiguredSubCosts()
        {
            RealmRow realm = Current;
            if (string.IsNullOrWhiteSpace(realm.subCosts)) return null;

            if (!_subCostsCache.TryGetValue(realm.id, out double[] costs))
            {
                var list = new List<double>();
                string[] parts = realm.subCosts.Split(';');
                for (int i = 0; i < parts.Length; i++)
                {
                    string raw = parts[i].Trim();
                    if (raw.Length == 0) continue;
                    if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v > 0)
                        list.Add(v);
                }

                costs = list.ToArray();
                _subCostsCache[realm.id] = costs;
            }

            return costs.Length > 0 ? costs : null;
        }

        /// <summary>当前层突破到下一层需要的修为；满层返回 0（该去渡劫了）。</summary>
        public BigNumber GetSubBreakthroughRequirement()
            => IsMaxSubLevel ? BigNumber.Zero : GetSubStepCost(SubLevel);

        /// <summary>下一步要攒多少修为：未满层 = 下一层消耗；满层 = 大境界渡劫门槛。</summary>
        public BigNumber GetNextRequirement()
            => IsMaxSubLevel ? GetBreakthroughRequirement() : GetSubStepCost(SubLevel);

        /// <summary>当前小境界突破成功率（未含丹药加成）；不细分时返回 0。</summary>
        public double GetSubBreakthroughChance()
        {
            if (!HasSubLevels) return 0;

            GameConfigRow settings = _configs.Settings;

            double baseChance = settings.subBreakthroughBaseChance > 0 ? settings.subBreakthroughBaseChance : 0.85;
            double stepDown = settings.subBreakthroughChanceStep >= 0 ? settings.subBreakthroughChanceStep : 0.03;
            double min = settings.subBreakthroughMinChance > 0 ? settings.subBreakthroughMinChance : 0.35;
            double max = MaxSubBreakthroughChance;

            double chance = baseChance - (SubLevel - 1) * stepDown;
            if (chance < min) chance = min;
            if (chance > max) chance = max;
            return chance;
        }

        /// <summary>成功率上限（筑基丹叠满也到不了 100%）。</summary>
        public double MaxSubBreakthroughChance
        {
            get
            {
                double max = _configs.Settings.subBreakthroughMaxChance;
                return max > 0 && max <= 1 ? max : 0.95;
            }
        }

        /// <summary>失败时损失的比例（0.3 = 返还 70%）。</summary>
        public double SubBreakthroughFailLoss
        {
            get
            {
                double loss = _configs.Settings.subBreakthroughFailLoss;
                if (loss < 0) return 0;
                return loss > 1 ? 1 : loss;
            }
        }

        /// <summary>
        /// [2026-11-24 起已不参与进阶判定，仅为配置兼容保留]：
        /// autoSubLevelMaxOrder 现在是 GameSession 全程自动进阶的总开关（> 0 开启，≤ 0 恢复手动突破），
        /// 不再按境界序号分档。
        /// </summary>
        public bool IsAutoSubLevel
        {
            get
            {
                int maxOrder = _configs.Settings.autoSubLevelMaxOrder;
                return maxOrder > 0 && Order <= maxOrder;
            }
        }

        // ---------------- 大境界 ----------------

        /// <summary>突破到下一大境界需要的修为。最高境界返回 0。</summary>
        public BigNumber GetBreakthroughRequirement()
        {
            RealmRow realm = Current;
            if (realm.breakthroughCostBase <= 0) return BigNumber.Zero;

            var baseCost = new BigNumber(realm.breakthroughCostBase);
            if (realm.order <= 1) return baseCost;

            return baseCost * BigNumber.Pow(new BigNumber(realm.breakthroughCostGrowth), realm.order - 1);
        }

        /// <summary>小境界突破条件：还有下一大境界、未满层、修为够。</summary>
        public bool CanAttemptSubBreakthrough(BigNumber cultivation)
        {
            if (!HasNextRealm || IsMaxSubLevel) return false;
            BigNumber requirement = GetSubBreakthroughRequirement();
            return !requirement.IsZero && cultivation >= requirement;
        }

        /// <summary>渡劫条件：本境界修满（满层，或已是最高境）+ 修为达到大境界门槛。</summary>
        public bool CanAttemptTribulation(BigNumber cultivation)
        {
            if (!IsRealmComplete) return false;
            BigNumber requirement = GetBreakthroughRequirement();
            return !requirement.IsZero && cultivation >= requirement;
        }

        /// <summary>旧接口：修为是否够渡劫（不含"是否满层"判断，内部有别的调用方）。</summary>
        public bool CanAttemptBreakthrough(BigNumber cultivation) => CanAttemptTribulation(cultivation);

        public bool HasNextRealm => GetNextRealm() != null;

        public RealmRow GetNextRealm()
        {
            int index = _orderedRealms.IndexOf(Current);
            return index >= 0 && index + 1 < _orderedRealms.Count ? _orderedRealms[index + 1] : null;
        }

        /// <summary>渡劫胜利：进入下一大境界，小境界回到第 1 层。</summary>
        public bool AdvanceToNextRealm(out RealmRow newRealm)
        {
            RealmRow next = GetNextRealm();
            if (next == null)
            {
                newRealm = null;
                return false;
            }

            CurrentRealmId = next.id;
            _run.subLevel = 1;
            newRealm = next;
            return true;
        }

        /// <summary>指定境界（读档/调试用）。小境界一并重置到第 1 层。</summary>
        public void SetRealm(string realmId)
        {
            _configs.Realms.Get(realmId);
            CurrentRealmId = realmId;
            _run.subLevel = 1;
        }

        /// <summary>回到第一个大境界（飞升重置用）。</summary>
        public void ResetToFirstRealm()
        {
            CurrentRealmId = _orderedRealms[0].id;
            _run.subLevel = 1;
        }

        /// <summary>该大境界是否解锁了某个功能（unlockFeatures 用分号分隔）。</summary>
        public bool HasFeature(string featureId)
        {
            if (string.IsNullOrEmpty(Current.unlockFeatures)) return false;
            string[] parts = Current.unlockFeatures.Split(';');
            for (int i = 0; i < parts.Length; i++)
            {
                if (string.Equals(parts[i].Trim(), featureId, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>
        /// 某功能由哪个大境界解锁（取 unlockFeatures 含它的第一个境界名）。
        /// UI 给未开放入口显示「需达到 X 境界」用；没有境界门槛时返回 null。
        /// </summary>
        public string GetFeatureUnlockRealmName(string featureId)
        {
            if (string.IsNullOrEmpty(featureId)) return null;

            for (int i = 0; i < _orderedRealms.Count; i++)
            {
                RealmRow realm = _orderedRealms[i];
                if (string.IsNullOrEmpty(realm.unlockFeatures)) continue;

                foreach (string raw in realm.unlockFeatures.Split(';'))
                {
                    if (string.Equals(raw.Trim(), featureId, StringComparison.Ordinal)) return realm.name;
                }
            }
            return null;
        }

        // ---------------- 内部 ----------------

        void NormalizeSubLevel()
        {
            if (!HasSubLevels)
            {
                _run.subLevel = 1; // 不细分的境界统一记 1，SubLevel 会返回 0
                return;
            }

            if (_run.subLevel < 1) _run.subLevel = 1;
            if (_run.subLevel > SubLevelCount) _run.subLevel = SubLevelCount;
        }

        /// <summary>某个大境界的段数（按行配置，0 时退回全局默认，负数 = 不细分）。</summary>
        int SubLevelCountOf(RealmRow realm)
        {
            if (realm == null) return 0;
            if (realm.subLevelCount < 0) return 0;
            if (realm.subLevelCount > 0) return realm.subLevelCount;

            int fallback = _configs.Settings.subLevelCount;
            return fallback > 0 ? fallback : 0;
        }

        /// <summary>大境界 + 段名的显示文案；不细分的境界用「大乘境」。</summary>
        string FormatRealm(RealmRow realm, int subLevel)
        {
            if (realm == null) return string.Empty;

            int count = SubLevelCountOf(realm);
            if (count <= 0) return realm.name + "境";

            if (subLevel < 1) subLevel = 1;
            if (subLevel > count) subLevel = count;

            return realm.name + SubLabel(realm, subLevel);
        }

        /// <summary>段名：配了 subLevelNames 用配置（初期/中期/后期/大圆满），否则用中文层数。</summary>
        static string SubLabel(RealmRow realm, int level)
        {
            if (!string.IsNullOrEmpty(realm.subLevelNames))
            {
                string[] names = realm.subLevelNames.Split(';');
                if (level >= 1 && level <= names.Length && !string.IsNullOrWhiteSpace(names[level - 1]))
                    return names[level - 1].Trim();
            }

            return LayerName(level) + "层";
        }

        /// <summary>1~13 用中文数字，超过 13 直接显示阿拉伯数字（避免长表）。</summary>
        static string LayerName(int level)
        {
            switch (level)
            {
                case 1: return "一";
                case 2: return "二";
                case 3: return "三";
                case 4: return "四";
                case 5: return "五";
                case 6: return "六";
                case 7: return "七";
                case 8: return "八";
                case 9: return "九";
                case 10: return "十";
                case 11: return "十一";
                case 12: return "十二";
                case 13: return "十三";
                default: return level.ToString();
            }
        }
    }
}
