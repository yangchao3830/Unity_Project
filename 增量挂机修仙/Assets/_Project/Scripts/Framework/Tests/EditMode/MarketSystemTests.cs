using System;
using Game.Core;
using Game.Data;
using Game.Framework.Numbers;
using NUnit.Framework;
using UnityEditor;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 坊市系统验收（Docs/09，2026-12-04）：货架生成过滤与保底槽、刷新计费与免费重置、
    /// 摸奖双保底、单向灵石→修为的成本/冷却、成品法宝/功法购买入库存、背包上限、飞升清零。
    /// 随机相关用例通过替换 RandomSource 或把保底计数拨到阈值边缘来固定结论。
    /// </summary>
    public class MarketSystemTests
    {
        static GameConfigs LoadConfigs()
        {
            var manifest = AssetDatabase.LoadAssetAtPath<ConfigManifest>("Assets/_Project/Data/Json/ConfigManifest.asset");
            Assert.That(manifest, Is.Not.Null, "找不到 ConfigManifest，请先执行 Tools/配置/导出全部表");
            return GameConfigs.Load(manifest);
        }

        static GameSession NewSession(GameSaveData save = null) => GameSession.Create(LoadConfigs(), save);

        static SkillRow Row(GameSession session, string id)
        {
            Assert.That(session.Configs.Skills.TryGet(id, out var row), Is.True, $"配置缺少功法 {id}");
            return row;
        }

        [Test]
        public void StockGeneration_FiveSlotsPerTab_GuaranteedRealmPillAtSlot0()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, 1000);

            var pills = session.Market.GetStock(MarketSystem.TabPills);
            Assert.That(pills.Count, Is.EqualTo(5));
            Assert.That(pills[0].Kind, Is.EqualTo(MarketEntryKind.Pill));
            Assert.That(pills[0].ItemId, Is.EqualTo("pill_juqi"), "炼气境主力丹药应为聚气丹");

            BigNumber craft = session.Pills.GetCraftCost("pill_juqi");
            Assert.That(pills[0].Price.ToDouble(),
                Is.EqualTo(craft.ToDouble() * 4).Within(1e-6),
                "保底槽必须是严格 4 倍应急价");

            var artifacts = session.Market.GetStock(MarketSystem.TabArtifacts);
            Assert.That(artifacts.Count, Is.EqualTo(5));
            Assert.That(artifacts, Has.All.Matches<MarketSystem.StockItem>(i =>
                i.Kind == MarketEntryKind.Artifact || i.Kind == MarketEntryKind.Empty));

            var skills = session.Market.GetStock(MarketSystem.TabSkills);
            Assert.That(skills.Count, Is.EqualTo(5));
            Assert.That(skills, Has.All.Matches<MarketSystem.StockItem>(i =>
                i.Kind == MarketEntryKind.Skill || i.Kind == MarketEntryKind.Empty));
        }

        [Test]
        public void StockGeneration_SkillSlots_IncludeOwnedSkills_ForRepeatPurchase()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, 100000);

            // 首次购买：进入拥有集（1 本）
            var before = session.Market.GetStock(MarketSystem.TabSkills);
            MarketSystem.StockItem first = before.Find(i => i.Kind == MarketEntryKind.Skill && i.CanBuy);
            Assert.That(first, Is.Not.Null, "新会话应有已解锁功法可上架");

            Assert.That(session.Market.TryBuy(MarketSystem.TabSkills, first.Slot), Is.True);
            Assert.That(session.SkillLoadout.IsOwned(first.ItemId), Is.True, "购买后功法应入拥有集");
            Assert.That(session.SkillLoadout.GetCopies(first.ItemId), Is.EqualTo(1), "首次购买获得 1 本");

            // 重复购买同一本：只增加副本，不影响等级与装备
            Assert.That(session.SkillLoadout.TryBuyCopy(Row(session, first.ItemId)), Is.True);
            Assert.That(session.SkillLoadout.GetCopies(first.ItemId), Is.EqualTo(2), "重复购买应增加副本");

            // 刷新后货架仍须有货（已拥有功法同样上架，不再是「买完即消失」的图鉴式）
            Assert.That(session.Market.TryManualRefresh(), Is.True);
            var after = session.Market.GetStock(MarketSystem.TabSkills);
            Assert.That(after.TrueForAll(i => i.Kind == MarketEntryKind.Skill), Is.True,
                "功法货架应始终有货（全部 30 本功法都进池）");
        }

        [Test]
        public void StockGeneration_SkillTier_FollowsWeightTable_EvenBelowUnlockRealm()
        {
            var session = NewSession();
            session.Market.RandomSource = () => 0.9999; // 骰到最高品级（仙品）

            var skills = session.Market.GetStock(MarketSystem.TabSkills);
            Assert.That(skills.Exists(i => i.Kind == MarketEntryKind.Skill && i.Tier == 4), Is.True,
                "炼气境也应能按权重表刷出仙品功法（境界不再是上架门槛）");
            Assert.That(skills.Exists(i => i.CanBuy), Is.True,
                "刷出的功法应可购买（baseCost 即价格门槛）");
        }

        [Test]
        public void ManualRefresh_EscalatesCost_ByStreak()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, 100000);

            double baseCost = session.Market.GetRefreshCost().ToDouble();
            Assert.That(baseCost, Is.EqualTo(30).Within(1e-6), "炼气突破成本 3000 × 1% = 30");

            Assert.That(session.Market.TryManualRefresh(), Is.True);
            Assert.That(session.Market.GetRefreshCost().ToDouble(),
                Is.EqualTo(baseCost * 1.6).Within(1e-6), "第二刷应 ×1.6");

            session.Save.run.marketRefreshStreak = 20;
            double capped = session.Market.GetRefreshCost().ToDouble();
            Assert.That(capped, Is.EqualTo(baseCost * 8).Within(1e-3), "连刷费用封顶 ×8");
        }

        [Test]
        public void ManualRefresh_InsufficientStones_FailsWithoutChange()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, 10);

            Assert.That(session.Market.TryManualRefresh(), Is.False);
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(), Is.EqualTo(10).Within(1e-6));
            Assert.That(session.Market.RefreshStreak, Is.EqualTo(0));
        }

        [Test]
        public void ManualRefresh_KeepsFreeRefreshCountdown()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, 100000);

            // 先取一次货架，确保免费刷新倒计时已初始化（新档首次可能处于「已到期」状态）
            _ = session.Market.GetStock(MarketSystem.TabPills);
            long before = session.Market.FreeRefreshAtTicks;

            Assert.That(session.Market.TryManualRefresh(), Is.True);
            Assert.That(session.Market.FreeRefreshAtTicks, Is.EqualTo(before),
                "手动刷新不得重置免费刷新倒计时");

            Assert.That(session.Market.TryManualRefresh(), Is.True);
            Assert.That(session.Market.FreeRefreshAtTicks, Is.EqualTo(before),
                "连续手动刷新同样不推进免费刷新时间");
        }

        [Test]
        public void FreeRefresh_AfterExpiry_Regenerates_AndResetsStreak()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, 100000);
            Assert.That(session.Market.TryManualRefresh(), Is.True);
            Assert.That(session.Market.TryManualRefresh(), Is.True);
            Assert.That(session.Market.RefreshStreak, Is.EqualTo(2));

            session.Save.run.marketFreeRefreshUtcTicks = DateTime.UtcNow.Ticks - 1;
            _ = session.Market.GetStock(MarketSystem.TabPills); // 到期后取货架触发免费重生成

            Assert.That(session.Market.RefreshStreak, Is.EqualTo(0), "免费刷新应重置连刷计数");
            Assert.That(session.Market.GetRefreshCost().ToDouble(), Is.EqualTo(30).Within(1e-6));
        }

        [Test]
        public void Gacha_SpendsRealmCost()
        {
            var session = NewSession();
            session.Market.RandomSource = () => 0.99; // 稳定落在大奖档（非返现），排除退款干扰
            session.Currencies.Set(CurrencyIds.SpiritStone, 128);

            MarketSystem.GachaResult result = session.Market.TryGacha();
            Assert.That(result, Is.Not.Null);
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(), Is.EqualTo(0).Within(1e-6));

            session.Currencies.Set(CurrencyIds.SpiritStone, 100);
            Assert.That(session.Market.TryGacha(), Is.Null, "灵石不足时不得开抽");
        }

        [Test]
        public void Gacha_PitySkill_ForcesUpperTierSkill_AndResetsCounter()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, 100000);
            session.Save.run.marketGachaPityRare = 9; // 下一抽必触发保底

            int copiesBefore = 0;
            foreach (SkillRow row in session.Configs.Skills.Rows)
                if (row.quality == 2) copiesBefore += session.SkillLoadout.GetCopies(row.id);

            MarketSystem.GachaResult result = session.Market.TryGacha();
            Assert.That(result, Is.Not.Null);
            Assert.That(result.IsSkill, Is.True, "第 10 抽必须出功法");
            Assert.That(result.Tier, Is.EqualTo(2), "功法保底固定上品（蓝）");

            int copiesAfter = 0;
            foreach (SkillRow row in session.Configs.Skills.Rows)
                if (row.quality == 2) copiesAfter += session.SkillLoadout.GetCopies(row.id);
            Assert.That(copiesAfter, Is.EqualTo(copiesBefore + 1), "上品功法副本 +1");
            Assert.That(session.Save.run.marketGachaPityRare, Is.EqualTo(0), "触发后保底计数清零");
        }

        [Test]
        public void Gacha_PityArtifact_ForcesArtifactInstance()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, 100000);
            int instancesBefore = session.Save.meta.artifactInstances.Count;
            session.Save.run.marketGachaPityArtifact = 49;

            MarketSystem.GachaResult result = session.Market.TryGacha();
            Assert.That(result, Is.Not.Null);
            Assert.That(result.IsArtifact, Is.True, "第 50 抽必须出成品法宝");
            Assert.That(session.Save.meta.artifactInstances.Count, Is.EqualTo(instancesBefore + 1));
            Assert.That(session.Save.run.marketGachaPityArtifact, Is.EqualTo(0));
        }

        [Test]
        public void Convert_Small_GrantsRequirementShare_AtCurrentRealm()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, 1000);

            double requirement = session.Realms.GetBreakthroughRequirement().ToDouble();
            double cultivationBefore = session.Currencies.Get(CurrencyIds.Cultivation).ToDouble();

            Assert.That(session.Market.TryConvert(0, out BigNumber gain), Is.True);
            Assert.That(gain.ToDouble(), Is.EqualTo(requirement * 0.0025).Within(1), "小额档 = 当前大境界突破需求 × 0.25%");
            Assert.That(session.Currencies.Get(CurrencyIds.Cultivation).ToDouble(),
                Is.EqualTo(cultivationBefore + gain.ToDouble()).Within(1e-6));
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(),
                Is.EqualTo(1000 - 30).Within(1e-6), "小额档花费 = 突破成本 3000 × 1%");
        }

        [Test]
        public void Convert_SharesAreStable_AcrossRealms()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, 1000000000);

            // 低境界与高境界的大额档都应严格等于各自突破需求的 15%，不再随秒产漂移。
            session.Realms.SetRealm("realm_01");
            Assert.That(session.Market.GetConvertGain(2).ToDouble(), Is.EqualTo(3000 * 0.15).Within(1));
            session.Realms.SetRealm("realm_06");
            Assert.That(session.Market.GetConvertGain(2).ToDouble(), Is.EqualTo(2680000 * 0.15).Within(1));
        }

        [Test]
        public void Convert_Mid_CooldownBlocksRepeat_ButSmallStaysFree()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, 1000000);

            Assert.That(session.Market.TryConvert(1, out _), Is.True);
            Assert.That(session.Market.TryConvert(1, out _), Is.False, "中额档 10 分钟冷却内不得重复兑换");
            Assert.That(session.Market.TryConvert(0, out _), Is.True, "小额档无冷却，不受影响");

            session.Save.run.marketConvertMidReadyUtcTicks = DateTime.UtcNow.Ticks - 1;
            Assert.That(session.Market.TryConvert(1, out _), Is.True, "冷却过期后可再兑换");
        }

        [Test]
        public void Convert_InsufficientStones_Fails()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, 10);
            Assert.That(session.Market.TryConvert(0, out BigNumber gain), Is.False);
            Assert.That(gain.IsZero, Is.True);
        }

        [Test]
        public void BuyArtifact_CreatesInstance_AndMarksSeen_AndCostsTierPrice()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, 1000000);

            var stock = session.Market.GetStock(MarketSystem.TabArtifacts);
            MarketSystem.StockItem target = stock.Find(i => i.Kind == MarketEntryKind.Artifact);
            Assert.That(target, Is.Not.Null, "新会话全法宝未收集，必有成品上架");

            int instancesBefore = session.Save.meta.artifactInstances.Count;
            double stonesBefore = session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble();

            Assert.That(session.Market.TryBuy(MarketSystem.TabArtifacts, target.Slot), Is.True);
            Assert.That(session.Save.meta.artifactInstances.Count, Is.EqualTo(instancesBefore + 1));
            Assert.That(session.Save.meta.artifactInstances[instancesBefore].id, Is.EqualTo(target.ItemId));
            Assert.That(session.Save.meta.seenArtifacts, Does.Contain(target.ItemId));
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(),
                Is.EqualTo(stonesBefore - target.Price.ToDouble()).Within(1e-6));

            // 已收集成品允许再次上架与购买（2026-12-05 移除法宝碎片：重复法宝是融合素材的唯一来源），
            // 卖出只回收品级定价 30%，买→卖必亏，不存在套利空间
            Assert.That(session.Market.GetStock(MarketSystem.TabArtifacts)
                .Find(i => i.Kind == MarketEntryKind.Artifact && i.Slot == target.Slot), Is.Null,
                "买空的槽位在下次刷新前保持缺货");
        }

        [Test]
        public void ArtifactStock_FallsBackToCollected_WhenCodexComplete()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, 1000000);

            // 全图鉴收齐（此前法宝页 5 格会全部变成「暂无商品」）
            foreach (ArtifactRow row in session.Configs.Artifacts.Rows)
            {
                if (!session.Save.meta.seenArtifacts.Contains(row.id)) session.Save.meta.seenArtifacts.Add(row.id);
            }

            Assert.That(session.Market.TryManualRefresh(), Is.True);

            var stock = session.Market.GetStock(MarketSystem.TabArtifacts);
            Assert.That(stock.Count, Is.EqualTo(5));
            Assert.That(stock, Has.All.Matches<MarketSystem.StockItem>(i => i.Kind == MarketEntryKind.Artifact),
                "全收集后货架仍须上架成品，不得留空");
            Assert.That(stock, Has.All.Matches<MarketSystem.StockItem>(i => i.CanBuy),
                "已收集成品同样可购买（生成重复实例）");

            MarketSystem.StockItem target = stock[0];
            int before = session.Save.meta.artifactInstances.Count;
            Assert.That(session.Market.TryBuy(MarketSystem.TabArtifacts, target.Slot), Is.True);
            Assert.That(session.Save.meta.artifactInstances.Count, Is.EqualTo(before + 1));
            Assert.That(session.Save.meta.artifactInstances[before].id, Is.EqualTo(target.ItemId));
        }

        [Test]
        public void LegacyEmptyArtifactShelf_IsHealedOnLoad()
        {
            var broken = NewSession();
            broken.Market.GetStock(MarketSystem.TabArtifacts); // 先有一条正常货架
            foreach (MarketStockEntry entry in broken.Save.run.marketStock)
            {
                if (entry == null || entry.tab != MarketSystem.TabArtifacts) continue;
                entry.kind = (int)MarketEntryKind.Empty;
                entry.itemId = string.Empty;
            }

            // 重新载入（新会话）时兜底检查只跑一次：法宝页整页缺货应被免费重排
            var reloaded = NewSession(broken.Save);
            var stock = reloaded.Market.GetStock(MarketSystem.TabArtifacts);
            Assert.That(stock.Count, Is.EqualTo(5));
            Assert.That(stock, Has.All.Matches<MarketSystem.StockItem>(i => i.Kind == MarketEntryKind.Artifact),
                "老档里整页缺货的法宝货架应在载入后重排，不得继续显示「暂无商品」");
        }

        [Test]
        public void LegacyEmptySkillShelf_IsHealedOnLoad()
        {
            var broken = NewSession();
            broken.Market.GetStock(MarketSystem.TabSkills); // 先有一条正常货架
            foreach (MarketStockEntry entry in broken.Save.run.marketStock)
            {
                if (entry == null || entry.tab != MarketSystem.TabSkills) continue;
                entry.kind = (int)MarketEntryKind.Empty;
                entry.itemId = string.Empty;
            }

            // 老档（功法全部已拥有时整页缺货）载入后应免费重排
            var reloaded = NewSession(broken.Save);
            var stock = reloaded.Market.GetStock(MarketSystem.TabSkills);
            Assert.That(stock.Count, Is.EqualTo(5));
            Assert.That(stock, Has.All.Matches<MarketSystem.StockItem>(i => i.Kind == MarketEntryKind.Skill),
                "老档里整页缺货的功法货架应在载入后重排");
        }

        [Test]
        public void BuyPill_RespectsMaxCarry()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, 1000000);
            Assert.That(session.Inventory.TryAdd("pill_juqi", 99), Is.True, "聚气丹 maxCarry=99");

            // 槽 0 即聚气丹（炼气境），背包已满 → 购买失败且不扣灵石
            Assert.That(session.Market.TryBuy(MarketSystem.TabPills, 0), Is.False);
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(), Is.EqualTo(1000000).Within(1e-6));

            Assert.That(session.Inventory.TryRemove("pill_juqi", 1), Is.True);
            Assert.That(session.Market.TryBuy(MarketSystem.TabPills, 0), Is.True);
            Assert.That(session.Inventory.Get("pill_juqi"), Is.EqualTo(99));
        }

        [Test]
        public void ResetForAscension_ClearsAllMarketState()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, 1000000);
            Assert.That(session.Market.TryManualRefresh(), Is.True);
            session.Market.TryGacha();
            session.Market.TryConvert(1, out _);

            session.Market.ResetForAscension();

            Assert.That(session.Save.run.marketStock.Count, Is.EqualTo(0));
            Assert.That(session.Market.RefreshStreak, Is.EqualTo(0));
            Assert.That(session.Save.run.marketGachaPityRare, Is.EqualTo(0));
            Assert.That(session.Save.run.marketGachaPityArtifact, Is.EqualTo(0));
            Assert.That(session.Save.run.marketConvertMidReadyUtcTicks, Is.EqualTo(0));
        }

        [Test]
        public void EnsureMarketState_FillsMissingFields()
        {
            var save = new GameSaveData();
            save.run.marketStock = null;
            save.EnsureMarketState();

            Assert.That(save.run.marketStock, Is.Not.Null);
            Assert.That(save.run.marketFreeRefreshUtcTicks, Is.GreaterThan(0));
        }

        [Test]
        public void SellArtifact_Refunds30PercentTierPrice_AndKeepsCodexSeen()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, 1000000);

            var stock = session.Market.GetStock(MarketSystem.TabArtifacts);
            MarketSystem.StockItem target = stock.Find(i => i.Kind == MarketEntryKind.Artifact);
            Assert.That(target, Is.Not.Null);
            Assert.That(session.Market.TryBuy(MarketSystem.TabArtifacts, target.Slot), Is.True);

            double expectedSell = session.Market.GetArtifactSellValue(target.ItemId).ToDouble();
            Assert.That(expectedSell,
                Is.EqualTo(target.Price.ToDouble() * 0.3).Within(target.Price.ToDouble() * 0.3 * 1e-6),
                "卖出价 = 品级定价 × 30%");
            Assert.That(session.Market.GetSellableArtifactCount(target.ItemId), Is.EqualTo(1));

            session.Currencies.Set(CurrencyIds.SpiritStone, 0); // 清零便于精确断言返还额
            Assert.That(session.Market.TrySellArtifact(session.Save.meta.artifactInstances[0].uid), Is.True);
            Assert.That(session.Save.meta.artifactInstances.Count, Is.EqualTo(0), "实例已移除");
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(),
                Is.EqualTo(expectedSell).Within(1e-6), "灵石从 0 起步，卖出后应恰为返还额");
            Assert.That(session.Save.meta.seenArtifacts, Does.Contain(target.ItemId), "图鉴曾拥有不撤销");
        }

        [Test]
        public void SellArtifact_EquippedUid_Refused()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, 1000000);

            var stock = session.Market.GetStock(MarketSystem.TabArtifacts);
            MarketSystem.StockItem target = stock.Find(i => i.Kind == MarketEntryKind.Artifact);
            Assert.That(target, Is.Not.Null);
            Assert.That(session.Market.TryBuy(MarketSystem.TabArtifacts, target.Slot), Is.True);

            long uid = session.Save.meta.artifactInstances[0].uid;
            session.Save.run.equippedArtifactIds[0] = uid.ToString(); // 模拟 T4 上阵

            Assert.That(session.Market.TrySellArtifact(uid), Is.False, "上阵法宝不可卖");
            Assert.That(session.Save.meta.artifactInstances.Count, Is.EqualTo(1));
            Assert.That(session.Market.GetSellableArtifactCount(target.ItemId), Is.EqualTo(0));
        }

        [Test]
        public void SellSkill_SellsOneCopy_LastCopyUnequipsAndClearsLevel()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, 100000);
            Assert.That(session.SkillLoadout.TryAcquire(Row(session, "skill_tuna_auto")), Is.True);
            Assert.That(session.Upgrades.TryUpgrade("skill_tuna_auto"), Is.True);
            Assert.That(session.Upgrades.TryUpgrade("skill_tuna_auto"), Is.True);
            Assert.That(session.SkillLoadout.TryBuyCopy(Row(session, "skill_tuna_auto")), Is.True, "再囤一本");

            var row = Row(session, "skill_tuna_auto");
            double copyValue = session.SkillLoadout.GetCopySellValue(row).ToDouble();
            double upgradeRefund = session.SkillLoadout.GetRefundAmount(row).ToDouble();
            Assert.That(copyValue, Is.GreaterThan(0));
            Assert.That(upgradeRefund, Is.GreaterThan(0));
            Assert.That(session.SkillLoadout.GetSellValue(row).ToDouble(),
                Is.EqualTo(copyValue).Within(1e-6), "多本时只回收单本获得价 30%");

            double stonesBefore = session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble();
            Assert.That(session.SkillLoadout.TrySell("skill_tuna_auto"), Is.True);

            Assert.That(session.SkillLoadout.GetCopies("skill_tuna_auto"), Is.EqualTo(1), "卖出一本后仍持有 1 本");
            Assert.That(session.SkillLoadout.IsOwned("skill_tuna_auto"), Is.True);
            Assert.That(session.Upgrades.GetLevel("skill_tuna_auto"), Is.EqualTo(2), "非最后一本不清等级");
            Assert.That(session.SkillLoadout.IsEquipped("skill_tuna_auto"), Is.True, "非最后一本不下槽");
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(),
                Is.EqualTo(stonesBefore + copyValue).Within(1e-6));

            // 卖最后一本：额外返还累计升级消耗 80%，自动下槽、等级清零
            double lastValue = session.SkillLoadout.GetSellValue(row).ToDouble();
            Assert.That(lastValue, Is.EqualTo(copyValue + upgradeRefund).Within(1),
                "最后一本额外返还 80% 累计升级消耗（返还额整体取整）");
            stonesBefore = session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble();
            Assert.That(session.SkillLoadout.TrySell("skill_tuna_auto"), Is.True);
            Assert.That(session.SkillLoadout.IsOwned("skill_tuna_auto"), Is.False);
            Assert.That(session.Upgrades.GetLevel("skill_tuna_auto"), Is.EqualTo(0), "卖出最后一本后等级清零");
            Assert.That(session.SkillLoadout.GetEquipped(1), Is.Empty, "卖出最后一本后自动下槽");
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(),
                Is.EqualTo(stonesBefore + lastValue).Within(1e-6));
        }

        [Test]
        public void SellSkill_NotOwned_Fails()
        {
            var session = NewSession();
            Assert.That(session.SkillLoadout.TrySell("skill_tuna_auto"), Is.False);
        }

        [Test]
        public void StockGeneration_AllSkillsOwned_SkillShelfStillStocked()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, 100000);

            // 全部功法已拥有后，功法货架仍须上架（允许重复购买副本），不再出现整页缺货。
            foreach (SkillRow row in session.Configs.Skills.Rows)
                session.SkillLoadout.GrantOwned(row.id);

            Assert.That(session.Market.TryManualRefresh(), Is.True);

            var skills = session.Market.GetStock(MarketSystem.TabSkills);
            Assert.That(skills.Count, Is.EqualTo(5));
            Assert.That(skills.TrueForAll(i => i.Kind == MarketEntryKind.Skill), Is.True,
                "全部拥有后功法货架仍须上架可重复购买的功法");
            Assert.That(skills.TrueForAll(i => i.CanBuy), Is.True, "已拥有功法同样可购买（增加副本）");
        }

        [Test]
        public void EnsureSkillCopies_MigratesLegacySkillOwned_ToSingleCopy()
        {
            var save = new GameSaveData();
            save.run.skillOwned.Add("skill_tuna_auto");
            save.run.skillOwned.Add("skill_tuna_tap");

            save.EnsureSkillCopies();

            Assert.That(save.run.skillOwned, Is.Empty, "迁移后清空旧字段");
            Assert.That(save.run.skillCopies.Count, Is.EqualTo(2));

            var session = NewSession(save);
            Assert.That(session.SkillLoadout.IsOwned("skill_tuna_auto"), Is.True);
            Assert.That(session.SkillLoadout.GetCopies("skill_tuna_auto"), Is.EqualTo(1));
            Assert.That(session.SkillLoadout.GetCopies("skill_tuna_tap"), Is.EqualTo(1));
        }

        [Test]
        public void FreeRefreshInterval_RegeneratesStock_WithTenMinuteWindow()
        {
            var session = NewSession();
            session.Save.run.marketFreeRefreshUtcTicks = 0;
            session.Market.EnsureStockReady();

            long remainTicks = session.Save.run.marketFreeRefreshUtcTicks - DateTime.UtcNow.Ticks;
            Assert.That(TimeSpan.FromTicks(remainTicks).TotalMinutes, Is.EqualTo(10).Within(0.5),
                "免费刷新窗口应为 10 分钟");
        }
    }
}
