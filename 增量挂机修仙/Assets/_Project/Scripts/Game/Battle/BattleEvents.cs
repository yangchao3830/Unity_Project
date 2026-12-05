namespace Game.Battle
{
    /// <summary>战斗结束事件。UI 收到后弹结算框，埋点系统收到后统计胜率。</summary>
    public readonly struct BattleFinished
    {
        public readonly BattleOutcome Outcome;

        public BattleFinished(BattleOutcome outcome)
        {
            Outcome = outcome;
        }

        public bool Victory => Outcome.Victory;
    }
}
