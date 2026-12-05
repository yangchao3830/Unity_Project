namespace Game.Framework.Core
{
    /// <summary>
    /// 可被 GameApp 统一驱动生命周期的服务（时间系统、存档、平台层、玩法系统…）。
    /// 约定：
    /// 1. InitOrder 越小越先初始化，同一数值时按注册顺序；
    /// 2. Initialize 里只做「依赖注入 + 注册事件」，不要开始产出数值（那是 Tick 的事）；
    /// 3. Shutdown 必须能承受「Initialize 只执行了一半」的情况，不要依赖初始化完成。
    /// </summary>
    public interface IService
    {
        /// <summary>初始化顺序，小的先初始化。</summary>
        int InitOrder { get; }

        /// <summary>初始化。异常会中断整体启动流程，用于尽早暴露注册/配置问题。</summary>
        void Initialize(GameApp app);

        /// <summary>销毁（按初始化的反序调用）。</summary>
        void Shutdown();
    }
}
