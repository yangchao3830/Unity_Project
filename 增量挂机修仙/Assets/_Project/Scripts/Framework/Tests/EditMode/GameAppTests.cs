using System;
using System.Collections.Generic;
using Game.Framework.Core;
using NUnit.Framework;

namespace Game.Framework.Tests
{
    /// <summary>
    /// GameApp 启动流程测试：初始化顺序、反序销毁、重复初始化保护、事件总线注册。
    /// 启动顺序写错会导致存档/时间系统读到空依赖，是后期最难查的一类 bug。
    ///
    /// 注意：ServiceContainer 按「注册类型」去重，所以这里每个假服务都要用不同的类，
    /// 不能用同一个类实例化多次。
    /// </summary>
    public class GameAppTests
    {
        /// <summary>记录初始化/销毁时序的假服务基类。</summary>
        abstract class RecordingServiceBase : IService
        {
            readonly string _name;
            readonly List<string> _log;

            protected RecordingServiceBase(string name, int order, List<string> log)
            {
                _name = name;
                InitOrder = order;
                _log = log;
            }

            public int InitOrder { get; }

            public bool ThrowOnInitialize { get; set; }

            public void Initialize(GameApp app)
            {
                if (ThrowOnInitialize) throw new InvalidOperationException(_name);
                _log.Add("init:" + _name);
            }

            public void Shutdown() => _log.Add("shutdown:" + _name);
        }

        sealed class ServiceFirst : RecordingServiceBase
        {
            public ServiceFirst(string name, int order, List<string> log) : base(name, order, log) { }
        }

        sealed class ServiceSecond : RecordingServiceBase
        {
            public ServiceSecond(string name, int order, List<string> log) : base(name, order, log) { }
        }

        sealed class ServiceThird : RecordingServiceBase
        {
            public ServiceThird(string name, int order, List<string> log) : base(name, order, log) { }
        }

        [Test]
        public void Initialize_RunsServicesByInitOrder()
        {
            var log = new List<string>();
            var app = new GameApp();
            // 故意乱序注册，验证排序确实由 InitOrder 决定，而不是注册顺序
            app.Register(new ServiceThird("third", 30, log));
            app.Register(new ServiceFirst("first", 10, log));
            app.Register(new ServiceSecond("second", 20, log));

            app.Initialize();

            Assert.That(log, Is.EqualTo(new[] { "init:first", "init:second", "init:third" }));
            Assert.That(app.IsInitialized, Is.True);
        }

        [Test]
        public void Shutdown_RunsServicesInReverseOrder()
        {
            var log = new List<string>();
            var app = new GameApp();
            app.Register(new ServiceFirst("a", 10, log));
            app.Register(new ServiceSecond("b", 20, log));
            app.Initialize();
            log.Clear();

            app.Shutdown();

            // 后初始化的先销毁，保证依赖不倒挂
            Assert.That(log, Is.EqualTo(new[] { "shutdown:b", "shutdown:a" }));
            Assert.That(app.IsInitialized, Is.False);
        }

        [Test]
        public void Initialize_Twice_Throws()
        {
            var log = new List<string>();
            var app = new GameApp();
            app.Register(new ServiceFirst("a", 10, log));
            app.Initialize();

            Assert.Throws<InvalidOperationException>(() => app.Initialize());
        }

        [Test]
        public void Initialize_ServiceThrows_PropagatesAndMarksNotInitialized()
        {
            var log = new List<string>();
            var app = new GameApp();
            app.Register(new ServiceFirst("ok", 10, log));
            app.Register(new ServiceSecond("boom", 20, log) { ThrowOnInitialize = true });

            Assert.Throws<InvalidOperationException>(() => app.Initialize());

            // 失败时不能标记为已初始化，否则调用方会以为环境可用
            Assert.That(app.IsInitialized, Is.False);
        }

        [Test]
        public void EventBus_IsRegisteredAsService()
        {
            var app = new GameApp();
            app.Initialize();

            Assert.That(app.Get<IEventBus>(), Is.SameAs(app.Events));
        }

        [Test]
        public void Shutdown_ClearsEventSubscriptions()
        {
            // 重新开一局时旧订阅必须清空，否则会拿到已销毁对象的回调
            var app = new GameApp();
            app.Initialize();
            int count = 0;
            app.Events.Subscribe<int>(_ => count++);

            app.Shutdown();
            app.Events.Publish(1);

            Assert.That(count, Is.EqualTo(0));
        }
    }
}
