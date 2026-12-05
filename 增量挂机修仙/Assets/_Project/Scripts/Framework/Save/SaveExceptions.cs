using System;

namespace Game.Framework.Save
{
    /// <summary>存档不存在（首次进入游戏）。调用方应该走新建存档流程。</summary>
    public sealed class SaveNotFoundException : Exception
    {
        public SaveNotFoundException(string message) : base(message) { }
    }

    /// <summary>存档内容损坏，主档与备份都读不出来。</summary>
    public sealed class SaveCorruptedException : Exception
    {
        public SaveCorruptedException(string message, Exception inner = null) : base(message, inner) { }
    }

    /// <summary>
    /// 存档版本不兼容：
    /// 1. 存档版本高于当前程序（玩家装了旧包回滚）；
    /// 2. 缺少对应版本的迁移函数。
    /// 两种情况都不能硬读，否则会把旧档写坏。
    /// </summary>
    public sealed class SaveVersionMismatchException : Exception
    {
        public SaveVersionMismatchException(string message) : base(message) { }
    }
}
