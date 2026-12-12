using System;
using System.Collections.Generic;
using Game.Core;
using Game.Data;
using Game.Framework.Numbers;

namespace Game.Simulation
{
    /// <summary>某个境界的到达记录。</summary>
    public sealed class RealmArrival
    {
        public string RealmId;
        public string RealmName;
        public double Seconds;
        public double CultivationPerSec;
        public double CombatPower;

        /// <summary>到达时刻的灵石余额（通胀可视化：满级后余额是否无限堆积）。</summary>
        public double SpiritStoneBalance;
    }

    /// <summary>离开某个境界（进阶时刻）的记录：渡劫 Boss 血量的标定锚点。</summary>
    public sealed class RealmDeparture
    {
        public string RealmId;
        public string RealmName;
        public double Seconds;
        public double CultivationPerSec;
        public double CombatPower;
    }

    /// <summary>
    /// 一个 Boss 在参考时刻的战斗检查（体验指标）：
    /// 参考战力 = 模拟玩家（贪心买升级）在解锁/进阶时刻的战力；
    /// 基础战力 = 境界秒产 × 战力系数（零投资对照）。
    /// </summary>
    public sealed class BossCheck
    {
        public string BossId;
        public string BossName;

        /// <summary>1 渡劫 2 秘境。</summary>
        public int Kind;

        /// <summary>参考境界名（渡劫 = 被离开的境界；秘境 = 解锁境界）。</summary>
        public string AnchorRealmName;

        /// <summary>参考时刻（模拟时间轴上的秒数）。</summary>
        public double ChallengeSeconds;

        /// <summary>参考时刻战力。</summary>
        public double PlayerDps;
        public double TimeToKill;
        public double TimeLimit;
        public bool Victory;

        /// <summary>零投资（境界基础）战力下的对照。</summary>
        public double BasePlayerDps;
        public double BaseTimeToKill;
        public bool BaseVictory;
    }

    /// <summary>模拟结果。用来判断"玩家多久能到下一个境界"。</summary>
    public sealed class ProgressionResult
    {
        public readonly List<RealmArrival> Arrivals = new List<RealmArrival>();
        public readonly List<RealmDeparture> Departures = new List<RealmDeparture>();
        public readonly List<BossCheck> BossChecks = new List<BossCheck>();
        public double SimulatedSeconds;
        public bool ReachedMaxRealm;
        public string FinalRealmId;
        public double FinalCultivationPerSec;

        public RealmArrival LastArrival => Arrivals.Count > 0 ? Arrivals[Arrivals.Count - 1] : null;
    }

    /// <summary>模拟画像：Idle = 挂机基线（不点击、不打秘境/塔）；Active = 活跃玩家（点击/秘境/塔/奇遇自动接受）。</summary>
    public enum SimProfile
    {
        Idle,
        Active
    }

    /// <summary>
    /// 进度模拟器：用一个"理想玩家"策略跑数值曲线。
    ///
    /// 策略：每秒结算产出 → 有钱就买最便宜的可用升级 → 修为够就立刻突破。
    /// 这不是玩家真实行为，而是用来回答"数值有没有卡死/飞得太快"，
    /// 调数值主要靠它，不要靠手动试玩（手玩一天也就走两三个境界）。
    /// </summary>
    public static class ProgressionSimulator
    {
        /// <summary>每步最多买几项升级，避免单步无限买导致曲线失真。</summary>
        const int MaxPurchasesPerStep = 5;

        public static ProgressionResult Run(
            GameConfigs configs,
            double maxSeconds = 24 * 3600,
            double stepSeconds = 1.0,
            SimProfile profile = SimProfile.Idle)
        {
            if (configs == null) throw new ArgumentNullException(nameof(configs));
            if (stepSeconds <= 0) throw new ArgumentOutOfRangeException(nameof(stepSeconds));

            var session = GameSession.Create(configs);
            var result = new ProgressionResult();
            var upgradeIds = new List<string>(session.Upgrades.AllIds);

            // 模拟器看的是"理想曲线"：小境界必成，不做失败重试的随机
            session.RandomSource = () => 0.0;

            double elapsed = 0;
            RecordArrival(session, result, elapsed);

            string lastRealmId = session.Realms.CurrentRealmId;

            while (elapsed < maxSeconds && session.Realms.HasNextRealm)
            {
                // 进阶前一刻的秒产/战力：离开旧境界时刻的参考值（渡劫 Boss 血量标定锚点）
                double cpsBeforeTick = session.Stats.CultivationPerSec.ToDouble();
                double powerBeforeTick = session.Stats.CombatPower.ToDouble();

                session.Tick(stepSeconds);
                elapsed += stepSeconds;

                BuyAffordable(session, configs, upgradeIds);

                if (profile == SimProfile.Active) ActLikeActivePlayer(session);

                // 兜底：autoSubLevelMaxOrder ≤ 0 关闭全程自动进阶时，仍按「理想曲线」手动推进
                while (session.CanAttemptSubBreakthrough)
                {
                    bool ok;
                    if (!session.TrySubBreakthrough(out ok) || !ok) break;
                }

                // 大境界：满层 + 修为够 → 渡劫（模拟器直接判定胜利）
                if (session.CanChallengeBreakthrough)
                {
                    if (session.Realms.AdvanceToNextRealm(out _))
                    {
                        // 境界变化会改基础产出，必须重算属性；走 session 统一入口，
                        // 否则洞府/灵气余韵等修饰器会被这次直接重算丢掉（批次⑤）
                        session.RebuildStats();
                    }
                }

                // 全程自动进阶发生在 Tick 内部，走不到上面的手动分支；到达记录统一按境界变化判定
                if (session.Realms.CurrentRealmId != lastRealmId)
                {
                    result.Departures.Add(new RealmDeparture
                    {
                        RealmId = lastRealmId,
                        RealmName = RealmNameOf(configs, lastRealmId),
                        Seconds = elapsed,
                        CultivationPerSec = cpsBeforeTick,
                        CombatPower = powerBeforeTick
                    });

                    lastRealmId = session.Realms.CurrentRealmId;
                    RecordArrival(session, result, elapsed);
                }
            }

            result.SimulatedSeconds = elapsed;
            result.ReachedMaxRealm = !session.Realms.HasNextRealm;
            result.FinalRealmId = session.Realms.CurrentRealmId;
            result.FinalCultivationPerSec = session.Stats.CultivationPerSec.ToDouble();

            BuildBossChecks(configs, result);

            return result;
        }

        static void BuyAffordable(GameSession session, GameConfigs configs, List<string> upgradeIds)
        {
            int purchases = 0;

            for (int i = 0; i < upgradeIds.Count && purchases < MaxPurchasesPerStep; i++)
            {
                string id = upgradeIds[i];
                if (!session.IsUpgradeUnlocked(id)) continue;
                if (session.Upgrades.IsMaxLevel(id)) continue;
                if (!session.Upgrades.CanUpgrade(id)) continue;

                // 功法 v2：升级只对已拥有且装备的功法生效。
                // 策略：先买本体占空槽；槽满后只在「新功法自动线强度 + 可成套收益」明显更高时换装，
                // 避免模拟器把钱花在永远上不了场的功法上（换来换去会被 80% 返还惩罚，故设阈值）。
                if (configs.Skills.TryGet(id, out SkillRow skill))
                {
                    if (!session.SkillLoadout.IsOwned(id))
                    {
                        if (session.SkillLoadout.HasEmptySlot())
                        {
                            if (session.SkillLoadout.TryAcquire(skill)) purchases++;
                            continue;
                        }
                        if (!ShouldSwapIn(session, configs, skill)) continue;
                        if (session.SkillLoadout.TryAcquire(skill) && SwapIntoWeakestSlot(session, configs, skill)) purchases++;
                        continue;
                    }

                    // 已拥有但未装备：只在能带来套装或更强自动线时上槽
                    if (!session.SkillLoadout.IsEquipped(id))
                    {
                        if (!ShouldSwapIn(session, configs, skill)) continue;
                        if (SwapIntoWeakestSlot(session, configs, skill)) purchases++;
                        continue;
                    }
                }

                if (session.Upgrades.TryUpgrade(id)) purchases++;
            }
        }

        /// <summary>
        /// 功法对自动产出的当前价值：按已投入等级算（换装会清零等级，不能拿满级潜力当既有收益）。
        /// 未持有的新功法按 1 级估，保证「明显更强才换」的判断不被满级上限虚高。
        /// </summary>
        static double SkillValue(GameSession session, SkillRow row)
        {
            if (row == null) return 0;
            int level = Math.Max(1, session.Upgrades.GetLevel(row.id));
            double direct = row.effectStatId == StatIds.CultivationPerSec ? row.effectValuePerLevel : row.effectValuePerLevel * 0.1;
            return direct * level;
        }

        /// <summary>当前套装收益（只取自动线，战力只看修为秒产）。</summary>
        static double SetAutoBonus(GameConfigs configs, string setId)
        {
            if (string.IsNullOrEmpty(setId) || !configs.SkillSets.TryGet(setId, out var set)) return 0;
            return set.autoBonus;
        }

        /// <summary>候选功法是否值得挤掉当前最弱槽：自身价值更高，或能与另两槽凑出更高套装收益。</summary>
        static bool ShouldSwapIn(GameSession session, GameConfigs configs, SkillRow candidate)
        {
            string weakestId = null;
            double weakest = double.MaxValue;
            for (int slot = 1; slot <= SkillLoadoutSystem.SlotCount; slot++)
            {
                string id = session.SkillLoadout.GetEquipped(slot);
                if (!configs.Skills.TryGet(id, out var row)) return true; // 空槽由调用方先填，这里不该出现
                double v = SkillValue(session, row);
                if (v < weakest) { weakest = v; weakestId = id; }
            }
            if (string.IsNullOrEmpty(weakestId)) return true;

            configs.Skills.TryGet(weakestId, out var weakestRow);
            double gainIfSwap = SkillValue(session, candidate) - SkillValue(session, weakestRow);

            // 成套判断：另外两槽同 setId 且套装自动加成上升
            string a = session.SkillLoadout.GetEquipped(1);
            string b = session.SkillLoadout.GetEquipped(2);
            string c = session.SkillLoadout.GetEquipped(3);
            string pairSet = null;
            if (a == weakestId && configs.Skills.TryGet(b, out var rb) && configs.Skills.TryGet(c, out var rc) && rb.setId == rc.setId) pairSet = rb.setId;
            else if (b == weakestId && configs.Skills.TryGet(a, out var ra) && configs.Skills.TryGet(c, out var rc2) && ra.setId == rc2.setId) pairSet = ra.setId;
            else if (c == weakestId && configs.Skills.TryGet(a, out var ra2) && configs.Skills.TryGet(b, out var rb2) && ra2.setId == rb2.setId) pairSet = ra2.setId;

            double oldSet = pairSet != null ? SetAutoBonus(configs, pairSet) : 0;
            double newSet = pairSet != null && pairSet == candidate.setId ? SetAutoBonus(configs, pairSet) : 0;
            double setGain = (newSet - oldSet) * Math.Max(1, session.Upgrades.GetLevel(candidate.id) + 1) * 10;

            // 换装会清空被换下者等级并返还 80%，要求净收益明显为正才换
            return gainIfSwap + setGain > 2.0;
        }

        /// <summary>把候选功法装进价值最低的槽（槽位通用），返回是否成功。</summary>
        static bool SwapIntoWeakestSlot(GameSession session, GameConfigs configs, SkillRow candidate)
        {
            int target = 0;
            double weakest = double.MaxValue;
            for (int slot = 1; slot <= SkillLoadoutSystem.SlotCount; slot++)
            {
                string id = session.SkillLoadout.GetEquipped(slot);
                if (string.IsNullOrEmpty(id)) { target = slot; break; }
                if (!configs.Skills.TryGet(id, out var row)) { target = slot; break; }
                double v = SkillValue(session, row);
                if (v < weakest) { weakest = v; target = slot; }
            }
            return target != 0 && session.SkillLoadout.TryEquip(candidate, target);
        }

        /// <summary>
        /// 活跃画像的每步行为：约每秒 2 次点击（含灵石产出）、奇遇自动接受、
        /// 能打赢就推塔、秘境次数有就打当前可挑战的最高阶、攒够就扩建洞府。
        /// </summary>
        static void ActLikeActivePlayer(GameSession session)
        {
            session.TapCultivate();
            session.TapCultivate();

            if (session.Encounters.HasPending) session.AcceptEncounter();

            if (session.Unlocks.IsUnlocked("tower") && session.Tower.CanWinCurrentFloor)
                session.ChallengeTower();

            // 每阶次数独立：活跃画像仍打当前可挑战的最高阶，但次数要按该阶自己判断
            List<BossRow> bosses = session.Secrets.GetAvailableBosses();
            if (bosses.Count > 0)
            {
                BossRow highest = bosses[bosses.Count - 1];
                if (session.Secrets.CanChallenge(highest)) session.ChallengeSecret(highest);
            }

            CaveExpansionRow nextCave = session.CaveExpansionNext;
            if (nextCave != null && session.Currencies.Get(CurrencyIds.SpiritStone) >= nextCave.cost)
            {
                session.TryExpandCave();
            }
        }

        static void RecordArrival(GameSession session, ProgressionResult result, double elapsedSeconds)
        {
            result.Arrivals.Add(new RealmArrival
            {
                RealmId = session.Realms.CurrentRealmId,
                RealmName = session.Realms.Current.name,
                Seconds = elapsedSeconds,
                CultivationPerSec = session.Stats.CultivationPerSec.ToDouble(),
                CombatPower = session.Stats.CombatPower.ToDouble(),
                SpiritStoneBalance = session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble()
            });
        }

        /// <summary>
        /// 战斗体验指标（M1 数值止血）：对每个渡劫/秘境 Boss，在参考时刻用模拟玩家战力做一次纯计算结算。
        /// 渡劫 Boss 参考离开境界时刻（实际打渡劫的时点），秘境 Boss 参考解锁境界到达时刻（第一战）；
        /// 同时给出零投资（境界基础战力）对照，判断「不投资能不能打赢」。
        /// </summary>
        static void BuildBossChecks(GameConfigs configs, ProgressionResult result)
        {
            double cpRatio = configs.Settings.combatPowerPerCultivation > 0
                ? configs.Settings.combatPowerPerCultivation : 100.0;

            foreach (BossRow boss in configs.Bosses.Rows)
            {
                if (boss.kind != BossKind.Breakthrough && boss.kind != BossKind.SecretRealm) continue;

                double dps = 0, baseDps = 0, challengeSeconds = 0;
                string anchorRealmName = null;

                if (boss.kind == BossKind.Breakthrough)
                {
                    // 渡劫 Boss 挂在境界行（bossId）上：参考「离开该境界」的时刻
                    RealmRow realm = FindRealmByBossId(configs, boss.id);
                    RealmDeparture departure = realm != null ? FindDeparture(result, realm.id) : null;
                    if (departure == null) continue;

                    dps = departure.CombatPower;
                    challengeSeconds = departure.Seconds;
                    anchorRealmName = departure.RealmName;
                    baseDps = realm.baseCultivationPerSec * cpRatio;
                }
                else
                {
                    // 秘境 Boss：参考「解锁境界到达」时刻；unlockRealm 空视为开局（第一个境界）
                    string unlockRealmId = !string.IsNullOrEmpty(boss.unlockRealm)
                        ? boss.unlockRealm
                        : (result.Arrivals.Count > 0 ? result.Arrivals[0].RealmId : null);
                    if (unlockRealmId == null) continue;

                    RealmArrival arrival = FindArrival(result, unlockRealmId);
                    if (arrival == null) continue;

                    dps = arrival.CombatPower;
                    challengeSeconds = arrival.Seconds;
                    anchorRealmName = arrival.RealmName;

                    if (!configs.Realms.TryGet(unlockRealmId, out RealmRow realm)) continue;
                    baseDps = realm.baseCultivationPerSec * cpRatio;
                }

                var check = new BossCheck
                {
                    BossId = boss.id,
                    BossName = boss.name,
                    Kind = (int)boss.kind,
                    AnchorRealmName = anchorRealmName,
                    ChallengeSeconds = challengeSeconds,
                    PlayerDps = dps,
                    TimeLimit = boss.timeLimitSeconds,
                    BasePlayerDps = baseDps
                };

                check.TimeToKill = check.PlayerDps > 0 ? boss.hpBase / check.PlayerDps : double.PositiveInfinity;
                check.Victory = check.TimeToKill <= boss.timeLimitSeconds;
                check.BaseTimeToKill = check.BasePlayerDps > 0 ? boss.hpBase / check.BasePlayerDps : double.PositiveInfinity;
                check.BaseVictory = check.BaseTimeToKill <= boss.timeLimitSeconds;

                result.BossChecks.Add(check);
            }
        }

        static RealmRow FindRealmByBossId(GameConfigs configs, string bossId)
        {
            foreach (RealmRow realm in configs.Realms.Rows)
            {
                if (realm.bossId == bossId) return realm;
            }
            return null;
        }

        static RealmDeparture FindDeparture(ProgressionResult result, string realmId)
        {
            foreach (RealmDeparture departure in result.Departures)
            {
                if (departure.RealmId == realmId) return departure;
            }
            return null;
        }

        static RealmArrival FindArrival(ProgressionResult result, string realmId)
        {
            foreach (RealmArrival arrival in result.Arrivals)
            {
                if (arrival.RealmId == realmId) return arrival;
            }
            return null;
        }

        static string RealmNameOf(GameConfigs configs, string realmId)
            => configs.Realms.TryGet(realmId, out RealmRow realm) ? realm.name : realmId;

        /// <summary>把秒数格式化成「1天2小时3分」便于看曲线。</summary>
        public static string FormatDuration(double seconds)
        {
            if (double.IsInfinity(seconds)) return "∞";

            var span = TimeSpan.FromSeconds(seconds);
            if (span.TotalDays >= 1) return $"{(int)span.TotalDays}天{span.Hours}小时";
            if (span.TotalHours >= 1) return $"{(int)span.TotalHours}小时{span.Minutes}分";
            if (span.TotalMinutes >= 1) return $"{span.Minutes}分{span.Seconds}秒";
            return $"{NumberFormatter.Format(new BigNumber(seconds), 0)}秒";
        }
    }
}
