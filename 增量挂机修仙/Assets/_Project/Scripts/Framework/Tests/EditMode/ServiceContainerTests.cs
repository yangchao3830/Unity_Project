using System;
using System.Collections.Generic;
using Game.Framework.Core;
using NUnit.Framework;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 服务容器测试：注册/取用/重复注册/按接口取用。
    /// 容器是全部系统装配的入口，这里出问题会让业务代码出现难查的空引用。
    /// </summary>
    public class ServiceContainerTests
    {
        interface IClock
        {
            int Now { get; }
        }

        sealed class FakeClock : IClock
        {
            public int Now => 123;
        }

        [Test]
        public void RegisterAndGet_ReturnsSameInstance()
        {
            var container = new ServiceContainer();
            var clock = new FakeClock();

            container.Register(clock);

            Assert.That(container.Get<FakeClock>(), Is.SameAs(clock));
        }

        [Test]
        public void RegisterInterface_MapsByInterfaceType()
        {
            // 业务代码只依赖接口，编辑器/测试环境可替换实现
            var container = new ServiceContainer();
            IClock clock = new FakeClock();

            container.Register(clock);

            Assert.That(container.Get<IClock>().Now, Is.EqualTo(123));
            Assert.That(container.IsRegistered<IClock>(), Is.True);
            Assert.That(container.IsRegistered<FakeClock>(), Is.False, "按接口注册时不应能按实现类型取到");
        }

        [Test]
        public void RegisterDuplicate_Throws()
        {
            var container = new ServiceContainer();
            container.Register<IClock>(new FakeClock());

            // 静默覆盖会导致两个系统拿着不同实例，必须立刻报错
            Assert.Throws<InvalidOperationException>(() => container.Register<IClock>(new FakeClock()));
        }

        [Test]
        public void RegisterNull_Throws()
        {
            var container = new ServiceContainer();
            Assert.Throws<ArgumentNullException>(() => container.Register<IClock>(null));
        }

        [Test]
        public void GetMissing_Throws()
        {
            var container = new ServiceContainer();
            Assert.Throws<KeyNotFoundException>(() => container.Get<IClock>());
        }

        [Test]
        public void TryGetMissing_ReturnsFalse()
        {
            var container = new ServiceContainer();
            Assert.That(container.TryGet<IClock>(out var clock), Is.False);
            Assert.That(clock, Is.Null);
        }

        [Test]
        public void Remove_UnregistersService()
        {
            var container = new ServiceContainer();
            container.Register<IClock>(new FakeClock());

            Assert.That(container.Remove<IClock>(), Is.True);
            Assert.That(container.IsRegistered<IClock>(), Is.False);
            Assert.That(container.Remove<IClock>(), Is.False, "重复移除应返回 false");
        }

        [Test]
        public void Registered_ExposesAllServices()
        {
            var container = new ServiceContainer();
            container.Register<IClock>(new FakeClock());

            Assert.That(container.Registered.Count, Is.EqualTo(1));
        }
    }
}
