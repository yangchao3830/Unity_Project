namespace Game.Framework.Save
{
    /// <summary>
    /// 存档迁移：把 payload 从 FromVersion 升到 FromVersion + 1。
    /// 约定：
    /// 1. 迁移函数只能读取当前版本的字段，并补齐新字段的默认值；
    /// 2. 不允许删除字段（先保留，等所有玩家都过版本了再清理）；
    /// 3. 迁移链必须连续，缺一环会在加载时报版本不匹配。
    /// </summary>
    public interface ISaveMigration
    {
        /// <summary>起始版本号。执行后存档版本变为 FromVersion + 1。</summary>
        int FromVersion { get; }

        /// <summary>输入旧 payload JSON，返回升级后的 payload JSON。</summary>
        string Migrate(string payloadJson);
    }
}
