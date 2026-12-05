using System;
using System.Collections.Generic;
using Game.Framework.Core;
using Game.Framework.UI;
using NUnit.Framework;

namespace Game.Framework.Tests
{
    /// <summary>UI 框架测试：数据绑定、面板生命周期、栈与模态。全部不依赖 UI Toolkit，可在 EditMode 直接跑。</summary>
    public class UIFrameworkTests
    {
        sealed class TestPanel : UIPanel
        {
            public int OpenCount;
            public int CloseCount;
            public IDisposable Tracked;

            public TestPanel(string id) : base(id) { }

            protected override void OnOpen() => OpenCount++;

            protected override void OnClose() => CloseCount++;

            public void TrackForTest(IDisposable disposable) => Track(disposable);
        }

        sealed class DisposableFlag : IDisposable
        {
            public bool Disposed;
            public void Dispose() => Disposed = true;
        }

        // ---------------- Bindable ----------------

        [Test]
        public void Bindable_NotifiesOnChange()
        {
            var bindable = new Bindable<int>(0);
            int received = -1;
            bindable.Subscribe(v => received = v);

            bindable.Value = 42;

            Assert.That(received, Is.EqualTo(42));
        }

        [Test]
        public void Bindable_DoesNotNotifyWhenValueUnchanged()
        {
            // 数值每秒刷新多次，值没变就必须静默，否则 UI 会被无谓重建拖死
            var bindable = new Bindable<int>(10);
            int count = 0;
            bindable.Subscribe(_ => count++);

            bindable.Value = 10;

            Assert.That(count, Is.EqualTo(0));
        }

        [Test]
        public void Bindable_SubscribeCanInvokeImmediately()
        {
            var bindable = new Bindable<string>("初始");
            string received = null;

            bindable.Subscribe(v => received = v, invokeImmediately: true);

            Assert.That(received, Is.EqualTo("初始"));
        }

        [Test]
        public void Bindable_DisposedSubscriptionStopsNotifying()
        {
            var bindable = new Bindable<int>();
            int count = 0;
            var handle = bindable.Subscribe(_ => count++);

            handle.Dispose();
            bindable.Value = 1;

            Assert.That(count, Is.EqualTo(0));
        }

        // ---------------- UIPanel ----------------

        [Test]
        public void Panel_ShowAndHide_TriggersCallbacksOnce()
        {
            var panel = new TestPanel("main");

            panel.ShowInternal();
            panel.ShowInternal(); // 幂等
            Assert.That(panel.OpenCount, Is.EqualTo(1));
            Assert.That(panel.IsVisible, Is.True);

            panel.HideInternal();
            panel.HideInternal();
            Assert.That(panel.CloseCount, Is.EqualTo(1));
            Assert.That(panel.IsVisible, Is.False);
        }

        [Test]
        public void Panel_DisposesTrackedResourcesOnClose()
        {
            // 面板反复开关时，绑定/订阅必须跟着释放，否则越玩越卡
            var panel = new TestPanel("main");
            var flag = new DisposableFlag();
            panel.TrackForTest(flag);

            panel.ShowInternal();
            panel.HideInternal();

            Assert.That(flag.Disposed, Is.True);
        }

        // ---------------- UIManager ----------------

        static (UIManager manager, TestPanel main, TestPanel shop) CreateManager(IEventBus events = null)
        {
            var manager = new UIManager(events);
            var main = new TestPanel("main");
            var shop = new TestPanel("shop");
            manager.Register(main);
            manager.Register(shop);
            return (manager, main, shop);
        }

        [Test]
        public void Open_PushesPanelAndMarksVisible()
        {
            var (manager, main, _) = CreateManager();

            manager.Open("main");

            Assert.That(main.IsVisible, Is.True);
            Assert.That(manager.OpenCount, Is.EqualTo(1));
            Assert.That(manager.Top, Is.SameAs(main));
        }

        [Test]
        public void Open_SamePanelTwice_IsIdempotent()
        {
            var (manager, main, _) = CreateManager();

            manager.Open("main");
            manager.Open("main");

            Assert.That(main.OpenCount, Is.EqualTo(1));
            Assert.That(manager.OpenCount, Is.EqualTo(1));
        }

        [Test]
        public void Close_RemovesFromStack()
        {
            var (manager, main, _) = CreateManager();

            manager.Open("main");
            Assert.That(manager.Close("main"), Is.True);

            Assert.That(main.IsVisible, Is.False);
            Assert.That(manager.OpenCount, Is.EqualTo(0));
            Assert.That(manager.Close("main"), Is.False, "重复关闭应返回 false");
        }

        [Test]
        public void CloseTop_ClosesLastOpened()
        {
            var (manager, main, shop) = CreateManager();
            manager.Open("main");
            manager.Open("shop");

            manager.CloseTop();

            Assert.That(shop.IsVisible, Is.False);
            Assert.That(main.IsVisible, Is.True);
            Assert.That(manager.Top, Is.SameAs(main));
        }

        [Test]
        public void CloseAll_ClosesEverything()
        {
            var (manager, main, shop) = CreateManager();
            manager.Open("main");
            manager.Open("shop");

            manager.CloseAll();

            Assert.That(main.IsVisible, Is.False);
            Assert.That(shop.IsVisible, Is.False);
            Assert.That(manager.OpenCount, Is.EqualTo(0));
        }

        [Test]
        public void ModalPanel_BlocksUnderlyingInput()
        {
            var (manager, _, shop) = CreateManager();
            manager.Open("main");
            manager.Open("shop", modal: true);

            Assert.That(manager.IsBlockedByModal, Is.True);

            manager.Close("shop");
            Assert.That(manager.IsBlockedByModal, Is.False);
        }

        [Test]
        public void PanelStateChanged_IsPublished()
        {
            var bus = new EventBus();
            var events = new List<PanelStateChanged>();
            bus.Subscribe<PanelStateChanged>(events.Add);
            var (manager, _, _) = CreateManager(bus);

            manager.Open("main");
            manager.Close("main");

            Assert.That(events.Count, Is.EqualTo(2));
            Assert.That(events[0].IsOpen, Is.True);
            Assert.That(events[1].IsOpen, Is.False);
        }

        [Test]
        public void UnknownPanel_Throws()
        {
            var (manager, _, _) = CreateManager();
            Assert.Throws<KeyNotFoundException>(() => manager.Open("not_exist"));
        }

        [Test]
        public void DuplicateRegistration_Throws()
        {
            var (manager, _, _) = CreateManager();
            Assert.Throws<InvalidOperationException>(() => manager.Register(new TestPanel("main")));
        }
    }
}
