using System;
using System.Collections.Generic;
using Game.Data;
using Game.Framework.Stats;

namespace Game.Core
{
    /// <summary>一条生效中的限时加成。</summary>
    public sealed class ActiveBuff
    {
        /// <summary>来源 ID（丹药 = "pill:&lt;属性&gt;" 按属性分槽，奇遇 = "encounter:xxx"），用于去重与调试。</summary>
        public string SourceId;

        public string StatId;
        public int EffectKind;
        public double Value;
        public double RemainingSeconds;

        /// <summary>总时长（秒），供线性衰减计算；普通 buff 也填，只是不启用衰减。</summary>
        public double DurationSeconds;

        /// <summary>线性衰减加成（灵气余韵）：有效值从 StartValue 随时间滑到 Value。</summary>
        public bool Decays;

        /// <summary>衰减起点的有效值（如 ×2），Value 是衰减终点（如 ×1）。</summary>
        public double StartValue;

        /// <summary>当前有效值：衰减 buff 随剩余时间线性滑落，普通 buff 恒为 Value。</summary>
        public double EffectiveValue
        {
            get
            {
                if (!Decays || DurationSeconds <= 0) return Value;
                double t = Math.Clamp(RemainingSeconds / DurationSeconds, 0.0, 1.0);
                return Value + (StartValue - Value) * t;
            }
        }

        public bool IsExpired => RemainingSeconds <= 0;
    }

    /// <summary>
    /// 限时加成（丹药效果）。
    ///
    /// 设计取舍：丹药效果不写进存档（本轮临时状态），进程重启后自然消失。
    /// 如果以后要做"离线也生效的丹药"，再补存档字段即可。
    /// </summary>
    public sealed class BuffSystem
    {
        readonly List<ActiveBuff> _buffs = new List<ActiveBuff>();
        readonly GameConfigs _configs;

        public BuffSystem(GameConfigs configs)
        {
            _configs = configs ?? throw new ArgumentNullException(nameof(configs));
        }

        public IReadOnlyList<ActiveBuff> Active => _buffs;

        /// <summary>
        /// 使用丹药：按效果子表逐条挂「属性槽」——同属性后吃覆盖先吃，不同属性并存
        /// （混沌丹四槽同时生效）；同一颗丹药重复服用仍是刷新持续时间。
        /// </summary>
        public bool Apply(PillRow pill, IReadOnlyList<PillEffectRow> effects)
        {
            if (pill == null || effects == null) return false;

            bool applied = false;
            for (int i = 0; i < effects.Count; i++)
            {
                PillEffectRow effect = effects[i];
                if (effect == null || string.IsNullOrEmpty(effect.statId)) continue;

                applied |= ApplyOrRefresh("pill:" + effect.statId, effect.statId,
                    effect.effectKind, effect.effectValue, pill.durationSeconds);
            }

            return applied;
        }

        bool ApplyOrRefresh(string slot, string statId, int effectKind, double value, double durationSeconds)
        {
            if (durationSeconds <= 0) return false;

            for (int i = 0; i < _buffs.Count; i++)
            {
                if (_buffs[i].SourceId != slot) continue;
                _buffs[i].EffectKind = effectKind;
                _buffs[i].Value = value;
                _buffs[i].RemainingSeconds = durationSeconds;
                _buffs[i].DurationSeconds = durationSeconds;
                _buffs[i].Decays = false;
                return true;
            }

            return ApplyTimed(slot, statId, effectKind, value, durationSeconds);
        }

        /// <summary>
        /// 通用限时加成（奇遇等非丹药来源）。
        /// 同一 sourceId 重复施加只刷新时长，不叠加数值 —— 否则连续触发会指数级放大。
        /// </summary>
        public bool ApplyTimed(string sourceId, string statId, int effectKind, double value, double durationSeconds)
        {
            if (string.IsNullOrEmpty(sourceId) || string.IsNullOrEmpty(statId) || durationSeconds <= 0) return false;

            for (int i = 0; i < _buffs.Count; i++)
            {
                if (_buffs[i].SourceId != sourceId) continue;
                _buffs[i].RemainingSeconds = durationSeconds; // 刷新而非叠加，避免无限叠乘
                _buffs[i].DurationSeconds = durationSeconds;
                _buffs[i].Decays = false;
                return true;
            }

            _buffs.Add(new ActiveBuff
            {
                SourceId = sourceId,
                StatId = statId,
                EffectKind = effectKind,
                Value = value,
                RemainingSeconds = durationSeconds,
                DurationSeconds = durationSeconds
            });
            return true;
        }

        /// <summary>
        /// 线性衰减加成（灵气余韵）：有效值从 fromValue 随时间滑到 toValue。
        /// 同一 sourceId 重复施加只刷新时长与起点，不叠加倍率。
        /// </summary>
        public bool ApplyDecaying(string sourceId, string statId, int effectKind,
            double fromValue, double toValue, double durationSeconds)
        {
            if (string.IsNullOrEmpty(sourceId) || string.IsNullOrEmpty(statId) || durationSeconds <= 0) return false;
            if (fromValue <= toValue) return false; // 只有"从强到弱"的衰减有意义

            for (int i = 0; i < _buffs.Count; i++)
            {
                if (_buffs[i].SourceId != sourceId) continue;
                _buffs[i].RemainingSeconds = durationSeconds;
                _buffs[i].DurationSeconds = durationSeconds;
                _buffs[i].Decays = true;
                _buffs[i].StartValue = fromValue;
                _buffs[i].Value = toValue;
                return true;
            }

            _buffs.Add(new ActiveBuff
            {
                SourceId = sourceId,
                StatId = statId,
                EffectKind = effectKind,
                Value = toValue,
                RemainingSeconds = durationSeconds,
                DurationSeconds = durationSeconds,
                Decays = true,
                StartValue = fromValue
            });
            return true;
        }

        /// <summary>衰减加成的重算步长（秒）：有效值按档位阶梯式滑落，避免每帧重算属性。</summary>
        const double DecayRebuildStepSeconds = 15;

        double _decaySinceRecalc;

        /// <summary>推进时间，返回本次是否需要重算属性（加成到期，或衰减 buff 有效值跨档）。</summary>
        public bool Tick(double deltaSeconds)
        {
            if (deltaSeconds <= 0 || _buffs.Count == 0) return false;

            bool needsRecalc = false;
            bool hasDecaying = false;
            for (int i = _buffs.Count - 1; i >= 0; i--)
            {
                _buffs[i].RemainingSeconds -= deltaSeconds;
                if (_buffs[i].IsExpired)
                {
                    _buffs.RemoveAt(i);
                    needsRecalc = true;
                }
                else if (_buffs[i].Decays)
                {
                    hasDecaying = true;
                }
            }

            if (hasDecaying)
            {
                _decaySinceRecalc += deltaSeconds;
                if (_decaySinceRecalc >= DecayRebuildStepSeconds)
                {
                    _decaySinceRecalc = 0;
                    needsRecalc = true;
                }
            }
            else
            {
                _decaySinceRecalc = 0;
            }

            return needsRecalc;
        }

        /// <summary>转成属性修饰器，由 GameSession 在重算属性时统一挂上；includePillBuffs=false 供离线结算剔除丹药加成。</summary>
        public void AppendModifiers(Action<string, StatModifier> apply, bool includePillBuffs = true)
        {
            if (apply == null) return;

            for (int i = 0; i < _buffs.Count; i++)
            {
                ActiveBuff buff = _buffs[i];
                if (!includePillBuffs && buff.SourceId.StartsWith("pill:")) continue;
                double effective = buff.EffectiveValue;
                StatModifier modifier = buff.EffectKind switch
                {
                    1 => StatModifier.Add(effective, "buff:" + buff.SourceId),
                    2 => StatModifier.AddPercent(effective, "buff:" + buff.SourceId),
                    3 => StatModifier.Multiply(effective, "buff:" + buff.SourceId),
                    _ => StatModifier.FinalMultiply(effective, "buff:" + buff.SourceId)
                };
                apply(buff.StatId, modifier);
            }
        }

        public void Clear() => _buffs.Clear();
    }
}
