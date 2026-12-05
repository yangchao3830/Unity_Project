using System;
using Game.Framework.Time;
using NUnit.Framework;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 固定步长驱动器测试。守住三件事：步长不因帧率改变、暂停不补票、卡顿不雪崩。
    /// </summary>
    public class TickSystemTests
    {
        [Test]
        public void Update_BelowFixedStep_DoesNotTick()
        {
            var tick = new TickSystem(0.2);
            int count = 0;
            tick.AddListener(_ => count++);

            tick.Update(0.12);

            Assert.That(count, Is.EqualTo(0));
        }

        [Test]
        public void Update_AccumulatesUntilStepReached()
        {
            // 两次 0.12 秒合计超过一步，应在第二次触发且只触发一次
            var tick = new TickSystem(0.2);
            int count = 0;
            tick.AddListener(_ => count++);

            tick.Update(0.12);
            tick.Update(0.12);

            Assert.That(count, Is.EqualTo(1));
        }

        [Test]
        public void Update_LargeDelta_RunsMultipleSteps()
        {
            var tick = new TickSystem(0.2);
            int count = 0;
            tick.AddListener(_ => count++);

            tick.Update(0.5); // 0.5 / 0.2 = 2 步

            Assert.That(count, Is.EqualTo(2));
            Assert.That(tick.LastFrameSteps, Is.EqualTo(2));
        }

        [Test]
        public void Update_ExceedsMaxSteps_DropsBacklog()
        {
            // 卡顿 5 秒但每帧最多补 3 步：宁可丢时间也不追帧
            var tick = new TickSystem(0.1, maxStepsPerFrame: 3);
            int count = 0;
            tick.AddListener(_ => count++);

            tick.Update(5.0);
            Assert.That(count, Is.EqualTo(3));

            // 积压被丢弃，下一帧不会被继续补
            tick.Update(0.01);
            Assert.That(count, Is.EqualTo(3));
        }

        [Test]
        public void Paused_DoesNotTick()
        {
            var tick = new TickSystem(0.2) { IsPaused = true };
            int count = 0;
            tick.AddListener(_ => count++);

            tick.Update(1.0);

            Assert.That(count, Is.EqualTo(0));
        }

        [Test]
        public void Paused_DoesNotAccumulateTime()
        {
            // 暂停期间的时间不能攒着，恢复后不该出现"补票"式收益爆发
            var tick = new TickSystem(0.2) { IsPaused = true };
            int count = 0;
            tick.AddListener(_ => count++);

            tick.Update(10.0);
            tick.IsPaused = false;
            tick.Update(0.05);

            Assert.That(count, Is.EqualTo(0));
        }

        [Test]
        public void Advance_RunsExactSteps()
        {
            var tick = new TickSystem(0.2);
            int count = 0;
            tick.AddListener(_ => count++);

            tick.Advance(1.0);

            Assert.That(count, Is.EqualTo(5));
        }

        [Test]
        public void Advance_WithRemainder_DispatchesTail()
        {
            // 不足一步的尾巴也要结算，否则离线时长会被系统性少算
            var tick = new TickSystem(0.2);
            double forwarded = 0;
            tick.AddListener(step => forwarded += step);

            tick.Advance(0.25);

            Assert.That(forwarded, Is.EqualTo(0.25).Within(1e-6));
        }

        [Test]
        public void Advance_IgnoresPause()
        {
            // 离线结算/模拟器不经过 Update，暂停标记不应影响手动推进
            var tick = new TickSystem(0.2) { IsPaused = true };
            int count = 0;
            tick.AddListener(_ => count++);

            tick.Advance(1.0);

            Assert.That(count, Is.EqualTo(5));
        }

        [Test]
        public void ListenerException_DoesNotStopOthers()
        {
            var tick = new TickSystem(0.2);
            Exception captured = null;
            tick.ErrorHandler = e => captured = e;

            int healthy = 0;
            tick.AddListener(_ => throw new InvalidOperationException("模拟系统异常"));
            tick.AddListener(_ => healthy++);

            Assert.DoesNotThrow(() => tick.Advance(0.2));
            Assert.That(healthy, Is.EqualTo(1));
            Assert.That(captured, Is.Not.Null);
        }

        [Test]
        public void Listener_DisposeStopsReceiving()
        {
            var tick = new TickSystem(0.2);
            int count = 0;
            var handle = tick.AddListener(_ => count++);

            tick.Advance(0.2);
            handle.Dispose();
            tick.Advance(0.2);

            Assert.That(count, Is.EqualTo(1));
        }

        [Test]
        public void Reset_ClearsCounters()
        {
            var tick = new TickSystem(0.2);
            tick.Advance(1.0);

            tick.Reset();

            Assert.That(tick.TotalSteps, Is.EqualTo(0));
        }
    }
}
