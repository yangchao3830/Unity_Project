using System;
using System.Collections.Generic;
using Game.Framework.Core;

namespace Game.Framework.Systems
{
    /// <summary>新功能解锁事件。UI 收到后决定是否弹提示 / 点亮入口。</summary>
    public readonly struct FeatureUnlocked
    {
        public readonly string FeatureId;
        public readonly string DisplayName;

        public FeatureUnlocked(string featureId, string displayName)
        {
            FeatureId = featureId;
            DisplayName = displayName;
        }
    }

    /// <summary>
    /// 条件解锁系统：用「谓词 + 轮询」驱动功能逐步开放（新手引导的基础）。
    ///
    /// 为什么用谓词而不是在业务代码里散落 if：
    /// 「境界 ≥ 2 解锁洞府」「通关第 3 层解锁法宝」这类条件会越来越多，
    /// 集中注册后，UI 只需要问 IsUnlocked("dongfu")，不需要知道条件是怎么写的。
    ///
    /// 使用方式：条件变量变化后调 Refresh()（例如境界突破、Boss 通关时），
    /// 它会检查所有未解锁项并广播 FeatureUnlocked。
    /// </summary>
    public sealed class UnlockSystem
    {
        sealed class Feature
        {
            public string Id;
            public string DisplayName;
            public Func<bool> Condition; // null 表示手动解锁
            public bool Manual;
            public bool Unlocked;
        }

        readonly Dictionary<string, Feature> _features = new Dictionary<string, Feature>(16, StringComparer.Ordinal);
        readonly List<Feature> _ordered = new List<Feature>(16);
        readonly IEventBus _events;

        public UnlockSystem(IEventBus events = null)
        {
            _events = events;
        }

        /// <summary>注册一个由条件驱动的功能。condition 返回 true 时会在下一次 Refresh 解锁。</summary>
        public void Register(string featureId, Func<bool> condition, string displayName = null)
        {
            AddFeature(featureId, condition, displayName, manual: false);
        }

        /// <summary>注册一个只能手动解锁的功能（剧情触发、付费解锁等）。</summary>
        public void RegisterManual(string featureId, string displayName = null)
        {
            AddFeature(featureId, null, displayName, manual: true);
        }

        /// <summary>未注册的功能一律视为未解锁，避免 UI 误显示。</summary>
        public bool IsUnlocked(string featureId)
            => !string.IsNullOrEmpty(featureId) && _features.TryGetValue(featureId, out var feature) && feature.Unlocked;

        public bool IsRegistered(string featureId)
            => !string.IsNullOrEmpty(featureId) && _features.ContainsKey(featureId);

        /// <summary>检查所有未解锁项，返回本次新解锁数量。条件函数抛异常时按"未满足"处理，不影响其它项。</summary>
        public int Refresh()
        {
            int newlyUnlocked = 0;

            for (int i = 0; i < _ordered.Count; i++)
            {
                Feature feature = _ordered[i];
                if (feature.Unlocked || feature.Manual) continue;

                bool met;
                try { met = feature.Condition != null && feature.Condition(); }
                catch { met = false; }

                if (!met) continue;

                feature.Unlocked = true;
                newlyUnlocked++;
                _events?.Publish(new FeatureUnlocked(feature.Id, feature.DisplayName));
            }

            return newlyUnlocked;
        }

        /// <summary>强制解锁（剧情/测试用）。已解锁时无副作用。</summary>
        public void Unlock(string featureId)
        {
            if (string.IsNullOrEmpty(featureId)) throw new ArgumentException("功能 ID 不能为空", nameof(featureId));
            if (!_features.TryGetValue(featureId, out var feature))
                throw new KeyNotFoundException($"未注册的功能：{featureId}");
            if (feature.Unlocked) return;

            feature.Unlocked = true;
            _events?.Publish(new FeatureUnlocked(feature.Id, feature.DisplayName));
        }

        /// <summary>飞升重置：清空所有解锁状态（条件仍保留，下次满足会重新解锁）。</summary>
        public void Reset()
        {
            for (int i = 0; i < _ordered.Count; i++) _ordered[i].Unlocked = false;
        }

        /// <summary>当前已解锁的功能 ID 列表（存档/调试用）。</summary>
        public List<string> GetUnlockedIds()
        {
            var result = new List<string>(_ordered.Count);
            for (int i = 0; i < _ordered.Count; i++)
            {
                if (_ordered[i].Unlocked) result.Add(_ordered[i].Id);
            }
            return result;
        }

        void AddFeature(string featureId, Func<bool> condition, string displayName, bool manual)
        {
            if (string.IsNullOrEmpty(featureId)) throw new ArgumentException("功能 ID 不能为空", nameof(featureId));
            if (!manual && condition == null) throw new ArgumentNullException(nameof(condition));
            if (_features.ContainsKey(featureId))
                throw new InvalidOperationException($"功能 {featureId} 重复注册");

            var feature = new Feature
            {
                Id = featureId,
                DisplayName = string.IsNullOrEmpty(displayName) ? featureId : displayName,
                Condition = condition,
                Manual = manual
            };

            _features.Add(featureId, feature);
            _ordered.Add(feature);
        }
    }
}
