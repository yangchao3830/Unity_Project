using System;
using System.Collections.Generic;
using System.Globalization;
using Game.Data;
using Game.Framework.Numbers;
using Game.Framework.Systems;

namespace Game.Core
{
    /// <summary>Shelf entry kind (persisted as int).</summary>
    public enum MarketEntryKind
    {
        Pill = 0,
        Artifact = 1,
        Skill = 2,
        // 3 is retired (old artifact-shard pack): keep the gap so int values in old saves stay aligned.
        Empty = 4
    }

    /// <summary>
    /// Market system (Docs/09_坊市模块设计方案_v1.0.md, finalized 2026-12-04):
    /// - Three shelves (pills / artifacts / skills) with N slots each; tier weights (common / fine / rare / immortal) are looked up by realm order;
    ///   pill slot 1 always stocks the current realm's main pill at exactly 4x craft price (legacy emergency channel);
    /// - Global refresh: free timer (30 min) + manual escalating price (breakthrough cost x1% x1.6^streak, capped at x8);
    ///   manual refresh keeps the streak, only a free refresh resets it;
    /// - Buying a finished item: artifacts create an inventory instance and light up the codex (affixes wired via T3);
    ///   skills go through SkillLoadout.TryBuyCopy — owned skills stay on the shelf and only add a copy (2026-12-06);
    /// - Exchange: one-way spirit stones -> cultivation, three tiers granting a fixed share of the current realm's
    ///   breakthrough requirement (2026-12-12 smooth rework; was per-second rate x tier seconds), priced off breakthrough cost, independent cooldown;
    /// - Gacha: single-pull price by realm, four pools + double pity (fixed tier-2 skill at 10 / finished artifact at 50).
    /// All numbers live in GameConfig.csv (Settings) with fallbacks; state lives in RunData (cleared on ascension).
    /// </summary>
    public sealed class MarketSystem
    {
        public const int TabPills = 0;
        public const int TabArtifacts = 1;
        public const int TabSkills = 2;
        public const int TabExchange = 3;

        const int TierCount = 4;

        readonly GameConfigs _configs;
        readonly RunData _run;
        readonly MetaData _meta;
        readonly CurrencySystem _currencies;
        readonly InventorySystem _inventory;
        readonly RealmSystem _realms;
        readonly PillSystem _pills;
        readonly SkillLoadoutSystem _skillLoadout;
        readonly System.Random _random = new System.Random();

        int _version;
        double[][] _qualityWeights;
        List<PillRow> _pillsByCost;
        Dictionary<int, List<PillRow>> _pillsByTier;

        public MarketSystem(GameConfigs configs, RunData run, MetaData meta,
            CurrencySystem currencies, InventorySystem inventory, RealmSystem realms,
            PillSystem pills, SkillLoadoutSystem skillLoadout)
        {
            _configs = configs ?? throw new ArgumentNullException(nameof(configs));
            _run = run ?? throw new ArgumentNullException(nameof(run));
            _meta = meta ?? throw new ArgumentNullException(nameof(meta));
            _currencies = currencies ?? throw new ArgumentNullException(nameof(currencies));
            _inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));
            _realms = realms ?? throw new ArgumentNullException(nameof(realms));
            _pills = pills ?? throw new ArgumentNullException(nameof(pills));
            _skillLoadout = skillLoadout ?? throw new ArgumentNullException(nameof(skillLoadout));

            RandomSource = () => _random.NextDouble();
        }

        /// <summary>Random source in [0,1); tests inject a fixed value to pin tier / kind rolls.</summary>
        public Func<double> RandomSource { get; set; }

        /// <summary>Callback after buying an artifact: GameSession hooks the codex entry and stat recalculation.</summary>
        public event Action<string> ArtifactAcquired;

        /// <summary>Raised on any successful shelf purchase (GameSession hooks quest metrics, replacing the old BuyShopItem path).</summary>
        public event Action ItemPurchased;

        /// <summary>State version: +1 on any change affecting shelf display; panels use it to decide whether to rebuild.</summary>
        public int Version => _version;
        void Touch() => _version++;

        // ---------------- Config shortcuts (with fallbacks) ----------------

        GameConfigRow P => _configs.Settings;
        int StockSlots => P.marketStockSlots > 0 ? P.marketStockSlots : 5;
        double FreeRefreshMinutes => P.marketFreeRefreshMinutes > 0 ? P.marketFreeRefreshMinutes : 30;
        double RefreshRatio => P.marketRefreshCostRealmRatio > 0 ? P.marketRefreshCostRealmRatio : 0.01;
        double RefreshGrowth => P.marketRefreshCostGrowth > 1 ? P.marketRefreshCostGrowth : 1.6;
        double RefreshCap => P.marketRefreshCostCapMultiplier > 1 ? P.marketRefreshCostCapMultiplier : 8;
        double PillRatioMin => P.marketPillPriceRatioMin > 0 ? P.marketPillPriceRatioMin : 1.5;
        double PillRatioMax => P.marketPillPriceRatioMax > PillRatioMin ? P.marketPillPriceRatioMax : PillRatioMin + 1;
        double StoneRefundRatio => P.marketGachaStoneRefundRatio > 0 ? P.marketGachaStoneRefundRatio : 0.4;

        // ---------------- Pill tiers (craft price ascending, split into 4 tiers 2 / 2 / 1 / 2) ----------------

        List<PillRow> PillsByCost()
        {
            if (_pillsByCost != null) return _pillsByCost;
            var list = new List<PillRow>(_configs.Pills.Rows);
            list.Sort((a, b) => a.cost.CompareTo(b.cost));
            _pillsByCost = list;
            return list;
        }

        Dictionary<int, List<PillRow>> PillsByTier()
        {
            if (_pillsByTier != null) return _pillsByTier;
            var map = new Dictionary<int, List<PillRow>>();
            var costList = PillsByCost();
            for (int i = 0; i < costList.Count; i++)
            {
                int tier = i < 2 ? 1 : i < 4 ? 2 : i == 4 ? 3 : 4;
                if (!map.TryGetValue(tier, out var bucket))
                {
                    bucket = new List<PillRow>();
                    map[tier] = bucket;
                }
                bucket.Add(costList[i]);
            }
            _pillsByTier = map;
            return map;
        }

        int PillTierOf(PillRow pill)
        {
            var pills = PillsByCost();
            for (int i = 0; i < pills.Count; i++)
            {
                if (pills[i].id == pill.id)
                    return i < 2 ? 1 : i < 4 ? 2 : i == 4 ? 3 : 4;
            }
            return 1;
        }

        /// <summary>Current realm's main pill: take index (realmOrder - 1) from the ascending craft-price list (cheapest first, capped at the priciest).</summary>
        PillRow RealmPill()
        {
            var pills = PillsByCost();
            int idx = Math.Clamp(_realms.Order - 1, 0, pills.Count - 1);
            return pills[idx];
        }

        // ---------------- Tier weights (looked up by realm order) ----------------

        double[][] QualityWeights()
        {
            if (_qualityWeights != null) return _qualityWeights;

            var groups = new List<double[]>();
            string raw = P.marketQualityWeightsByRealm;
            if (!string.IsNullOrEmpty(raw))
            {
                foreach (string part in raw.Split('|'))
                {
                    double[] w = ParseWeightList(part, ';', TierCount);
                    if (w != null) groups.Add(w);
                }
            }

            if (groups.Count == 0)
            {
                // Fallback: 8-realm progression table (common;fine;rare;immortal), matching Docs/09 §3.
                double[][] fallback =
                {
                    new[] { 60.4, 38.5, 1.0, 0.1 },
                    new[] { 54.6, 43.2, 2.0, 0.2 },
                    new[] { 48.25, 48.25, 3.0, 0.5 },
                    new[] { 40.7, 53.3, 5.0, 1.0 },
                    new[] { 35.6, 56.9, 6.0, 1.5 },
                    new[] { 31.6, 58.4, 8.0, 2.0 },
                    new[] { 27.2, 59.8, 9.0, 4.0 },
                    new[] { 23.4, 60.6, 10.0, 6.0 },
                };
                groups.AddRange(fallback);
            }

            _qualityWeights = groups.ToArray();
            return _qualityWeights;
        }

        int RollTier(int realmOrder)
        {
            double[][] groups = QualityWeights();
            int idx = Math.Clamp(realmOrder - 1, 0, groups.Length - 1);
            double[] w = groups[idx];

            double total = 0;
            foreach (double v in w) total += Math.Max(v, 0);
            if (total <= 0) return 1;

            double roll = RandomSource() * total;
            double acc = 0;
            for (int i = 0; i < w.Length; i++)
            {
                acc += Math.Max(w[i], 0);
                if (roll < acc) return i + 1;
            }
            return w.Length;
        }

        // ---------------- Parsing and random helpers ----------------

        /// <summary>Parse a tier-weight row; decimals are allowed and 0 is a legal weight (that tier never rolls).</summary>
        static double[] ParseWeightList(string text, char sep, int expect)
        {
            if (string.IsNullOrEmpty(text)) return null;
            string[] parts = text.Split(sep);
            if (parts.Length < expect) return null;

            var result = new double[expect];
            for (int i = 0; i < expect; i++)
            {
                if (!double.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                    return null;
                result[i] = Math.Max(v, 0);
            }
            return result;
        }

        static double[] ParseDoubleList(string text, char sep)
        {
            if (string.IsNullOrEmpty(text)) return Array.Empty<double>();
            string[] parts = text.Split(sep);
            var result = new List<double>(parts.Length);
            foreach (string part in parts)
            {
                if (double.TryParse(part.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v > 0)
                    result.Add(v);
            }
            return result.ToArray();
        }

        static double WeightOr(int value, double fallback) => value > 0 ? value : fallback;

        int NextInt(int exclusiveUpper)
        {
            if (exclusiveUpper <= 1) return 0;
            return Math.Clamp((int)(RandomSource() * exclusiveUpper), 0, exclusiveUpper - 1);
        }

        BigNumber RealmCost()
        {
            double cost = _configs.Realms.TryGet(_realms.CurrentRealmId, out RealmRow row) && row.breakthroughCostBase > 0
                ? row.breakthroughCostBase
                : 3000;
            return new BigNumber(cost);
        }

        // ---------------- Shelf generation ----------------

        public long FreeRefreshAtTicks => _run.marketFreeRefreshUtcTicks;
        public bool FreeRefreshDue => DateTime.UtcNow.Ticks >= _run.marketFreeRefreshUtcTicks;

        /// <summary>Keep shelves usable on start / expiry: regenerate when empty or when the free refresh is due.</summary>
        public void EnsureStockReady()
        {
            HealEmptyArtifactShelfOnce();
            HealEmptySkillShelfOnce();
            if (_run.marketStock == null || _run.marketStock.Count == 0 || FreeRefreshDue)
                GenerateStock(resetStreak: true, resetFreeTimer: true);
        }

        bool _artifactShelfHealed;

        /// <summary>
        /// Legacy-save backstop (2026-12-05): before shards were removed, the artifact page stocked uncollected items only,
        /// so a complete codex left the page stuck on "no items match this tier".
        /// On the first check after load, if the artifact page has zero stock, re-roll it for free (other pages and the refresh streak stay untouched).
        /// </summary>
        void HealEmptyArtifactShelfOnce()
        {
            if (_artifactShelfHealed) return;
            _artifactShelfHealed = true;
            if (_run.marketStock == null || _run.marketStock.Count == 0) return;

            bool hasEntry = false;
            foreach (MarketStockEntry entry in _run.marketStock)
            {
                if (entry == null || entry.tab != TabArtifacts) continue;
                hasEntry = true;
                if ((MarketEntryKind)entry.kind == MarketEntryKind.Artifact) return; // 还有货，不动
            }
            if (!hasEntry) return;

            var list = new List<MarketStockEntry>(StockSlots);
            AddArtifactStock(list);
            _run.marketStock.RemoveAll(e => e != null && e.tab == TabArtifacts);
            _run.marketStock.AddRange(list);
            Touch();
        }

        bool _skillShelfHealed;

        /// <summary>
        /// Legacy-save backstop (2026-12-06): the skill page used to stock unowned skills only, so owning the whole
        /// table left it stuck on "已收集全部可购功法". 功法 is now a repeat-purchase commodity; when a loaded save has an
        /// entirely empty skill page, re-roll it for free once (other pages and the refresh streak stay untouched).
        /// </summary>
        void HealEmptySkillShelfOnce()
        {
            if (_skillShelfHealed) return;
            _skillShelfHealed = true;
            if (_run.marketStock == null || _run.marketStock.Count == 0) return;

            bool hasEntry = false;
            foreach (MarketStockEntry entry in _run.marketStock)
            {
                if (entry == null || entry.tab != TabSkills) continue;
                hasEntry = true;
                if ((MarketEntryKind)entry.kind == MarketEntryKind.Skill) return; // 还有货，不动
            }
            if (!hasEntry) return;

            var list = new List<MarketStockEntry>(StockSlots);
            AddSkillStock(list);
            _run.marketStock.RemoveAll(e => e != null && e.tab == TabSkills);
            _run.marketStock.AddRange(list);
            Touch();
        }

        /// <summary>
        /// Regenerate all three shelves.
        /// resetFreeTimer: true = free refresh / initial stock (restart the free countdown);
        /// false = manual refresh, which must NOT push the free countdown forward.
        /// resetStreak: only a free refresh resets the escalating manual-refresh streak.
        /// </summary>
        void GenerateStock(bool resetStreak, bool resetFreeTimer)
        {
            var list = new List<MarketStockEntry>(StockSlots * 3);
            AddPillStock(list);
            AddArtifactStock(list);
            AddSkillStock(list);

            _run.marketStock = list;
            if (resetFreeTimer)
                _run.marketFreeRefreshUtcTicks = DateTime.UtcNow.Ticks + TimeSpan.FromMinutes(FreeRefreshMinutes).Ticks;
            if (resetStreak) _run.marketRefreshStreak = 0;
            Touch();
        }

        static MarketStockEntry Entry(int tab, int slot, MarketEntryKind kind, string itemId, double ratio = 1)
            => new MarketStockEntry { tab = tab, slot = slot, kind = (int)kind, itemId = itemId ?? string.Empty, priceRatio = ratio };

        /// <summary>Pick an item not yet used on this shelf; when all have been used, repeats are allowed (pool smaller than slots).</summary>
        T PickNew<T>(List<T> pool, HashSet<string> used, Func<T, string> idOf) where T : class
        {
            var fresh = new List<T>();
            foreach (T item in pool)
            {
                if (!used.Contains(idOf(item))) fresh.Add(item);
            }
            return fresh.Count > 0 ? fresh[NextInt(fresh.Count)] : null;
        }

        void AddPillStock(List<MarketStockEntry> list)
        {
            // Slot 1 always stocks the current realm's main pill at 4x price (legacy emergency channel).
            PillRow realmPill = RealmPill();
            list.Add(Entry(TabPills, 0, MarketEntryKind.Pill, realmPill.id, 4));
            var used = new HashSet<string> { realmPill.id };

            Dictionary<int, List<PillRow>> tierPills = PillsByTier();
            List<PillRow> allPills = PillsByCost();
            for (int slot = 1; slot < StockSlots; slot++)
            {
                List<PillRow> pool = tierPills.TryGetValue(RollTier(_realms.Order), out List<PillRow> p) && p.Count > 0
                    ? p
                    : allPills;
                PillRow row = PickNew(pool, used, r => r.id) ?? pool[NextInt(pool.Count)];
                used.Add(row.id);
                list.Add(Entry(TabPills, slot, MarketEntryKind.Pill, row.id, PillRatioMin + (PillRatioMax - PillRatioMin) * RandomSource()));
            }
        }

        void AddArtifactStock(List<MarketStockEntry> list)
        {
            var used = new HashSet<string>();
            for (int slot = 0; slot < StockSlots; slot++)
            {
                int tier = RollTier(_realms.Order);
                // Prefer uncollected; once the codex is complete, fall back to collected items (after shard removal, duplicates are the only fuse-material source).
                string id = PickUncollectedArtifact(tier, used, allowCollected: true);
                if (id != null)
                {
                    used.Add(id);
                    list.Add(Entry(TabArtifacts, slot, MarketEntryKind.Artifact, id));
                }
                else
                {
                    list.Add(Entry(TabArtifacts, slot, MarketEntryKind.Empty, string.Empty));
                }
            }
        }

        void AddSkillStock(List<MarketStockEntry> list)
        {
            // 功法按「本」重复上架（2026-12-06）：全部功法都进池，已拥有的也会再次出现（购买只加副本）。
            // 境界不再是上架门槛：货架严格按品质权重表出（低境界也能刷出高品功法），baseCost 即价格门槛。
            var candidates = new List<SkillRow>(_configs.Skills.Rows);

            var used = new HashSet<string>();
            for (int slot = 0; slot < StockSlots; slot++)
            {
                SkillRow pick = PickSkillByTier(candidates, RollTier(_realms.Order), used);
                if (pick != null)
                {
                    used.Add(pick.id);
                    list.Add(Entry(TabSkills, slot, MarketEntryKind.Skill, pick.id));
                }
                else
                {
                    list.Add(Entry(TabSkills, slot, MarketEntryKind.Empty, string.Empty));
                }
            }
        }

        SkillRow PickSkillByTier(List<SkillRow> candidates, int tier, HashSet<string> used = null)
        {
            for (int t = Math.Clamp(tier, 1, TierCount); t >= 1; t--)
            {
                List<SkillRow> pool = candidates.FindAll(r => r.quality == t && (used == null || !used.Contains(r.id)));
                if (pool.Count > 0) return pool[NextInt(pool.Count)];
            }
            for (int t = Math.Clamp(tier, 1, TierCount) + 1; t <= TierCount; t++)
            {
                List<SkillRow> pool = candidates.FindAll(r => r.quality == t && (used == null || !used.Contains(r.id)));
                if (pool.Count > 0) return pool[NextInt(pool.Count)];
            }
            return null;
        }

        /// <param name="allowCollected">True: a fully collected tier falls back to collected items (market shelf, keeps stock available);
        /// false: uncollected only (one-off gacha rewards; the caller handles the fully-collected case).</param>
        string PickUncollectedArtifact(int tier, HashSet<string> used = null, bool allowCollected = false)
        {
            for (int t = Math.Clamp(tier, 1, TierCount); t >= 1; t--)
            {
                string id = RandomUncollectedArtifactOfTier(t, used, allowCollected);
                if (id != null) return id;
            }
            for (int t = Math.Clamp(tier, 1, TierCount) + 1; t <= TierCount; t++)
            {
                string id = RandomUncollectedArtifactOfTier(t, used, allowCollected);
                if (id != null) return id;
            }
            return null;
        }

        string RandomUncollectedArtifactOfTier(int tier, HashSet<string> used, bool allowCollected = false)
        {
            var pool = new List<string>();
            var collected = allowCollected ? new List<string>() : null;
            foreach (ArtifactRow row in _configs.Artifacts.Rows)
            {
                if (row.qualityTier != tier || (used != null && used.Contains(row.id))) continue;
                if (IsArtifactCollected(row.id))
                {
                    collected?.Add(row.id);
                    continue;
                }
                pool.Add(row.id);
            }
            if (pool.Count == 0 && collected != null && collected.Count > 0) pool = collected;
            return pool.Count == 0 ? null : pool[NextInt(pool.Count)];
        }

        bool IsArtifactCollected(string id)
            => !string.IsNullOrEmpty(id) && _meta.seenArtifacts != null && _meta.seenArtifacts.Contains(id);

        // ---------------- Shelf view (for UI) ----------------

        public sealed class StockItem
        {
            public int Slot;
            public MarketEntryKind Kind;
            public string ItemId;
            public string Name;
            public int Tier;
            public int Amount = 1;
            public BigNumber Price = BigNumber.Zero;
            public string Note;
            public bool CanBuy;
        }

        public List<StockItem> GetStock(int tab)
        {
            EnsureStockReady();
            var result = new List<StockItem>(StockSlots);
            if (_run.marketStock == null) return result;

            foreach (MarketStockEntry entry in _run.marketStock)
            {
                if (entry != null && entry.tab == tab) result.Add(BuildView(entry));
            }
            result.Sort((a, b) => a.Slot.CompareTo(b.Slot));
            return result;
        }

        StockItem BuildView(MarketStockEntry entry)
        {
            MarketEntryKind kind = (MarketEntryKind)entry.kind;
            // Old saves may still hold the retired kind=3 (shard pack); treat it as out of stock to avoid an unknown branch.
            if (kind != MarketEntryKind.Pill && kind != MarketEntryKind.Artifact
                && kind != MarketEntryKind.Skill && kind != MarketEntryKind.Empty)
                kind = MarketEntryKind.Empty;

            var view = new StockItem { Slot = entry.slot, Kind = kind, ItemId = entry.itemId ?? string.Empty };

            switch (view.Kind)
            {
                case MarketEntryKind.Pill:
                    if (_configs.Pills.TryGet(entry.itemId, out PillRow pill))
                    {
                        view.Name = pill.name;
                        view.Tier = PillTierOf(pill);
                        view.Price = PillPrice(entry);
                        view.Note = string.Format("炼制价 ×{0:0.#}", entry.priceRatio > 0 ? entry.priceRatio : 1);
                        view.CanBuy = true;
                    }
                    else
                    {
                        view.Kind = MarketEntryKind.Empty;
                        view.Name = "缺货";
                    }
                    break;

                case MarketEntryKind.Artifact:
                    if (_configs.Artifacts.TryGet(entry.itemId, out ArtifactRow artifact))
                    {
                        view.Name = artifact.name;
                        view.Tier = Math.Clamp(artifact.qualityTier, 1, TierCount);
                        view.Price = TierPrice(view.Tier);
                        view.Note = "成品法宝";
                        // Collected items can be bought again as a new uid instance; duplicates are fuse material (the only source after shard removal).
                        view.CanBuy = true;
                    }
                    else
                    {
                        view.Kind = MarketEntryKind.Empty;
                        view.Name = "缺货";
                    }
                    break;

                case MarketEntryKind.Skill:
                    if (_configs.Skills.TryGet(entry.itemId, out SkillRow skill))
                    {
                        view.Name = skill.name;
                        view.Tier = Math.Clamp(skill.quality, 1, TierCount);
                        view.Price = new BigNumber(skill.baseCost);
                        view.Note = SkillLoadoutSystem.QualityNames[view.Tier];
                        // 境界不再是购买门槛（价格即门槛），与 AddSkillStock 的全量池保持一致。
                        view.CanBuy = true;
                    }
                    else
                    {
                        view.Kind = MarketEntryKind.Empty;
                        view.Name = "缺货";
                    }
                    break;

                default:
                    view.Name = "暂无商品";
                    view.Note = "该品级暂无满足条件的商品";
                    break;
            }

            return view;
        }

        // ---------------- Refresh ----------------

        public int RefreshStreak => Math.Max(_run.marketRefreshStreak, 0);

        /// <summary>Manual refresh price = current-realm breakthrough cost x1% x1.6^streak, capped at 8x the base price.</summary>
        public BigNumber GetRefreshCost()
        {
            double factor = Math.Min(RefreshCap, Math.Pow(RefreshGrowth, Math.Max(_run.marketRefreshStreak, 0)));
            return new BigNumber(RealmCost().ToDouble() * RefreshRatio * factor).Rounded();
        }

        /// <summary>Manual refresh of all three shelves: deducts the escalating price; the streak and the free-refresh countdown are kept.</summary>
        public bool TryManualRefresh()
        {
            if (!_currencies.TrySpend(CurrencyIds.SpiritStone, GetRefreshCost())) return false;
            _run.marketRefreshStreak++;
            GenerateStock(resetStreak: false, resetFreeTimer: false);
            return true;
        }

        // ---------------- Purchase ----------------

        /// <summary>Buy a shelf entry; on success the slot is cleared (kind = Empty).</summary>
        public bool TryBuy(int tab, int slot)
        {
            EnsureStockReady();
            MarketStockEntry entry = FindEntry(tab, slot);
            if (entry == null) return false;

            bool ok;
            switch ((MarketEntryKind)entry.kind)
            {
                case MarketEntryKind.Pill: ok = TryBuyPill(entry); break;
                case MarketEntryKind.Artifact: ok = TryBuyArtifact(entry); break;
                case MarketEntryKind.Skill: ok = TryBuySkill(entry); break;
                default: return false;
            }

            if (ok)
            {
                entry.kind = (int)MarketEntryKind.Empty;
                ItemPurchased?.Invoke();
                Touch();
            }
            return ok;
        }

        MarketStockEntry FindEntry(int tab, int slot)
        {
            if (_run.marketStock == null) return null;
            foreach (MarketStockEntry entry in _run.marketStock)
            {
                if (entry != null && entry.tab == tab && entry.slot == slot) return entry;
            }
            return null;
        }

        BigNumber PillPrice(MarketStockEntry entry)
        {
            double ratio = entry.priceRatio > 0 ? entry.priceRatio : 1;
            return _pills.GetCraftCost(entry.itemId) * new BigNumber(ratio);
        }

        /// <summary>Finished-artifact price: looked up by tier (4 tiers separated by ;); missing config falls back to 500 x tier.</summary>
        BigNumber TierPrice(int tier)
        {
            double[] prices = ParseDoubleList(P.marketArtifactPriceByTier, ';');
            int idx = Math.Clamp(tier - 1, 0, Math.Max(prices.Length - 1, 0));
            double value = prices.Length > 0 ? prices[idx] : 500 * Math.Max(tier, 1);
            return new BigNumber(value).Rounded();
        }

        int TierOfArtifact(string id)
            => _configs.Artifacts.TryGet(id, out ArtifactRow row) ? Math.Clamp(row.qualityTier, 1, TierCount) : 1;

        string ArtifactName(string id)
            => _configs.Artifacts.TryGet(id, out ArtifactRow row) ? row.name : id;

        bool TryBuyPill(MarketStockEntry entry)
        {
            if (!_configs.Pills.TryGet(entry.itemId, out PillRow pill)) return false;

            int maxCarry = pill.maxCarry > 0 ? pill.maxCarry : int.MaxValue;
            if (_inventory.Get(entry.itemId) + 1 > maxCarry) return false;

            if (!_currencies.TrySpend(CurrencyIds.SpiritStone, PillPrice(entry))) return false;
            _inventory.TryAdd(entry.itemId, 1, maxCarry);
            return true;
        }

        bool TryBuyArtifact(MarketStockEntry entry)
        {
            if (!_configs.Artifacts.TryGet(entry.itemId, out _)) return false;
            // Collected artifacts are also buyable (duplicates as fuse material); selling returns only 30% of the tier price, so no arbitrage.

            if (!_currencies.TrySpend(CurrencyIds.SpiritStone, TierPrice(TierOfArtifact(entry.itemId)))) return false;
            GrantArtifact(entry.itemId);
            return true;
        }

        bool TryBuySkill(MarketStockEntry entry)
        {
            if (!_configs.Skills.TryGet(entry.itemId, out SkillRow row)) return false;
            // 已拥有的功法同样可购买：只增加副本数，等级与装备保持不变。
            return _skillLoadout.TryBuyCopy(row);
        }

        /// <summary>Grant a finished artifact for free (gacha / grand prize): create the inventory instance and light up the codex.</summary>
        void GrantArtifact(string artifactId)
        {
            var instance = new ArtifactInstanceSave
            {
                uid = ArtifactInstanceSave.NextUid(_meta.artifactInstances),
                id = artifactId,
            };

            // T3 generator hook: bought / drawn artifacts roll affixes by tier (design §3) from the same random source.
            if (_configs.Artifacts.TryGet(artifactId, out ArtifactRow row))
            {
                instance.affixes.AddRange(ArtifactAffixGenerator.Generate(
                    row.qualityTier, _configs.ArtifactAffixTiers, () => RandomSource()));
            }

            _meta.artifactInstances.Add(instance);

            if (!_meta.seenArtifacts.Contains(artifactId)) _meta.seenArtifacts.Add(artifactId);
            ArtifactAcquired?.Invoke(artifactId);
        }

        // ---------------- Gacha ----------------

        public sealed class GachaResult
        {
            public string Title;
            public string Detail;
            public int Tier;
            public bool IsArtifact;
            public bool IsSkill;
            public bool IsRarePlus;
            public BigNumber StoneGain = BigNumber.Zero;
        }

        /// <summary>Single-pull price by realm order (Refining Qi 128 = main-pill market price x0.4).</summary>
        public BigNumber GetGachaCost()
        {
            double[] costs = ParseDoubleList(P.marketGachaCostByRealm, ';');
            int idx = Math.Clamp(_realms.Order - 1, 0, Math.Max(costs.Length - 1, 0));
            return new BigNumber(costs.Length > 0 ? costs[idx] : 128).Rounded();
        }

        /// <summary>
        /// 距 10 抽功法保底的剩余抽数（保底固定出一本上品/蓝色功法）。
        /// 计数沿用 marketGachaPityRare 字段：旧档里它代表「距珍品以上」，语义切换后继续复用，避免存档迁移。
        /// </summary>
        public int PitySkillLeft
        {
            get
            {
                int need = P.marketGachaPityRare > 0 ? P.marketGachaPityRare : 10;
                return Math.Max(0, need - Math.Max(_run.marketGachaPityRare, 0));
            }
        }

        public int PityArtifactLeft
        {
            get
            {
                int need = P.marketGachaPityArtifact > 0 ? P.marketGachaPityArtifact : 50;
                return Math.Max(0, need - Math.Max(_run.marketGachaPityArtifact, 0));
            }
        }

        public GachaResult TryGacha()
        {
            if (!_currencies.TrySpend(CurrencyIds.SpiritStone, GetGachaCost())) return null;

            _run.marketGachaPityRare++;
            _run.marketGachaPityArtifact++;

            GachaResult result;
            bool forceArtifact = P.marketGachaPityArtifact > 0 && _run.marketGachaPityArtifact >= P.marketGachaPityArtifact;
            bool forceSkill = P.marketGachaPityRare > 0 && _run.marketGachaPityRare >= P.marketGachaPityRare;

            if (forceArtifact)
            {
                result = GrantArtifactPrize(RollTier(_realms.Order), "法宝保底");
            }
            else if (forceSkill)
            {
                // 2026-12-12：第 10 抽保底改为固定一本上品（蓝）功法，奖池本身不含功法，所以不走权重。
                // 功法池异常为空时退回「珍品以上」，避免保底抽白给。
                int tier = Math.Max(3, RollTier(_realms.Order));
                result = GrantSkillPrize(2, "功法保底")
                      ?? GrantArtifactPrize(tier, "稀有保底")
                      ?? GrantPillPrize(tier);
            }
            else
            {
                double roll = RandomSource() * GachaWeightTotal();
                double stone = WeightOr(P.marketGachaWeightStone, 30);
                double pill = stone + WeightOr(P.marketGachaWeightPill, 35);
                double artifact = pill + WeightOr(P.marketGachaWeightArtifact, 10);

                if (roll < stone) result = GrantStonePrize();
                else if (roll < pill) result = GrantPillPrize(RollTier(_realms.Order));
                else if (roll < artifact) result = GrantArtifactPrize(RollTier(_realms.Order), "法宝") ?? GrantPillPrize(RollTier(_realms.Order));
                else result = GrantJackpot();
            }

            // 功法保底按固定抽数节奏触发：奖池里没有功法，普通抽取不存在「提前命中」可重置，只在保底生效时清零。
            if (result != null && result.IsSkill) _run.marketGachaPityRare = 0;
            if (result != null && result.IsArtifact) _run.marketGachaPityArtifact = 0;
            Touch();
            return result;
        }

        double GachaWeightTotal()
        {
            return WeightOr(P.marketGachaWeightStone, 30)
                 + WeightOr(P.marketGachaWeightPill, 35)
                 + WeightOr(P.marketGachaWeightArtifact, 10)
                 + WeightOr(P.marketGachaWeightJackpot, 5);
        }

        GachaResult GrantStonePrize()
        {
            BigNumber refund = GetGachaCost() * new BigNumber(StoneRefundRatio);
            _currencies.Add(CurrencyIds.SpiritStone, refund);
            return new GachaResult { Title = "灵石返现", Detail = "部分灵石已退回", Tier = 0, StoneGain = refund };
        }

        GachaResult GrantPillPrize(int tier)
        {
            Dictionary<int, List<PillRow>> tierMap = PillsByTier();
            int clamped = Math.Clamp(tier, 1, TierCount);
            List<PillRow> pool = tierMap.TryGetValue(clamped, out List<PillRow> p) && p.Count > 0 ? p : PillsByCost();
            PillRow row = pool[NextInt(pool.Count)];

            int maxCarry = row.maxCarry > 0 ? row.maxCarry : int.MaxValue;
            int space = Math.Max(0, maxCarry - _inventory.Get(row.id));
            int amount = Math.Min(1 + NextInt(3), space); // 1~3 颗，受背包上限约束

            var result = new GachaResult { Title = "丹药", Tier = clamped, IsRarePlus = clamped >= 3 };
            if (amount > 0)
            {
                _inventory.TryAdd(row.id, amount, maxCarry);
                result.Detail = $"{row.name} ×{amount} 已入背包";
                return result;
            }

            // Inventory full: compensate with craft price x1.5 in spirit stones instead of swallowing the prize.
            BigNumber refund = _pills.GetCraftCost(row.id) * new BigNumber(1.5);
            _currencies.Add(CurrencyIds.SpiritStone, refund.Rounded());
            result.StoneGain = refund.Rounded();
            result.Detail = "背包已满，奖励折算为灵石";
            return result;
        }

        GachaResult GrantArtifactPrize(int tier, string label)
        {
            string id = PickUncollectedArtifact(tier);
            if (id == null) return null;

            GrantArtifact(id);
            int realTier = TierOfArtifact(id);
            return new GachaResult
            {
                Title = label,
                Tier = realTier,
                IsArtifact = true,
                IsRarePlus = realTier >= 3,
                Detail = $"{ArtifactName(id)} · {SkillLoadoutSystem.QualityNames[realTier]} 已入库存",
            };
        }

        /// <summary>
        /// 功法保底：从指定品级（默认上品=2，UI 蓝色）功法里挑一本。
        /// 优先未拥有的（首次获得按惯例自动装备空槽）；全部拥有时给随机一本的副本（功法按本持有，副本不影响等级与装备）。
        /// 境界不设门槛，与坊市购买一致：低境界也可能拿到高境界功法。
        /// </summary>
        GachaResult GrantSkillPrize(int quality, string label)
        {
            int q = Math.Clamp(quality, 1, TierCount);
            var fresh = new List<SkillRow>();
            var all = new List<SkillRow>();
            foreach (SkillRow row in _configs.Skills.Rows)
            {
                if (row == null || row.quality != q) continue;
                all.Add(row);
                if (!_skillLoadout.IsOwned(row.id)) fresh.Add(row);
            }

            List<SkillRow> pool = fresh.Count > 0 ? fresh : all;
            if (pool.Count == 0) return null;

            SkillRow pick = pool[NextInt(pool.Count)];
            if (!_skillLoadout.GrantCopy(pick.id)) return null;

            return new GachaResult
            {
                Title = label,
                Tier = q,
                IsSkill = true,
                Detail = $"{pick.name} · {SkillLoadoutSystem.QualityNames[q]} 已入功法阁",
            };
        }

        GachaResult GrantJackpot()
        {
            for (int tier = TierCount; tier >= 1; tier--)
            {
                GachaResult result = GrantArtifactPrize(tier, "大奖");
                if (result != null) return result;
            }
            return GrantPillPrize(TierCount); // 全收集兜底：最高档丹药
        }

        // ---------------- Selling (market inventory) ----------------

        /// <summary>Artifact sell price = tier price x30% (same as pill recycling; equipped artifacts cannot be sold).</summary>
        public BigNumber GetArtifactSellValue(string templateId)
            => TierPrice(TierOfArtifact(templateId)) * new BigNumber(ShopSystem.SellRatio);

        /// <summary>Sell one artifact instance: equipped ones are rejected (matched by uid); the codex's ever-owned flag is kept.</summary>
        public bool TrySellArtifact(long uid)
        {
            ArtifactInstanceSave instance = null;
            foreach (ArtifactInstanceSave inst in _meta.artifactInstances)
            {
                if (inst != null && inst.uid == uid) { instance = inst; break; }
            }
            if (instance == null) return false;
            if (string.IsNullOrEmpty(instance.id) || !_configs.Artifacts.TryGet(instance.id, out _)) return false;
            if (_run.equippedArtifactIds != null && _run.equippedArtifactIds.Contains(uid.ToString())) return false;

            BigNumber refund = GetArtifactSellValue(instance.id);
            _meta.artifactInstances.Remove(instance);
            _currencies.Add(CurrencyIds.SpiritStone, refund);
            Touch();
            return true;
        }

        /// <summary>Number of sellable instances of a template (excluding equipped ones).</summary>
        public int GetSellableArtifactCount(string templateId)
        {
            int count = 0;
            foreach (ArtifactInstanceSave inst in _meta.artifactInstances)
            {
                if (inst == null || inst.id != templateId) continue;
                if (_run.equippedArtifactIds != null && _run.equippedArtifactIds.Contains(inst.uid.ToString())) continue;
                count++;
            }
            return count;
        }

        /// <summary>Whether a template has at least one equipped instance (for info dialog hints).</summary>
        public bool IsTemplateEquipped(string templateId)
        {
            foreach (ArtifactInstanceSave inst in _meta.artifactInstances)
            {
                if (inst != null && inst.id == templateId &&
                    _run.equippedArtifactIds != null && _run.equippedArtifactIds.Contains(inst.uid.ToString()))
                    return true;
            }
            return false;
        }

        // ---------------- Exchange (one-way: spirit stones -> cultivation) ----------------

        /// <summary>
        /// 三档兑换参数：价格占突破灵石成本的比 / 收益占当前大境界突破修为需求的比 / 冷却分钟。
        /// 收益锚定「境界需求」而不是「秒产 × 秒数」：秒产会随功法/丹药膨胀，需求是境界的固定门槛，
        /// 这样各境界的兑换进度占比恒定，不会在低境界一次兑换直接跳过整个大境界（2026-12-12 改版）。
        /// </summary>
        (double costRatio, double gainRatio, double cooldownMinutes) ConvertSpec(int tier)
        {
            switch (tier)
            {
                case 0: return (Pos(P.marketConvertSmallCostRatio, 0.01), Pos(P.marketConvertSmallGainRatio, 0.0025), Pos(P.marketConvertSmallCooldownMinutes, 0));
                case 1: return (Pos(P.marketConvertMidCostRatio, 0.08), Pos(P.marketConvertMidGainRatio, 0.025), Pos(P.marketConvertMidCooldownMinutes, 10));
                default: return (Pos(P.marketConvertLargeCostRatio, 0.4), Pos(P.marketConvertLargeGainRatio, 0.15), Pos(P.marketConvertLargeCooldownMinutes, 60));
            }
        }

        static double Pos(double value, double fallback) => value > 0 ? value : fallback;

        public BigNumber GetConvertCost(int tier)
            => new BigNumber(RealmCost().ToDouble() * ConvertSpec(tier).costRatio).Rounded();

        /// <summary>档位收益比例（0.15 = 当前大境界突破需求的 15%），UI 用它显示百分比。</summary>
        public double GetConvertGainRatio(int tier)
            => tier >= 0 && tier <= 2 ? ConvertSpec(tier).gainRatio : 0;

        /// <summary>本档可获得修为 = 当前大境界突破修为需求 × 档位比例；最高境界需求为 0（不可兑换）。</summary>
        public BigNumber GetConvertGain(int tier)
        {
            if (tier < 0 || tier > 2) return BigNumber.Zero;
            BigNumber requirement = _realms.GetBreakthroughRequirement();
            if (requirement.IsZero) return BigNumber.Zero;
            return (requirement * new BigNumber(ConvertSpec(tier).gainRatio)).Rounded();
        }

        public long GetConvertReadyTicks(int tier)
        {
            switch (tier)
            {
                case 0: return _run.marketConvertSmallReadyUtcTicks;
                case 1: return _run.marketConvertMidReadyUtcTicks;
                default: return _run.marketConvertLargeReadyUtcTicks;
            }
        }

        void SetConvertReady(int tier, long ticks)
        {
            switch (tier)
            {
                case 0: _run.marketConvertSmallReadyUtcTicks = ticks; break;
                case 1: _run.marketConvertMidReadyUtcTicks = ticks; break;
                default: _run.marketConvertLargeReadyUtcTicks = ticks; break;
            }
        }

        public bool ConvertOnCooldown(int tier) => DateTime.UtcNow.Ticks < GetConvertReadyTicks(tier);

        /// <summary>Spirit stones -> cultivation (one-way): grants a fixed share of the current realm's breakthrough requirement; each tier has its own cooldown.</summary>
        public bool TryConvert(int tier, out BigNumber gain)
        {
            gain = BigNumber.Zero;
            if (tier < 0 || tier > 2) return false;
            if (ConvertOnCooldown(tier)) return false;

            BigNumber expected = GetConvertGain(tier);
            if (expected.IsZero) return false; // 最高境界没有突破需求，兑换无意义，直接拒绝而不是白扣灵石

            double cooldownMinutes = ConvertSpec(tier).cooldownMinutes;
            if (!_currencies.TrySpend(CurrencyIds.SpiritStone, GetConvertCost(tier))) return false;

            gain = expected;
            _currencies.Add(CurrencyIds.Cultivation, gain);
            SetConvertReady(tier, DateTime.UtcNow.Ticks + TimeSpan.FromMinutes(cooldownMinutes).Ticks);
            Touch();
            return true;
        }

        // ---------------- Ascension ----------------

        /// <summary>Ascension reset: shelves, refresh state, pity counters and exchange cooldowns are all cleared.</summary>
        public void ResetForAscension()
        {
            _run.marketStock?.Clear();
            _run.marketFreeRefreshUtcTicks = 0;
            _run.marketRefreshStreak = 0;
            _run.marketGachaPityRare = 0;
            _run.marketGachaPityArtifact = 0;
            _run.marketConvertSmallReadyUtcTicks = 0;
            _run.marketConvertMidReadyUtcTicks = 0;
            _run.marketConvertLargeReadyUtcTicks = 0;
            Touch();
        }
    }
}
