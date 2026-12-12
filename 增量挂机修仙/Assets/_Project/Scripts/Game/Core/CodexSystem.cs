using System;
using System.Collections.Generic;
using System.Text;
using Game.Data;
using Game.Framework.Numbers;

namespace Game.Core
{
    /// <summary>图鉴条目（境界 / 法宝 / Boss 共用一种展示结构）。</summary>
    public readonly struct CodexEntry
    {
        public readonly string Id;
        public readonly string Name;
        public readonly string Desc;
        public readonly bool Discovered;

        public CodexEntry(string id, string name, string desc, bool discovered)
        {
            Id = id;
            Name = name;
            Desc = desc;
            Discovered = discovered;
        }
    }

    /// <summary>图鉴分类常量，与 UI 的四个页签一一对应。</summary>
    public static class CodexCategories
    {
        public const int Realm = 1;
        public const int Artifact = 2;
        public const int Boss = 3;
        public const int Encounter = 4;
    }

    /// <summary>
    /// 图鉴：把配置表里"玩家已经见过的东西"标成已收录。
    ///
    /// 收录状态全部记在 meta（永久区），飞升不清空 —— 图鉴是长线收集目标，
    /// 重开一轮不应该把玩家见过的境界/法宝/Boss 抹掉。
    /// 条目本身不单独建表：名称与说明直接从 Realm / Artifact / Boss 表现场拼出来，
    /// 避免"图鉴表"和"实际表"两份数据不同步。
    /// </summary>
    public sealed class CodexSystem
    {
        readonly GameConfigs _configs;
        readonly MetaData _meta;
        readonly RealmSystem _realms;

        public CodexSystem(GameConfigs configs, MetaData meta, RealmSystem realms)
        {
            _configs = configs ?? throw new ArgumentNullException(nameof(configs));
            _meta = meta ?? throw new ArgumentNullException(nameof(meta));
            _realms = realms ?? throw new ArgumentNullException(nameof(realms));

            // 老存档没有图鉴字段（JsonUtility 不跑字段初始化），缺字段时补空集合
            if (_meta.seenArtifacts == null) _meta.seenArtifacts = new List<string>();
            if (_meta.seenBosses == null) _meta.seenBosses = new List<string>();
            if (_meta.seenEncounters == null) _meta.seenEncounters = new List<string>();
        }

        /// <summary>历史最高境界序号（图鉴按它判断境界是否已抵达）。</summary>
        public int MaxRealmOrder => _meta.maxRealmOrder;

        // ---------------- 收录 ----------------

        /// <summary>记录抵达过的境界序号（只增不减）。</summary>
        public void ObserveRealm(int order)
        {
            if (order > _meta.maxRealmOrder) _meta.maxRealmOrder = order;
        }

        /// <summary>记录当前所在境界（读档/突破后调用）。</summary>
        public void ObserveCurrentRealm() => ObserveRealm(_realms.Order);

        public void ObserveArtifact(string artifactId)
        {
            if (string.IsNullOrEmpty(artifactId)) return;
            if (!_configs.Artifacts.Contains(artifactId)) return;
            if (!_meta.seenArtifacts.Contains(artifactId)) _meta.seenArtifacts.Add(artifactId);
        }

        public void ObserveBoss(string bossId)
        {
            if (string.IsNullOrEmpty(bossId)) return;
            if (!_configs.Bosses.Contains(bossId)) return;
            if (!_meta.seenBosses.Contains(bossId)) _meta.seenBosses.Add(bossId);
        }

        /// <summary>记录遇到过的奇遇（出现即收录，选择与否不影响图鉴）。</summary>
        public void ObserveEncounter(string encounterId)
        {
            if (string.IsNullOrEmpty(encounterId)) return;
            if (!_configs.Encounters.Contains(encounterId)) return;
            if (!_meta.seenEncounters.Contains(encounterId)) _meta.seenEncounters.Add(encounterId);
        }

        // ---------------- 查询 ----------------

        public bool IsRealmDiscovered(RealmRow realm) => realm != null && _meta.maxRealmOrder >= realm.order;

        public bool IsArtifactDiscovered(string artifactId)
            => !string.IsNullOrEmpty(artifactId) && _meta.seenArtifacts.Contains(artifactId);

        public bool IsBossDiscovered(string bossId)
            => !string.IsNullOrEmpty(bossId) && _meta.seenBosses.Contains(bossId);

        public bool IsEncounterDiscovered(string encounterId)
            => !string.IsNullOrEmpty(encounterId) && _meta.seenEncounters.Contains(encounterId);

        /// <summary>某分类的全部条目（表内顺序）。</summary>
        public List<CodexEntry> BuildEntries(int category)
        {
            var entries = new List<CodexEntry>();

            if (category == CodexCategories.Realm)
            {
                foreach (RealmRow realm in _configs.Realms.Rows) entries.Add(BuildRealmEntry(realm));
            }
            else if (category == CodexCategories.Artifact)
            {
                foreach (ArtifactRow artifact in _configs.Artifacts.Rows) entries.Add(BuildArtifactEntry(artifact));
            }
            else if (category == CodexCategories.Boss)
            {
                var bosses = new List<BossRow>();
                foreach (BossRow boss in _configs.Bosses.Rows)
                {
                    // 镇妖塔层主是按层数动态生成的，不占图鉴位
                    if (boss.kind != BossKind.Breakthrough && boss.kind != BossKind.SecretRealm) continue;
                    bosses.Add(boss);
                }

                // 突破劫 + 7 阶秘境怪按境界从低到高排，图鉴页签顺序和玩家推进顺序一致
                bosses.Sort((a, b) => BossOrder(a).CompareTo(BossOrder(b)));
                foreach (BossRow boss in bosses) entries.Add(BuildBossEntry(boss));
            }
            else if (category == CodexCategories.Encounter)
            {
                foreach (EncounterRow encounter in _configs.Encounters.Rows)
                    entries.Add(BuildEncounterEntry(encounter));
            }

            return entries;
        }

        int BossOrder(BossRow boss)
        {
            if (boss == null || string.IsNullOrEmpty(boss.unlockRealm)) return 0;
            return _configs.Realms.TryGet(boss.unlockRealm, out RealmRow realm) ? realm.order : 0;
        }

        public int Total(int category) => BuildEntries(category).Count;

        public int Discovered(int category)
        {
            int count = 0;
            List<CodexEntry> entries = BuildEntries(category);
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i].Discovered) count++;
            }
            return count;
        }

        /// <summary>「已收录 / 总数」，图鉴页签右上角用。</summary>
        public string BuildProgressText(int category) => Discovered(category) + "/" + Total(category);

        // ---------------- 条目拼装 ----------------

        CodexEntry BuildRealmEntry(RealmRow realm)
        {
            bool discovered = IsRealmDiscovered(realm);
            if (!discovered) return new CodexEntry(realm.id, realm.name, "尚未抵达该境界", false);

            string desc = "基础修为 +" + realm.baseCultivationPerSec.ToString("0.##") + "/秒";
            if (realm.id == _realms.CurrentRealmId)
            {
                // 当前所在的大境界额外标出小境界（炼气七层 / 筑基中期 / 大乘境）
                desc += " · 当前所在（" + _realms.DisplayName + "）";
            }
            return new CodexEntry(realm.id, realm.name, desc, true);
        }

        CodexEntry BuildArtifactEntry(ArtifactRow artifact)
        {
            bool discovered = IsArtifactDiscovered(artifact.id);
            bool dropped = artifact.acquireType == 2;

            if (!discovered)
            {
                string hint = dropped
                    ? "击杀「" + BossName(artifact.dropBossId) + "」概率掉落"
                    : "获得该法宝即收录";
                return new CodexEntry(artifact.id, artifact.name, "尚未获得（" + hint + "）", false);
            }

            string desc = dropped
                ? "稀有度 " + Stars(artifact.rarity) +
                  " · 秘境掉落 · 主属性 " + StatIds.DisplayName(artifact.mainStatId)
                : "稀有度 " + Stars(artifact.rarity) +
                  " · 主属性 " + StatIds.DisplayName(artifact.mainStatId);
            return new CodexEntry(artifact.id, artifact.name, desc, true);
        }

        string BossName(string bossId)
        {
            if (string.IsNullOrEmpty(bossId)) return "秘境怪";
            return _configs.Bosses.TryGet(bossId, out BossRow boss) ? boss.name : bossId;
        }

        CodexEntry BuildBossEntry(BossRow boss)
        {
            bool discovered = IsBossDiscovered(boss.id);
            if (!discovered) return new CodexEntry(boss.id, boss.name, "尚未击败", false);

            string desc = "血量 " + NumberFormatter.Format(new BigNumber(boss.hpBase), 0) +
                          " · 限时 " + boss.timeLimitSeconds + "s";
            return new CodexEntry(boss.id, boss.name, desc, true);
        }

        CodexEntry BuildEncounterEntry(EncounterRow encounter)
        {
            bool discovered = IsEncounterDiscovered(encounter.id);
            // 奇遇的名字本身就是内容（「古洞遗府」「心魔劫」），未遇见一律遮住，只留境界门槛做收集提示。
            if (!discovered)
                return new CodexEntry(encounter.id, "？？？", "尚未遇到（第 " + encounter.minRealmOrder + " 重后可能出现）", false);

            string desc = encounter.desc;
            if (!string.IsNullOrEmpty(encounter.chainName))
                desc = "【" + encounter.chainName + " " + encounter.chainStep + "/" + encounter.chainTotal + "】" + desc;

            string stars = EncounterRarity.Stars(encounter.rarity);
            if (!string.IsNullOrEmpty(stars)) desc = stars + desc;

            return new CodexEntry(encounter.id, encounter.name, desc, true);
        }

        static string Stars(int rarity)
        {
            int count = rarity < 1 ? 1 : (rarity > 5 ? 5 : rarity);
            var sb = new StringBuilder(count);
            for (int i = 0; i < count; i++) sb.Append('★');
            return sb.ToString();
        }
    }
}
