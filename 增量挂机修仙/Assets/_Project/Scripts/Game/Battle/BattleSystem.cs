using System;
using Game.Data;
using Game.Framework.Numbers;

namespace Game.Battle
{
    /// <summary>一场战斗的结算结果。表现层只读这里，不参与计算。</summary>
    public readonly struct BattleOutcome
    {
        public readonly string BossId;
        public readonly string BossName;
        public readonly BigNumber BossHp;
        public readonly BigNumber PlayerDps;

        /// <summary>击杀所需秒数。玩家 DPS 为 0 时是正无穷。</summary>
        public readonly double TimeToKill;

        public readonly double TimeLimit;
        public readonly bool Victory;

        public BattleOutcome(string bossId, string bossName, BigNumber bossHp, BigNumber playerDps,
            double timeToKill, double timeLimit, bool victory)
        {
            BossId = bossId;
            BossName = bossName;
            BossHp = bossHp;
            PlayerDps = playerDps;
            TimeToKill = timeToKill;
            TimeLimit = timeLimit;
            Victory = victory;
        }

        /// <summary>胜算描述，给确认弹窗用。</summary>
        public string GetChanceHint()
        {
            if (Victory) return "胜算：充足";

            if (double.IsInfinity(TimeToKill)) return "胜算：毫无反抗之力";

            double ratio = TimeToKill / Math.Max(1.0, TimeLimit);
            if (ratio <= 1.5) return "胜算：略差，建议强化后再来";
            return "胜算：不足，先提升战力";
        }
    }

    /// <summary>
    /// 战斗结算：纯计算，不做任何表现。
    ///
    /// 规则（与设计稿一致）：击杀用时 = Boss 血量 / 玩家 DPS，用时 ≤ 限时即胜利。
    /// 这样扫荡、跳过、服务端校验都能复用同一套逻辑，动画完全独立。
    /// </summary>
    public static class BattleSystem
    {
        public static BattleOutcome Resolve(BigNumber playerDps, BossRow boss)
        {
            if (boss == null) throw new ArgumentNullException(nameof(boss));

            var bossHp = new BigNumber(boss.hpBase);

            if (playerDps.IsZero || playerDps.IsNegative)
            {
                return new BattleOutcome(boss.id, boss.name, bossHp, playerDps,
                    double.PositiveInfinity, boss.timeLimitSeconds, false);
            }

            double timeToKill = (bossHp / playerDps).ToDouble();
            bool victory = timeToKill <= boss.timeLimitSeconds;

            return new BattleOutcome(boss.id, boss.name, bossHp, playerDps,
                timeToKill, boss.timeLimitSeconds, victory);
        }
    }
}
