using System;
using UnityEngine;

namespace Game.Data
{
    /// <summary>
    /// 配置清单：持有所有 JSON 表的直接引用。
    ///
    /// 为什么需要它：JSON 放在 Assets/_Project/Data/Json 下，运行时无法按路径加载
    /// （按路径只能走 Resources，而 Resources 会无条件全量进包，违背目录规范）。
    /// 用一个 SO 持有 TextAsset 引用，引导场景/预制体引用这个 SO，
    /// 引擎就会把这些 JSON 一起打进包，且只打进被引用到的表。
    ///
    /// 这个资产由「Tools/配置/导出全部表」自动生成与维护，不要手改。
    /// </summary>
    [Serializable]
    public class ConfigManifest : ScriptableObject
    {
        public TextAsset realm;
        public TextAsset skill;
        public TextAsset skillSet;
        public TextAsset artifact;
        public TextAsset boss;
        public TextAsset building;
        public TextAsset gameConfig;
        public TextAsset talent;
        public TextAsset pill;
        public TextAsset pillEffect;
        public TextAsset pillIngredient;
        public TextAsset shopItem;
        public TextAsset tower;
        public TextAsset quest;
        public TextAsset encounter;
        public TextAsset encounterOption;
        public TextAsset herb;
        public TextAsset caveExpansion;
        public TextAsset ascensionCodex;
        public TextAsset artifactAffixTier;
        public TextAsset artifactDecomposeRule;
        public TextAsset artifactFuseRate;
    }
}
