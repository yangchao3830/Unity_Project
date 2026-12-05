using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Framework.Core
{
    /// <summary>
    /// 游戏启动入口：注册服务 → 按 InitOrder 初始化 → 退出时反序销毁。
    ///
    /// 刻意不做静态单例：由 GameBootstrap（MonoBehaviour）持有一个实例，
    /// 这样单测里可以 new 一个干净实例，不会互相污染。
    /// </summary>
    public sealed class GameApp
    {
        readonly List<IService> _initializedServices = new List<IService>(16);

        /// <summary>全局事件总线。</summary>
        public EventBus Events { get; }

        /// <summary>服务表。业务代码通过 Get&lt;T&gt;() 取依赖，禁止自己 new。</summary>
        public ServiceContainer Services { get; }

        public bool IsInitialized { get; private set; }

        public GameApp()
        {
            Events = new EventBus();
            Services = new ServiceContainer();
        }

        /// <summary>注册服务（不触发初始化），返回自身便于链式调用。</summary>
        public GameApp Register<T>(T service) where T : class
        {
            Services.Register(service);
            return this;
        }

        public T Get<T>() where T : class => Services.Get<T>();

        public bool TryGet<T>(out T service) where T : class => Services.TryGet(out service);

        /// <summary>
        /// 初始化：按 InitOrder 升序调用所有 IService。
        /// 任何一个抛异常都会立即中断并向上抛 —— 宁可启动失败，也不要带着半初始化的状态跑，
        /// 那种状态下存档/时间系统出错很难排查。
        /// </summary>
        public void Initialize()
        {
            if (IsInitialized)
                throw new InvalidOperationException("GameApp 已经初始化过，不能重复初始化");

            // 事件总线本身也注册成服务，业务侧统一从容器里取 IEventBus
            Services.Register<IEventBus>(Events);

            var ordered = new List<IService>(Services.Registered.Count);
            var registered = Services.Registered;
            for (int i = 0; i < registered.Count; i++)
            {
                if (registered[i] is IService service) ordered.Add(service);
            }

            ordered.Sort((a, b) => a.InitOrder.CompareTo(b.InitOrder));

            for (int i = 0; i < ordered.Count; i++)
            {
                ordered[i].Initialize(this);
                // 初始化成功的才记下来：中途失败时 Shutdown 只销毁已初始化的部分
                _initializedServices.Add(ordered[i]);
            }

            IsInitialized = true;
        }

        /// <summary>
        /// 反向销毁（后初始化的先销毁，保证依赖关系不倒挂）。
        /// 单个服务销毁失败不阻塞其余服务，异常记录后继续。
        /// </summary>
        public void Shutdown()
        {
            for (int i = _initializedServices.Count - 1; i >= 0; i--)
            {
                try { _initializedServices[i].Shutdown(); }
                catch (Exception e) { Debug.LogException(e); }
            }

            _initializedServices.Clear();
            Events.Clear();
            Services.Clear();
            IsInitialized = false;
        }
    }
}
