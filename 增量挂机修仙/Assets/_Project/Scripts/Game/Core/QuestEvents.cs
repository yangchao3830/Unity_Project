using Game.Data;

namespace Game.Core
{
    /// <summary>
    /// 任务达成事件：进度首次跨过目标值（从未完成变为完成）时由 QuestSystem 发布。
    ///
    /// 只用于「提示可领取」，不携带进度快照——订阅方需要进度时另查 QuestSystem。
    /// 挂机时一次计数推进可能跨过多个目标，QuestSystem 只回调第一条，避免提示刷屏；
    /// 未展示到的达成由任务入口红点兜底。
    /// </summary>
    public readonly struct QuestAchieved
    {
        public readonly QuestRow Row;

        public QuestAchieved(QuestRow row)
        {
            Row = row;
        }
    }
}
