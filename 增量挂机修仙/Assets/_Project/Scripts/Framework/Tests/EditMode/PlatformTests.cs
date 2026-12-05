using System;
using Game.Framework.Platform;
using NUnit.Framework;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 平台层测试。核心守住一条：**任何能力缺失时回调都必须触发**，
    /// 否则业务侧会永久等待（比如点了"看广告翻倍"就卡在图里）。
    /// </summary>
    public class PlatformTests
    {
        [Test]
        public void EditorPlatform_ReportsCapabilitiesHonestly()
        {
            var platform = new EditorPlatform();

            Assert.That(platform.Name, Is.EqualTo("Editor"));
            Assert.That(platform.Supports(PlatformFeature.RewardedAd), Is.False);
            Assert.That(platform.Supports(PlatformFeature.ServerTime), Is.False);
            Assert.That(platform.Supports(PlatformFeature.CloudSave), Is.False);
        }

        [Test]
        public void Login_AlwaysCallsBack()
        {
            var platform = new EditorPlatform();
            string userId = null;

            platform.Login(id => userId = id, _ => Assert.Fail("编辑器下不应走失败分支"));

            Assert.That(userId, Is.EqualTo("editor_user"));
        }

        [Test]
        public void RewardedAd_UnavailablePlatform_StillCallsBack()
        {
            var platform = new EditorPlatform();
            AdResult result = AdResult.Completed;
            bool called = false;

            platform.ShowRewardedAd("offline_double", r => { result = r; called = true; });

            Assert.That(called, Is.True, "不支持广告也必须回调，否则 UI 会卡住");
            Assert.That(result, Is.EqualTo(AdResult.NotAvailable));
        }

        [Test]
        public void Share_CallsBackWithFailure()
        {
            var platform = new EditorPlatform();
            bool? success = null;

            platform.Share("测试", "标题", ok => success = ok);

            Assert.That(success, Is.False);
        }

        [Test]
        public void Vibrate_DoesNotThrow()
        {
            var platform = new EditorPlatform();
            Assert.DoesNotThrow(() => platform.Vibrate(30));
        }

        [Test]
        public void ServerTime_Unavailable_ReturnsFalse()
        {
            var platform = new EditorPlatform();

            Assert.That(platform.TryGetServerUtcSeconds(out long seconds), Is.False);
            Assert.That(seconds, Is.EqualTo(0));
        }

        [Test]
        public void TapPlatform_SkeletonCallsBackOnEverything()
        {
            // Tap SDK 未接入期间也必须保证回调，避免业务侧永久等待
            var platform = new TapPlatform();
            bool adCalled = false, shareCalled = false, loginCalled = false;

            platform.ShowRewardedAd("x", _ => adCalled = true);
            platform.Share("t", "d", _ => shareCalled = true);
            platform.Login(_ => Assert.Fail("骨架实现应走失败分支"), _ => loginCalled = true);

            Assert.That(adCalled, Is.True);
            Assert.That(shareCalled, Is.True);
            Assert.That(loginCalled, Is.True);
        }

        [Test]
        public void Factory_ReturnsEditorPlatformInEditor()
        {
            IPlatformService platform = PlatformFactory.Create();
            Assert.That(platform, Is.Not.Null);
            Assert.That(platform.Name, Is.EqualTo("Editor"));
        }
    }
}
