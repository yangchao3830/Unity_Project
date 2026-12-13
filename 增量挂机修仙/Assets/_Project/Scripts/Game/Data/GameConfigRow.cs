using System;

namespace Game.Data
{
    /// <summary>
    /// 全局配置行（整张表只有一行，id 固定为 "default"）。
    /// 表源：ConfigSource/Export/GameConfig.csv
    /// 这些值是「改了就影响手感」的参数，必须能不改代码调整。
    /// </summary>
    [Serializable]
    public class GameConfigRow
    {
        public string id;

        /// <summary>离线收益上限（小时）。默认 8 小时，可被道具/境界放大。</summary>
        public double offlineCapHours;

        /// <summary>
        /// 离线收益效率（1 = 100%）。离线按「在线自动秒产 × 该值」结算，修为与灵石同比例；
        /// 2026-12-06 起由 100% 下调为 50%，避免离线收益过高；&lt;= 0 视为关闭离线收益。
        /// </summary>
        public double offlineEfficiencyPercent;

        /// <summary>自动存档间隔（秒）。WebGL 上太频繁会影响性能。</summary>
        public double autoSaveIntervalSeconds;

        /// <summary>
        /// 全局修为秒产倍率（1 = 按境界表原值，≤0 按 1 兜底）。
        /// 实际基础秒产 = Realm.baseCultivationPerSec × 该值，功法/天赋/洞府加成在此之上叠加。
        /// </summary>
        public double startCultivationPerSec;

        /// <summary>开局基础灵石产出（每秒）。</summary>
        public double startSpiritStonePerSec;

        /// <summary>飞升所需最低累计获得修为（本轮）；0 表示按公式计算。</summary>
        public double ascensionRequirement;

        /// <summary>秘境次数上限（恢复制，不再按天重置）。</summary>
        public int secretMaxAttempts;

        /// <summary>秘境次数每多少分钟恢复 1 次。</summary>
        public double secretRecoverMinutes;

        /// <summary>奇遇自动出现的间隔（秒）。改成 0 或负数则用 90 秒兜底。</summary>
        public double encounterIntervalSeconds;

        /// <summary>手动「感应机缘」的冷却（秒），避免玩家反复点。</summary>
        public double encounterManualCooldownSeconds;

        /// <summary>奇遇保底阈值：连续这么多次没出珍品（rarity ≥ 3），下一次必出珍品；0 = 关闭保底。</summary>
        public int encounterPityRare;

        // ---------------- 境界体系：大境界 × 小境界 ----------------

        /// <summary>
        /// 小境界段数的全局默认值（仅当 Realm.csv 的 subLevelCount 填 0 时生效）。
        /// 现在按境界单独配：炼气 13 层、其余初/中/后期/大圆满、大乘不细分。
        /// </summary>
        public int subLevelCount;

        /// <summary>从第 1 层升到满层的总消耗，占「大境界突破门槛」的比例（0.8 = 80%）。</summary>
        public double subCostTotalRatio;

        /// <summary>小境界每层消耗的成长系数（&gt;1 表示越往上越贵）。</summary>
        public double subCostGrowth;

        /// <summary>小境界突破的基础成功率（第 1 层 → 第 2 层）。</summary>
        public double subBreakthroughBaseChance;

        /// <summary>每往上一层，成功率下降多少（0.03 = 每层 -3%）。</summary>
        public double subBreakthroughChanceStep;

        /// <summary>成功率下限（再难也不低于这个值）。</summary>
        public double subBreakthroughMinChance;

        /// <summary>成功率上限（筑基丹叠满也不会超过这个值，设计稿是 95%）。</summary>
        public double subBreakthroughMaxChance;

        /// <summary>小境界突破失败时损失的消耗比例（0.3 = 损失 30%，返还 70%）。</summary>
        public double subBreakthroughFailLoss;

        /// <summary>飞升所需最低大境界序号（0 表示不限）；设计稿是化神圆满（第 5 境）。</summary>
        public int ascensionMinRealmOrder;

        /// <summary>
        /// 全程自动进阶总开关（2026-11-24 起）：&gt;0 时修为攒够就自动升层/进大境界（必成、静默、无战斗），
        /// ≤0 时禁用，回归手动突破 + 判率 + 渡劫战斗流程。默认 1 = 开。
        /// </summary>
        public int autoSubLevelMaxOrder;

        // ---------------- 战斗与飞升：原代码硬编码常量，进表可调（M1 数值止血） ----------------

        /// <summary>战力 = 实际修为秒产 × 该系数。战力接在经济线上，功法/天赋对秒产的投资直接转化为战力。</summary>
        public double combatPowerPerCultivation;

        /// <summary>多少累计获得修为换 1 点天赋点（飞升奖励 = floor(累计获得修为 / 该值)）。</summary>
        public double ascensionPeakPerPoint;

        /// <summary>灵石飞升后保留的比例（0.1 = 保留 10%）。</summary>
        public double ascensionKeptStoneRatio;

        /// <summary>大境界渡劫失败时损失的修为比例（0.3 = 损失 30%，保留 70%）。</summary>
        public double breakthroughFailurePenalty;

        // ---------------- P0 批次：进阶波形 + 保底参数进表 ----------------

        /// <summary>灵气余韵持续秒数：进阶瞬间秒产 ×multiplier，在此时长内线性衰减回 ×1（0 = 关闭）。</summary>
        public double lingQiEchoSeconds;

        /// <summary>灵气余韵起始倍率（2 = 进阶瞬间秒产 ×2，随 lingQiEchoSeconds 渐衰回 ×1）。</summary>
        public double lingQiEchoMultiplier;

        /// <summary>小境界连败多少次后下一次必成（E2 进表，原 GameSession 硬编码 2）。</summary>
        public int subBreakthroughGuaranteeAfterFails;

        /// <summary>每多连败一次，失败返还多返的比例（E2 进表，原硬编码 0.15）。</summary>
        public double subBreakthroughKeepEscalationPerFail;

        /// <summary>镇妖塔每日扫荡上限（批次③-3）；未配置时按 3 兜底。</summary>
        public int towerSweepsPerDay;

        /// <summary>洞府扩建每档的灵脉扩容幅度（0.2 = +20% 灵石产出，批次⑤ P1-1；2026-12-05 修正为灵石产出加成）；未配置时按 0.2 兜底。</summary>
        public double caveExpansionBonusPercent;

        // ---------------- 批次⑥：镇妖塔快照口径 + 天劫疗伤 ----------------

        /// <summary>塔血量/奖励参考的滞后层数（血量/奖励 = 5 层前战力快照推算）；未配置按 5。</summary>
        public int towerSnapshotLag;

        /// <summary>塔血量 = 参考战力 × 该倍率；未配置按 1.2。</summary>
        public double towerSnapshotHpRatio;

        /// <summary>塔奖励 = 参考战力 × 该倍率（快照化防无限钞机）；未配置按 0.3。</summary>
        public double towerSnapshotRewardRatio;

        /// <summary>渡劫失败后的疗伤冷却秒数（期内不能再渡劫）；未配置按 60。</summary>
        public double tribulationRecoverySeconds;

        /// <summary>镇妖塔每日挑战（胜利）次数上限（批次⑥防洪闸：快照奖励是战力换算大额阀门）；未配置按 20。</summary>
        public int towerDailyChallenges;

        // ---------------- 坊市（Docs/09_坊市模块设计方案，2026-12-04） ----------------

        /// <summary>每条商品货架的槽位数；未配置按 5。</summary>
        public int marketStockSlots;

        /// <summary>免费刷新间隔（分钟）；未配置按 30。</summary>
        public double marketFreeRefreshMinutes;

        /// <summary>手动刷新费 = 当前境界突破成本 × 此值 × 成长^连刷次数；未配置按 0.01。</summary>
        public double marketRefreshCostRealmRatio;

        /// <summary>手动刷新连刷费用成长系数；未配置按 1.6。</summary>
        public double marketRefreshCostGrowth;

        /// <summary>连刷费用封顶（×基础费的倍数）；未配置按 8。</summary>
        public double marketRefreshCostCapMultiplier;

        /// <summary>随机丹药槽溢价下限（×炼制价）；未配置按 1.5。</summary>
        public double marketPillPriceRatioMin;

        /// <summary>随机丹药槽溢价上限（×炼制价）；未配置按 2.5。</summary>
        public double marketPillPriceRatioMax;

        /// <summary>
        /// 灵石→修为三档：收益占「当前大境界突破修为需求」的比例 / 价格占突破灵石成本比例 / 冷却分钟（小额无冷却）。
        /// 收益按需求比例而非秒产×秒数，跨境界占比恒定；原 seconds 字段已废弃（2026-12-12 平滑改版）。
        /// </summary>
        public double marketConvertSmallGainRatio;
        public double marketConvertSmallCostRatio;
        public double marketConvertSmallCooldownMinutes;
        public double marketConvertMidGainRatio;
        public double marketConvertMidCostRatio;
        public double marketConvertMidCooldownMinutes;
        public double marketConvertLargeGainRatio;
        public double marketConvertLargeCostRatio;
        public double marketConvertLargeCooldownMinutes;

        /// <summary>摸奖单抽价按境界查表（; 分隔，按境界序号取用；炼气 128 = 主力丹坊市价×0.4）。</summary>
        public string marketGachaCostByRealm;

        /// <summary>成品法宝定价按品级查表（; 分隔 4 档 凡/上/珍/仙）。</summary>
        public string marketArtifactPriceByTier;

        /// <summary>品质权重按境界：境界组用 | 分隔，组内 4 档用 ; 分隔（凡;上;珍;仙）。</summary>
        public string marketQualityWeightsByRealm;

        /// <summary>摸奖类别权重：灵石返现 / 丹药 / 成品法宝 / 大奖。</summary>
        public int marketGachaWeightStone;
        public int marketGachaWeightPill;
        public int marketGachaWeightArtifact;
        public int marketGachaWeightJackpot;

        /// <summary>连续 N 抽未出上品功法 → 本抽固定一本上品（蓝）功法（0 = 关闭）。</summary>
        public int marketGachaPityRare;

        /// <summary>累计 N 抽未出成品法宝 → 本抽必出（0 = 关闭）。</summary>
        public int marketGachaPityArtifact;

        /// <summary>灵石返现占单抽价比例；未配置按 0.4。</summary>
        public double marketGachaStoneRefundRatio;

        // ---------------- 法宝融合（设计 §4.4） ----------------

        /// <summary>法宝融合幸运值：每条附生判定失败为该主法宝累积的百分点（0 = 关闭保底）。</summary>
        public int artifactFusePityPercent;

        // ---------------- 秘境掉落（2026-12-06 改版） ----------------

        /// <summary>秘境胜利后掉草药的权重（0.4 = 40%）；未配置或 ≤0 按 0.4。</summary>
        public double secretHerbDropChance;

        /// <summary>秘境胜利后掉功法的权重（0.25 = 25%）；未配置或 ≤0 按 0.25。</summary>
        public double secretSkillDropChance;

        /// <summary>秘境胜利后掉法宝的权重（0.25 = 25%）；未配置或 ≤0 按 0.25。
        /// 三项之和不足 1 的部分为「只掉灵石」。</summary>
        public double secretArtifactDropChance;

        /// <summary>秘境功法/法宝品质权重按 Boss 境界阶序：境界组用 | 分隔，组内 4 档用 ; 分隔（凡;上;珍;仙）；
        /// 未配置按代码内置的 8 行表。</summary>
        public string secretDropQualityWeightsByRealm;

        // ---------------- 修炼图鉴随机兑换 ----------------

        /// <summary>随机兑换单次花费（天赋点）；未配置按 150。</summary>
        public double ascensionCodexDrawCost;

        /// <summary>抽到已收录图鉴时的返还比例（×单次花费）；未配置按 0.4。</summary>
        public double ascensionCodexDrawRefundRatio;
    }
}
