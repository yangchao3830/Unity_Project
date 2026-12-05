using System;

namespace Game.Data
{
    /// <summary>
    /// 奇遇选项配置行。表源：ConfigSource/Export/EncounterOption.csv
    ///
    /// 一条奇遇可以带 0~N 个选项：有选项时弹窗按选项展示（每项不同代价/收益），
    /// 没选项时退回 EncounterRow 自身的 kind 效果（旧的「接受/拒绝」二选一）。
    ///
    /// 选项按 encounterId 归属到 Encounter.csv 的行，order 决定展示顺序（0 起）。
    /// 效果字段与 EncounterRow 同口径，结算统一走 GameSession.SettleEncounterEffect。
    /// </summary>
    [Serializable]
    public class EncounterOptionRow
    {
        public string id;

        /// <summary>所属奇遇 ID（Encounter.csv 的 id）。</summary>
        public string encounterId;

        /// <summary>展示顺序（升序；0 起）。</summary>
        public int order;

        /// <summary>按钮文案（如「顺势打坐」「冒险一搏」）。</summary>
        public string label;

        /// <summary>选项说明（弹窗正文里逐条展示，可空）。</summary>
        public string desc;

        /// <summary>代价货币 ID（空 = 免费）。</summary>
        public string costId;

        /// <summary>固定代价数量（costTimeSeconds &gt; 0 时被忽略）。</summary>
        public double costCount;

        /// <summary>代价的动态定价时间当量（秒）：&gt;0 时按当前秒产 × 秒数扣费。</summary>
        public double costTimeSeconds;

        /// <summary>按当前持有量百分比扣费（0.3 = 当前资源的 30%；&gt;0 时优先于固定/时间当量）。</summary>
        public double costPercent;

        /// <summary>收益效果类型，见 EncounterKinds（0 = 无收益，纯叙事/仅展示）。</summary>
        public int kind;

        /// <summary>限时加成作用的属性 ID（kind=1 用）。</summary>
        public string statId;

        /// <summary>加成方式：1加值 2百分比 3乘法 4最终乘法（kind=1 用）。</summary>
        public int effectKind;

        /// <summary>加成数值（kind=1 用）。</summary>
        public double effectValue;

        /// <summary>持续时间秒（kind=1 用）。</summary>
        public double durationSeconds;

        /// <summary>奖励 ID：kind=2/4/6 为货币/物品/功法 ID。</summary>
        public string rewardId;

        /// <summary>固定奖励数量（kind=2 且 rewardTimeSeconds &gt; 0 时被忽略）。</summary>
        public double rewardCount;

        /// <summary>动态奖励的时间当量（秒）：&gt;0 时按当前秒产 × 秒数发奖。</summary>
        public double rewardTimeSeconds;

        // ---------------- 风险 / 战斗 ----------------

        /// <summary>
        /// 成功率（0~1）：0 或 ≥1 = 不判定（必定成功，旧行为）；(0,1) 之间才掷骰，
        /// 失败不发收益、改扣 failPenalty。kind=Combat 时忽略此值（胜负由战力结算）。
        /// </summary>
        public double successChance;

        /// <summary>失败文案（空 = 用默认「付出未能收回」）。</summary>
        public string failDesc;

        /// <summary>失败惩罚的资源 ID（空 = 只损失已付代价，无额外惩罚）。</summary>
        public string failPenaltyId;

        /// <summary>失败惩罚固定数量（failPenaltyTimeSeconds &gt; 0 时被忽略）。</summary>
        public double failPenaltyCount;

        /// <summary>失败惩罚的动态时间当量（秒）：&gt;0 时按当前秒产 × 秒数扣罚。</summary>
        public double failPenaltyTimeSeconds;
    }
}
