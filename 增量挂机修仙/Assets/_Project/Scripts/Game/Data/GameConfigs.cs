using System;
using Game.Framework.Config;

namespace Game.Data
{
    /// <summary>
    /// 所有配置表的集合。运行时只通过它取表，不在各处散落 LoadFromTextAsset。
    /// 由 GameBootstrap 在启动时从 ConfigManifest 构建一次。
    /// </summary>
    public sealed class GameConfigs
    {
        public GameConfigs(
            ConfigTable<RealmRow> realms,
            ConfigTable<SkillRow> skills,
            ConfigTable<SkillSetRow> skillSets,
            ConfigTable<ArtifactRow> artifacts,
            ConfigTable<BossRow> bosses,
            ConfigTable<BuildingRow> buildings,
            ConfigTable<GameConfigRow> gameConfig,
            ConfigTable<TalentRow> talents,
            ConfigTable<PillRow> pills,
            ConfigTable<PillEffectRow> pillEffects,
            ConfigTable<PillIngredientRow> pillIngredients,
            ConfigTable<ShopItemRow> shopItems,
            ConfigTable<TowerRow> towers,
            ConfigTable<QuestRow> quests,
            ConfigTable<EncounterRow> encounters,
            ConfigTable<EncounterOptionRow> encounterOptions,
            ConfigTable<HerbRow> herbs,
            ConfigTable<CaveExpansionRow> caveExpansions,
            ConfigTable<CodexRow> ascensionCodex,
            ConfigTable<AffixTierRow> artifactAffixTiers,
            ConfigTable<DecomposeRuleRow> artifactDecomposeRules,
            ConfigTable<FuseRateRow> artifactFuseRates)
        {
            Realms = realms ?? throw new ArgumentNullException(nameof(realms));
            Skills = skills ?? throw new ArgumentNullException(nameof(skills));
            SkillSets = skillSets ?? throw new ArgumentNullException(nameof(skillSets));
            Artifacts = artifacts ?? throw new ArgumentNullException(nameof(artifacts));
            Bosses = bosses ?? throw new ArgumentNullException(nameof(bosses));
            Buildings = buildings ?? throw new ArgumentNullException(nameof(buildings));
            GameConfig = gameConfig ?? throw new ArgumentNullException(nameof(gameConfig));
            Talents = talents ?? throw new ArgumentNullException(nameof(talents));
            Pills = pills ?? throw new ArgumentNullException(nameof(pills));
            PillEffects = pillEffects ?? throw new ArgumentNullException(nameof(pillEffects));
            PillIngredients = pillIngredients ?? throw new ArgumentNullException(nameof(pillIngredients));
            ShopItems = shopItems ?? throw new ArgumentNullException(nameof(shopItems));
            Towers = towers ?? throw new ArgumentNullException(nameof(towers));
            Quests = quests ?? throw new ArgumentNullException(nameof(quests));
            Encounters = encounters ?? throw new ArgumentNullException(nameof(encounters));
            EncounterOptions = encounterOptions ?? throw new ArgumentNullException(nameof(encounterOptions));
            Herbs = herbs ?? throw new ArgumentNullException(nameof(herbs));
            CaveExpansions = caveExpansions ?? throw new ArgumentNullException(nameof(caveExpansions));
            AscensionCodex = ascensionCodex ?? throw new ArgumentNullException(nameof(ascensionCodex));
            ArtifactAffixTiers = artifactAffixTiers ?? throw new ArgumentNullException(nameof(artifactAffixTiers));
            ArtifactDecomposeRules = artifactDecomposeRules ?? throw new ArgumentNullException(nameof(artifactDecomposeRules));
            ArtifactFuseRates = artifactFuseRates ?? throw new ArgumentNullException(nameof(artifactFuseRates));
        }

        public ConfigTable<RealmRow> Realms { get; }
        public ConfigTable<SkillRow> Skills { get; }

        /// <summary>功法套装表：三槽同 setId 时按本表百分比放大套内效果。</summary>
        public ConfigTable<SkillSetRow> SkillSets { get; }
        public ConfigTable<ArtifactRow> Artifacts { get; }
        public ConfigTable<BossRow> Bosses { get; }
        public ConfigTable<BuildingRow> Buildings { get; }
        public ConfigTable<GameConfigRow> GameConfig { get; }
        public ConfigTable<TalentRow> Talents { get; }
        public ConfigTable<PillRow> Pills { get; }

        /// <summary>丹药效果子表（一味丹药多条效果，按 pillId 归属）。</summary>
        public ConfigTable<PillEffectRow> PillEffects { get; }

        /// <summary>丹药材料子表（一味丹药多种主药，按 pillId 归属）。</summary>
        public ConfigTable<PillIngredientRow> PillIngredients { get; }
        public ConfigTable<ShopItemRow> ShopItems { get; }
        public ConfigTable<TowerRow> Towers { get; }
        public ConfigTable<QuestRow> Quests { get; }
        public ConfigTable<EncounterRow> Encounters { get; }

        /// <summary>奇遇选项（多选项奇遇，按 encounterId 归属）。</summary>
        public ConfigTable<EncounterOptionRow> EncounterOptions { get; }
        public ConfigTable<HerbRow> Herbs { get; }
        public ConfigTable<CaveExpansionRow> CaveExpansions { get; }

        /// <summary>修炼图鉴：飞升台用天赋点一次性买断的永久加成表。</summary>
        public ConfigTable<CodexRow> AscensionCodex { get; }

        /// <summary>法宝词条档位表（T3）：普通/优秀/完美三档权重与数值。</summary>
        public ConfigTable<AffixTierRow> ArtifactAffixTiers { get; }

        /// <summary>法宝分解经济表：按品级的分解灵石收益。</summary>
        public ConfigTable<DecomposeRuleRow> ArtifactDecomposeRules { get; }

        /// <summary>法宝融合附生率表（设计 §4.3）：按品级差查基础附生率。</summary>
        public ConfigTable<FuseRateRow> ArtifactFuseRates { get; }

        /// <summary>全局参数（整张表只有 default 一行）。</summary>
        public GameConfigRow Settings => GameConfig.Get("default");

        /// <summary>从配置清单构建所有表。缺任何一张表都会立刻抛异常。</summary>
        public static GameConfigs Load(ConfigManifest manifest)
        {
            if (manifest == null) throw new ArgumentNullException(nameof(manifest));

            return new GameConfigs(
                ConfigLoader.LoadFromTextAsset<RealmRow>(manifest.realm, r => r.id, "Realm"),
                ConfigLoader.LoadFromTextAsset<SkillRow>(manifest.skill, r => r.id, "Skill"),
                ConfigLoader.LoadFromTextAsset<SkillSetRow>(manifest.skillSet, r => r.id, "SkillSet"),
                ConfigLoader.LoadFromTextAsset<ArtifactRow>(manifest.artifact, r => r.id, "Artifact"),
                ConfigLoader.LoadFromTextAsset<BossRow>(manifest.boss, r => r.id, "Boss"),
                ConfigLoader.LoadFromTextAsset<BuildingRow>(manifest.building, r => r.id, "Building"),
                ConfigLoader.LoadFromTextAsset<GameConfigRow>(manifest.gameConfig, r => r.id, "GameConfig"),
                ConfigLoader.LoadFromTextAsset<TalentRow>(manifest.talent, r => r.id, "Talent"),
                ConfigLoader.LoadFromTextAsset<PillRow>(manifest.pill, r => r.id, "Pill"),
                ConfigLoader.LoadFromTextAsset<PillEffectRow>(manifest.pillEffect, r => r.id, "PillEffect"),
                ConfigLoader.LoadFromTextAsset<PillIngredientRow>(manifest.pillIngredient, r => r.id, "PillIngredient"),
                ConfigLoader.LoadFromTextAsset<ShopItemRow>(manifest.shopItem, r => r.id, "ShopItem"),
                ConfigLoader.LoadFromTextAsset<TowerRow>(manifest.tower, r => r.id, "Tower"),
                ConfigLoader.LoadFromTextAsset<QuestRow>(manifest.quest, r => r.id, "Quest"),
                ConfigLoader.LoadFromTextAsset<EncounterRow>(manifest.encounter, r => r.id, "Encounter"),
                ConfigLoader.LoadFromTextAsset<EncounterOptionRow>(manifest.encounterOption, r => r.id, "EncounterOption"),
                ConfigLoader.LoadFromTextAsset<HerbRow>(manifest.herb, r => r.id, "Herb"),
                ConfigLoader.LoadFromTextAsset<CaveExpansionRow>(manifest.caveExpansion, r => r.id, "CaveExpansion"),
                ConfigLoader.LoadFromTextAsset<CodexRow>(manifest.ascensionCodex, r => r.id, "AscensionCodex"),
                ConfigLoader.LoadFromTextAsset<AffixTierRow>(manifest.artifactAffixTier, r => r.id, "ArtifactAffixTier"),
                ConfigLoader.LoadFromTextAsset<DecomposeRuleRow>(manifest.artifactDecomposeRule, r => r.id, "ArtifactDecomposeRule"),
                ConfigLoader.LoadFromTextAsset<FuseRateRow>(manifest.artifactFuseRate, r => r.id, "ArtifactFuseRate"));
        }
    }
}
