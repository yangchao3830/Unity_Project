namespace Game.Core
{
    /// <summary>
    /// 小境界突破结算完成（无论成败）。
    /// 用途：弹出成功/失败提示、播特效、埋点。战斗渡劫用的是 BattleFinished，两者不要混。
    /// </summary>
    public readonly struct SubBreakthroughFinished
    {
        public readonly bool Success;

        /// <summary>本次判定实际使用的成功率（已含丹药加成，0~1）。</summary>
        public readonly double Chance;

        public SubBreakthroughFinished(bool success, double chance)
        {
            Success = success;
            Chance = chance;
        }
    }
}
