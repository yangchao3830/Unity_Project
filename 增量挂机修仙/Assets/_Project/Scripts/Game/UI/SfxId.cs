namespace Game.UI
{
    /// <summary>
    /// 游戏内一次性音效的逻辑 ID。面板与系统层只引用 ID，具体 clip 与音量放在 SfxCatalog 里，
    /// 这样加音效不用改代码、也不会把几十个 AudioClip 引用全塞进场景组件。
    /// </summary>
    public enum SfxId
    {
        None = 0,

        // UI 触感
        UiClick,
        UiBack,
        UiTab,
        UiConfirm,
        UiCancel,
        UiToggle,
        UiDrag,

        // 修炼进度
        TapGain,
        Breakthrough,
        BreakthroughSmall,
        BreakthroughFail,
        Upgrade,
        CodexUnlock,

        // 战斗
        Attack,
        MonsterHurt,
        PlayerHurt,
        BattleVictory,
        BattleDefeat,

        // 经济
        Buy,
        ActionFail,
        Sell,
        Refresh,
        GachaCommon,
        GachaRare,

        // 法宝
        ArtifactEquip,
        FuseSuccess,
        FuseFail,

        // 丹药
        PillUse,

        // 任务
        QuestClaim,
    }
}
