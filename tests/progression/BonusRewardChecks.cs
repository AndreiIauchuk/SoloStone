using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using System.Xml.Serialization;

// #602 random bonus post-game rewards: deterministic roll, same-commit grant, receipt persistence, eligibility gates,
// pool fallback and the presentation items.
internal static class BonusRewardChecks
{
    private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
    private static void Reject(Action action, string message)
    {
        try { action(); }
        catch (Exception error) when (error is InvalidOperationException || error is ArgumentException) { return; }
        throw new Exception("Expected rejection: " + message);
    }

    // GrantBonusDrop's weighted category of a roll seed: 0 card, 1 card back, 2 hero skin.
    private static int Category(int rollSeed)
    {
        int roll = LocalEconomy.BonusCategory(rollSeed);
        return roll < LocalEconomy.BonusCardWeight ? 0
            : roll < LocalEconomy.BonusCardWeight + LocalEconomy.BonusCardBackWeight ? 1 : 2;
    }

    private static bool Drops(int rollSeed) => LocalEconomy.BonusDrop(rollSeed);

    // Begins unstarted matches until one rolls the wanted category (0/1/2), cancelling the rest; the pending record is
    // left in place for the caller to settle or cancel.
    private static LocalMatchRecord FindDrop(LocalProfile profile, int wanted, int limit = 30000)
    {
        for (int seed = 0; seed < limit; seed++)
        {
            var pending = profile.BeginLaunch("mage", "priest", seed, _ => { });
            int rollSeed = LocalEconomy.RewardRollSeed(pending.Id, seed);
            if (Drops(rollSeed) && Category(rollSeed) == wanted) return pending;
            profile.CancelUnstarted(pending.Id);
        }
        throw new Exception("No bonus-drop seed found for category " + wanted);
    }

    private static LocalMatchRecord FindAnyDrop(LocalProfile profile)
    {
        for (int seed = 0; seed < 30000; seed++)
        {
            var pending = profile.BeginLaunch("mage", "priest", seed, _ => { });
            if (Drops(LocalEconomy.RewardRollSeed(pending.Id, seed))) return pending;
            profile.CancelUnstarted(pending.Id);
        }
        throw new Exception("No bonus-drop seed found.");
    }

    private static string CatalogJson()
    {
        using var stream = typeof(LocalShop).Assembly.GetManifestResourceStream("SoloStone.Shop.catalog-v1.json");
        return new StreamReader(stream!).ReadToEnd();
    }

    private static LocalShop LoadShop(string json)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return LocalShop.Load(stream, () => LocalShop.Default.Library);
    }

    // The shipped catalogue without the named cosmetic kinds (or with every hero skin marked not natively admitted).
    private static string CatalogWithout(string kind, bool skinsVerifyOnly = false, string secondKind = null)
    {
        var node = JsonNode.Parse(CatalogJson())!.AsObject();
        var entries = node["Products"]!.AsArray();
        foreach (var product in entries.Where(p => (string)p!["Kind"] == kind || (secondKind != null && (string)p!["Kind"] == secondKind)).ToList())
        {
            if (skinsVerifyOnly && (string)product!["Kind"] == kind) { product!["verify"] = true; continue; }
            entries.Remove(product!);
        }
        return node.ToJsonString();
    }

    // The shipped catalogue with exactly one purchasable card back.
    private static string CatalogSingleBack()
    {
        var node = JsonNode.Parse(CatalogJson())!.AsObject();
        var entries = node["Products"]!.AsArray();
        var backs = entries.Where(p => (string)p!["Kind"] == "CardBack").ToList();
        foreach (var back in backs.Skip(1)) entries.Remove(back!);
        return node.ToJsonString();
    }

    // Every hero skin marked not natively admitted except one earn-only portrait, and no card backs: both shop pools
    // must come up empty (earn-only is filtered from the catalogue, verify-only is not purchasable).
    private static string CatalogEarnOnlySkinOnly()
    {
        var node = JsonNode.Parse(CatalogJson())!.AsObject();
        var entries = node["Products"]!.AsArray();
        var portrait = LocalClassRewards.Portraits.First();
        foreach (var product in entries.Where(p => (string)p!["Kind"] == "CardBack").ToList()) entries.Remove(product!);
        foreach (var product in entries.Where(p => (string)p!["Kind"] == "HeroSkin").ToList())
        {
            product!["verify"] = true;
            if ((string)product["HeroSkin"]! == portrait.Honored) entries.Remove(product);
        }
        entries.Add(JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object?> {
            ["Id"] = "heroskin-" + portrait.Honored, ["Kind"] = "HeroSkin", ["Price"] = 500,
            ["MinQuantity"] = 1, ["MaxQuantity"] = 1, ["Class"] = portrait.Hero, ["HeroSkin"] = portrait.Honored,
            ["Description"] = "Honored portrait", ["verify"] = false, ["NativeId"] = 0
        }, new System.Text.Json.JsonSerializerOptions { IncludeFields = true })));
        return node.ToJsonString();
    }

    internal static void Run(string root)
    {
        ShippedCatalogInvariants();
        string path = Path.Combine(root, "bonus-drops.xml");
        using (var profile = new LocalProfile(path))
        {
            // Deterministic picks: the granted item is exactly the pool entry the roll seed selects.
            var pending = FindDrop(profile, 1);
            var owned = profile.StoredCollection;
            int[] backPool = LocalShop.Default.Products.Where(p => p.Kind == "CardBack" && !p.verify
                && !owned.ContainsKey("cardback:" + p.CardBack.Value)).Select(p => p.CardBack.Value).OrderBy(id => id).ToArray();
            int expectedBack = backPool[LocalEconomy.BonusPick(LocalEconomy.RewardRollSeed(pending.Id, pending.Seed),
                LocalEconomy.BonusCardBackPolicy, backPool.Length)];
            var receipt = profile.Settle(pending.Id, "Won", 12, false);
            Check(receipt.BonusCardBackId == expectedBack && receipt.BonusCardId == null && receipt.BonusHeroSkinId == null
                && profile.OwnsCardBack(expectedBack), "card back drop grants the deterministic pick");
            Check(LocalRewardPresentation.Summary(receipt, profile).Items.Any(item =>
                    item.Kind == LocalRewardKind.CardBack && item.CardBackId == expectedBack)
                && LocalRewardPresentation.Summary(receipt, profile).Body.Contains("Bonus drop: Card back:"),
                "card back drop is a summary item with body text");

            // The granted item persists across save/reload and a settled replay never grants twice.
            byte[] saved = File.ReadAllBytes(path);
            int backs = profile.OwnedCardBacks.Count;
            Check(profile.Settle(pending.Id, "Won", 12, false).BonusCardBackId == expectedBack
                && profile.OwnedCardBacks.Count == backs, "settled replay returns the receipt without re-granting");
            string reloadPath = path + ".reload";
            File.Copy(path, reloadPath, true);
            using (var reopened = new LocalProfile(reloadPath))
            {
                var record = reopened.History.Single(row => row.Id == pending.Id);
                Check(record.BonusCardBackId == expectedBack && reopened.OwnsCardBack(expectedBack)
                    && reopened.PendingRewardPresentation.Id == pending.Id, "bonus drop survives restart");
                Check(reopened.Settle(pending.Id, "Won", 12, false).BonusCardBackId == expectedBack
                    && reopened.OwnedCardBacks.Count == backs, "restarted replay still never re-grants");
                Check(!File.ReadAllText(reloadPath).Contains("BonusCardId>") && !File.ReadAllText(reloadPath).Contains("BonusHeroSkinId>"),
                    "other bonus fields stay absent from the receipt XML");
            }
            Check(File.ReadAllBytes(path).Take(saved.Length).SequenceEqual(saved.Take(saved.Length)), "reload kept the save");
            Check(File.ReadAllText(path).Contains("BonusCardBackId"), "dropped back is written to the receipt XML");
            profile.AcknowledgeRewardPresentation(pending.Id);

            // Card drop: the pick skips every card already owned to its playable cap.
            pending = FindDrop(profile, 0);
            owned = profile.StoredCollection;
            string[] cardPool = LocalCardCatalog.PackPool(LocalCardCatalog.CurrentPoolVersion)
                .Where(card => (owned.TryGetValue(card.Id, out int count) ? count : 0) < LocalEconomy.PlayableCap(card))
                .Select(card => card.Id).ToArray();
            string expectedCard = cardPool[LocalEconomy.BonusPick(LocalEconomy.RewardRollSeed(pending.Id, pending.Seed),
                LocalEconomy.BonusCardPolicy, cardPool.Length)];
            int before = owned.TryGetValue(expectedCard, out int count0) ? count0 : 0;
            var cardReceipt = profile.Settle(pending.Id, "Won", 12, false);
            Check(cardReceipt.BonusCardId == expectedCard && cardReceipt.BonusCardBackId == 0
                && profile.StoredOwnedCount(expectedCard, 0) == before + 1, "card drop grants one copy of the deterministic pick");
            Check(LocalRewardPresentation.Summary(cardReceipt, profile).Items.Any(item =>
                    item.Kind == LocalRewardKind.Card && item.CardId == expectedCard)
                && LocalRewardPresentation.Summary(cardReceipt, profile).Body.Contains("Bonus drop: Card:"),
                "card drop is a summary item with body text");
            profile.AcknowledgeRewardPresentation(pending.Id);

            // Hero skin drop: grant equips the favourite like a purchase, and the skin persists.
            pending = FindDrop(profile, 2);
            var skins = LocalShop.Default.Products.Where(p => p.Kind == "HeroSkin" && !p.verify
                && !profile.OwnedHeroSkins.Contains(p.HeroSkin)).Select(p => p.HeroSkin)
                .OrderBy(id => id, StringComparer.Ordinal).ToArray();
            string expectedSkin = skins[LocalEconomy.BonusPick(LocalEconomy.RewardRollSeed(pending.Id, pending.Seed),
                LocalEconomy.BonusHeroSkinPolicy, skins.Length)];
            var skinReceipt = profile.Settle(pending.Id, "Won", 12, false);
            Check(skinReceipt.BonusHeroSkinId == expectedSkin && profile.OwnsHeroSkin(expectedSkin)
                && profile.FavoriteHeroSkins.TryGetValue(LocalShop.Default.HeroSkinClass(expectedSkin), out var favorite)
                && favorite == expectedSkin, "hero skin drop grants and equips");
            Check(LocalRewardPresentation.Summary(skinReceipt, profile).Items.Any(item =>
                    item.Kind == LocalRewardKind.HeroSkin && item.CardId == expectedSkin)
                && LocalRewardPresentation.Summary(skinReceipt, profile).Body.Contains("Bonus drop: Hero skin:"),
                "hero skin drop is a summary item with body text");
            profile.AcknowledgeRewardPresentation(pending.Id);

            // Eligibility gates: a roll that would drop pays nothing on a conceded, lost, short or interrupted match.
            var gated = FindAnyDrop(profile);
            int rollSeed = LocalEconomy.RewardRollSeed(gated.Id, gated.Seed);
            Check(Drops(rollSeed), "scan found a dropping roll");
            var conceded = profile.Settle(gated.Id, "Lost", 12, true);
            Check(conceded.BonusCardId == null && conceded.BonusCardBackId == 0 && conceded.BonusHeroSkinId == null,
                "conceded loss never drops");
            profile.AcknowledgeRewardPresentation(gated.Id);
            var lost = profile.Settle(FindAnyDrop(profile).Id, "Lost", 12, false);
            Check(lost.BonusCardId == null && lost.BonusCardBackId == 0 && lost.BonusHeroSkinId == null, "loss never drops");
            profile.AcknowledgeRewardPresentation(lost.Id);
            var shortWin = profile.Settle(FindAnyDrop(profile).Id, "Won", 3, false);
            Check(shortWin.BonusCardId == null && shortWin.BonusCardBackId == 0 && shortWin.BonusHeroSkinId == null,
                "short win never drops");
            profile.AcknowledgeRewardPresentation(shortWin.Id);
            var abandoned = profile.BeginLaunch("mage", "priest", 0, _ => { });
            profile.RecoverInterrupted();
            Check(abandoned.BonusCardId == null && abandoned.BonusCardBackId == 0 && abandoned.BonusHeroSkinId == null,
                "abandoned match never drops");

            // A receipt XML without a drop carries no bonus item elements: legacy records stay byte-identical.
            string plain = XmlOf(profile.History.Single(row => row.Id == shortWin.Id));
            Check(!plain.Contains("BonusCardId") && !plain.Contains("BonusCardBackId") && !plain.Contains("BonusHeroSkinId"),
                "no-drop receipts write no bonus XML");

            // Forged receipts fail load validation: a bonus on an ineligible result, two items at once, and a back the
            // ownership ledger cannot prove.
            string forgedPath = path + ".forged";
            var data = Read(path);
            var target = data.Matches.Last(row => row.Id == shortWin.Id);
            target.BonusCardBackId = expectedBack;
            Write(forgedPath, data);
            Reject(() => { using var forged = new LocalProfile(forgedPath); }, "bonus on a short win refused");
            data = Read(path);
            var doubled = data.Matches.Single(row => row.Id == cardReceipt.Id);
            doubled.BonusHeroSkinId = expectedSkin;
            Write(forgedPath, data);
            Reject(() => { using var forged = new LocalProfile(forgedPath); }, "two bonus items refused");
            data = Read(path);
            data.Matches.Single(row => row.Id == pending.Id).BonusCardId = expectedCard;
            Write(forgedPath, data);
            Reject(() => { using var forged = new LocalProfile(forgedPath); }, "unproven bonus card back refused");
        }

        // Arena never rolls a bonus: find a dropping unstarted arena match and settle it as a win.
        string arenaPath = Path.Combine(root, "bonus-arena.xml");
        using (var profile = new LocalProfile(arenaPath))
        {
            profile.CommitChange(next => { next.GoldBalance = 100000; return true; });
            var service = new ArenaService(profile, () => true);
            ServiceOk(service.Begin("bonus"));
            ServiceOk(service.Choose(0, 0));
            for (int slot = 1, maxSlot = service.View().MaxSlot; slot <= maxSlot; slot++) ServiceOk(service.Choose(slot, 0));
            string key = ArenaRules.DeckKey(profile.ArenaRun.RunId);
            LocalMatchRecord pending = null;
            for (int seed = 0; seed < 30000 && pending == null; seed++)
            {
                var started = profile.BeginLaunch(key, "priest-deck", seed, "priest-npc", "priest-deck", 1300, null, ArenaRules.Mode, _ => { });
                if (Drops(LocalEconomy.RewardRollSeed(started.Id, seed))) pending = started;
                else profile.CancelUnstarted(started.Id);
            }
            var done = profile.Settle(pending!.Id, "Won", 9, false, null, 1300);
            Check(done.BonusCardId == null && done.BonusCardBackId == 0 && done.BonusHeroSkinId == null
                && done.Gold == 0 && done.DustReward == 0, "arena win never rolls a bonus drop");
        }

        // Pool fallback with overridden shops: an exhausted category falls to the next one that still has items.
        var shipped = LocalShop.Default;
        try
        {
            LocalShop.TestOverride = LoadShop(CatalogSingleBack());
            string onlyPath = Path.Combine(root, "bonus-fallback-back.xml");
            using (var profile = new LocalProfile(onlyPath))
            {
                var only = LocalShop.Default.Products.Single(p => p.Kind == "CardBack" && !p.verify);
                profile.CommitChange(next => { next.GoldBalance = 100000; return true; });
                profile.Purchase(only.Id, 1, profile.PurchasePrice(only.Id), "bonus-fallback-back");
                var pending = FindDrop(profile, 1);
                var skins = LocalShop.Default.Products.Where(p => p.Kind == "HeroSkin" && !p.verify
                    && !profile.OwnedHeroSkins.Contains(p.HeroSkin)).Select(p => p.HeroSkin)
                    .OrderBy(id => id, StringComparer.Ordinal).ToArray();
                string expectedSkin = skins[LocalEconomy.BonusPick(LocalEconomy.RewardRollSeed(pending.Id, pending.Seed),
                    LocalEconomy.BonusHeroSkinPolicy, skins.Length)];
                var receipt = profile.Settle(pending.Id, "Won", 12, false);
                Check(receipt.BonusCardBackId == 0 && receipt.BonusHeroSkinId == expectedSkin && profile.OwnsHeroSkin(expectedSkin),
                    "an exhausted card back pool falls back to hero skins");
            }

            // Back and skin pools empty: a back-category roll wraps around to the card pool.
            LocalShop.TestOverride = LoadShop(CatalogEarnOnlySkinOnly());
            string wrapPath = Path.Combine(root, "bonus-fallback-card.xml");
            using (var profile = new LocalProfile(wrapPath))
            {
                var pending = FindDrop(profile, 1);
                var owned = profile.StoredCollection;
                string[] cardPool = LocalCardCatalog.PackPool(LocalCardCatalog.CurrentPoolVersion)
                    .Where(card => (owned.TryGetValue(card.Id, out int count) ? count : 0) < LocalEconomy.PlayableCap(card))
                    .Select(card => card.Id).ToArray();
                string expectedCard = cardPool[LocalEconomy.BonusPick(LocalEconomy.RewardRollSeed(pending.Id, pending.Seed),
                    LocalEconomy.BonusCardPolicy, cardPool.Length)];
                var receipt = profile.Settle(pending.Id, "Won", 12, false);
                Check(receipt.BonusCardBackId == 0 && receipt.BonusHeroSkinId == null && receipt.BonusCardId == expectedCard,
                    "empty back and skin pools fall back to a collectible card");
            }

            // A complete collection and full cosmetics: the roll silently grants nothing and the save still validates.
            LocalShop.TestOverride = LoadShop(CatalogWithout("CardBack", false, "HeroSkin"));
            string fullPath = Path.Combine(root, "bonus-full-collection.xml");
            using (var profile = new LocalProfile(fullPath))
            {
                profile.CommitChange(next => {
                    foreach (var card in LocalCardCatalog.PackPool(LocalCardCatalog.CurrentPoolVersion))
                        next.Collection.Add(new LocalCardCount { Id = card.Id, Count = LocalEconomy.PlayableCap(card),
                            Acquired = LocalEconomy.PlayableCap(card) });
                    return true;
                });
                var pending = FindAnyDrop(profile);
                var receipt = profile.Settle(pending.Id, "Won", 12, false);
                Check(receipt.BonusCardId == null && receipt.BonusCardBackId == 0 && receipt.BonusHeroSkinId == null
                    && receipt.Gold > 0, "a complete collection grants no bonus item");
                Check(LocalRewardPresentation.Summary(receipt, profile).Items.All(item =>
                    item.Kind is LocalRewardKind.Gold or LocalRewardKind.Dust), "a no-drop summary has no bonus item");
            }

            // verify-only skins and earn-only portraits are never purchasable, so they never drop: with every admitted
            // skin hidden behind verify and the only verify=false skin earn-only, a skin roll falls through to cards.
            LocalShop.TestOverride = LoadShop(CatalogEarnOnlySkinOnly());
            string earnOnlyPath = Path.Combine(root, "bonus-earn-only.xml");
            using (var profile = new LocalProfile(earnOnlyPath))
            {
                Check(LocalShop.Default.Products.All(p => p.Kind != "HeroSkin"
                    || !LocalClassRewards.IsEarnOnlySkin(p.HeroSkin)), "earn-only portraits are never listed");
                var pending = FindDrop(profile, 2);
                var receipt = profile.Settle(pending.Id, "Won", 12, false);
                Check(receipt.BonusHeroSkinId == null && receipt.BonusCardId != null,
                    "verify-only and earn-only skins never drop; the roll falls back to cards");
                Check(LocalClassRewards.Portraits.All(portrait => !receipt.BonusHeroSkinId?.Contains(portrait.Honored) ?? true),
                    "honored portrait never dropped");
            }
        }
        finally { LocalShop.TestOverride = shipped; }

        Console.WriteLine("PASS bonus post-game drops: deterministic picks, persistence, replay idempotence, gates, arena, fallback, earn-only exclusion, validation");
    }

    private static void ServiceOk(ArenaView view) => Check(view.Error == null, view.Error ?? "Arena service step failed.");

    private static void ShippedCatalogInvariants()
    {
        var products = LocalShop.Default.Products;
        Check(products.Where(p => p.Kind == "HeroSkin").All(p => !LocalClassRewards.IsEarnOnlySkin(p.HeroSkin)
            && !AchievementExclusiveCosmetics.ContainsHeroSkin(p.HeroSkin)), "shipped skins exclude earn-only and achievement items");
        Check(products.Where(p => p.Kind == "CardBack").All(p => !AchievementExclusiveCosmetics.ContainsCardBack(p.CardBack.Value)
            && !LocalShop.LadderExclusiveCardBacks.Values.Contains(p.CardBack.Value)), "shipped backs exclude achievement and ladder items");
        Check(LocalEconomy.BonusCardWeight + LocalEconomy.BonusCardBackWeight < 100
            && LocalEconomy.BonusDropChance > 0 && LocalEconomy.BonusDropChance < 100, "bonus weights are sane");
    }

    private static LocalProfileData Read(string path)
    {
        using var stream = File.OpenRead(path);
        return (LocalProfileData)new XmlSerializer(typeof(LocalProfileData)).Deserialize(stream)!;
    }

    private static void Write(string path, LocalProfileData data)
    {
        using var stream = File.Create(path);
        new XmlSerializer(typeof(LocalProfileData)).Serialize(stream, data);
    }

    private static string XmlOf(LocalMatchRecord match)
    {
        using var output = new StringWriter();
        new XmlSerializer(typeof(LocalMatchRecord)).Serialize(output, match);
        return output.ToString();
    }
}
