using System;
using Game.Framework.Core;
using NUnit.Framework;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 事件总线测试。重点守三件事：不丢订阅、退订能生效、派发过程中的订阅/退订不打乱本轮。
    /// </summary>
    public class EventBusTests
    {
        struct ValueChanged
        {
            public int Amount;
        }

        struct OtherEvent
        {
        }

        [Test]
        public void Publish_WithoutSubscribers_DoesNotThrow()
        {
            var bus = new EventBus();
            Assert.DoesNotThrow(() => bus.Publish(new ValueChanged { Amount = 1 }));
        }

        [Test]
        public void Subscribe_ReceivesEvent()
        {
            var bus = new EventBus();
            int received = 0;

            bus.Subscribe<ValueChanged>(e => received = e.Amount);
            bus.Publish(new ValueChanged { Amount = 42 });

            Assert.That(received, Is.EqualTo(42));
        }

        [Test]
        public void MultipleSubscribers_AllReceive()
        {
            var bus = new EventBus();
            int first = 0, second = 0;

            bus.Subscribe<ValueChanged>(e => first++);
            bus.Subscribe<ValueChanged>(e => second++);
            bus.Publish(default(ValueChanged));

            Assert.That(first, Is.EqualTo(1));
            Assert.That(second, Is.EqualTo(1));
        }

        [Test]
        public void DisposeSubscription_StopsReceiving()
        {
            // UI 面板关闭时靠 Dispose 自动退订，这条漏了就会内存泄漏
            var bus = new EventBus();
            int count = 0;

            var handle = bus.Subscribe<ValueChanged>(_ => count++);
            bus.Publish(default(ValueChanged));
            handle.Dispose();
            bus.Publish(default(ValueChanged));

            Assert.That(count, Is.EqualTo(1));
        }

        [Test]
        public void Unsubscribe_StopsReceiving()
        {
            var bus = new EventBus();
            int count = 0;
            Action<ValueChanged> handler = _ => count++;

            bus.Subscribe(handler);
            bus.Publish(default(ValueChanged));
            bus.Unsubscribe(handler);
            bus.Publish(default(ValueChanged));

            Assert.That(count, Is.EqualTo(1));
        }

        [Test]
        public void DifferentEventTypes_AreIsolated()
        {
            // 类型即通道：订阅 A 不能收到 B
            var bus = new EventBus();
            int valueCount = 0, otherCount = 0;

            bus.Subscribe<ValueChanged>(_ => valueCount++);
            bus.Subscribe<OtherEvent>(_ => otherCount++);
            bus.Publish(new ValueChanged { Amount = 3 });

            Assert.That(valueCount, Is.EqualTo(1));
            Assert.That(otherCount, Is.EqualTo(0));
        }

        [Test]
        public void OneHandlerThrows_OthersStillReceive()
        {
            // 某个面板的刷新逻辑报错，不能连累其它面板的数值刷新
            var bus = new EventBus();
            Exception captured = null;
            bus.ErrorHandler = e => captured = e;

            int second = 0;
            bus.Subscribe<ValueChanged>(_ => throw new InvalidOperationException("模拟面板异常"));
            bus.Subscribe<ValueChanged>(_ => second++);

            Assert.DoesNotThrow(() => bus.Publish(default(ValueChanged)));
            Assert.That(second, Is.EqualTo(1));
            Assert.That(captured, Is.Not.Null);
        }

        [Test]
        public void SubscribeDuringDispatch_TakesEffectNextRound()
        {
            // 本轮遍历数量已快照，派发中新增的订阅下一轮才生效
            var bus = new EventBus();
            int first = 0, late = 0;
            Action<ValueChanged> lateHandler = _ => late++;

            bus.Subscribe<ValueChanged>(_ =>
            {
                first++;
                bus.Subscribe(lateHandler);
            });

            bus.Publish(default(ValueChanged));
            Assert.That(first, Is.EqualTo(1));
            Assert.That(late, Is.EqualTo(0));

            bus.Publish(default(ValueChanged));
            Assert.That(late, Is.EqualTo(1));
        }

        [Test]
        public void UnsubscribeDuringDispatch_IsDeferredToEndOfRound()
        {
            // 派发中退订不能立刻从列表里删，否则会跳过后面的回调
            var bus = new EventBus();
            int first = 0, second = 0;
            Action<ValueChanged> secondHandler = _ => second++;

            bus.Subscribe<ValueChanged>(_ =>
            {
                first++;
                bus.Unsubscribe(secondHandler);
            });
            bus.Subscribe(secondHandler);

            bus.Publish(default(ValueChanged));
            Assert.That(first, Is.EqualTo(1));
            Assert.That(second, Is.EqualTo(1), "本轮仍应执行完，退订延后生效");

            bus.Publish(default(ValueChanged));
            Assert.That(second, Is.EqualTo(1), "下一轮不再收到，说明退订已生效");
        }

        [Test]
        public void Clear_RemovesAllSubscribers()
        {
            var bus = new EventBus();
            int count = 0;

            bus.Subscribe<ValueChanged>(_ => count++);
            bus.Clear();
            bus.Publish(default(ValueChanged));

            Assert.That(count, Is.EqualTo(0));
        }
    }
}
