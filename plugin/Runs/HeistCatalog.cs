// SPDX-License-Identifier: AGPL-3.0-only
// Encounter data and deck sampling adapted from OpenHS Server, Lobby/HeistRuns.cs.
#if ENGINE_SOURCE
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SabberStoneCore.Enums;
using SabberStoneCore.Identity;
using SabberStoneCore.Model;

internal static class HeistCatalog
{
    internal const string Id = "dalaran-heist";
    private const string Bob = "dala-boss-99h", Bartendotron = "dala-boss-98h";

    private static StreamReader Open(string name) =>
        new StreamReader(typeof(Cards).Assembly.GetManifestResourceStream("SoloStone.Heist." + name)
            ?? throw new InvalidDataException("Missing Heist resource " + name));

    private static IDictionary<string, object>[] Read(string name)
    {
        using (var reader = Open(name))
            return ((System.Collections.IList)NpcWorldJson.Parse(reader.ReadToEnd())).Cast<object>()
                .Select(NpcWorldJson.Object).ToArray();
    }

    private static string Slug(string id) => id.ToLowerInvariant().Replace('_', '-');

    // Load the authored lists into the same definition parser and admission path as the other campaigns.
    internal static void Populate(IDictionary<string, object> root)
    {
        var chapters = NpcWorldJson.List(root, "chapters").Cast<object>().Select(NpcWorldJson.Object).ToArray();
        var pools = new Dictionary<(int Chapter, int Round), string[]>();
        var treasures = new Dictionary<string, object>();
        using (var reader = Open("pools.txt"))
        {
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                var fields = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length == 0 || fields[0].StartsWith("#", StringComparison.Ordinal)) continue;
                switch (fields[0])
                {
                    case "passive":
                    case "treasure":
                        treasures.Add(fields[0] == "treasure" ? "active" : "passive", fields.Skip(1).ToArray());
                        break;
                    case "boss" when fields.Length >= 4:
                        pools.Add((int.Parse(fields[1], CultureInfo.InvariantCulture),
                            int.Parse(fields[2], CultureInfo.InvariantCulture)), fields.Skip(3).ToArray());
                        break;
                    default:
                        throw new InvalidDataException("Invalid Heist pool: " + line);
                }
            }
        }
        treasures.Add("doubleStartingHealth", new[] { "LOOTA_800" });
        root.Add("treasures", treasures);
        var decks = Read("boss-decks.json").ToDictionary(row => NpcWorldJson.Text(row, "id"), StringComparer.Ordinal);
        if (!new HashSet<string>(pools.Values.SelectMany(ids => ids)).SetEquals(decks.Keys))
            throw new InvalidDataException("Heist pools and decks name different bosses.");

        var bosses = new List<IDictionary<string, object>>();
        foreach (var pair in decks)
        {
            var row = pair.Value;
            string hero = pair.Key;
            var boss = BossRow(hero, NpcWorldJson.Text(row, "source"));
            boss["rounds"] = pools.Where(pool => pool.Value.Contains(hero)).Select(pool => (long)pool.Key.Round).Distinct().ToArray();
            boss["deck"] = Counted(row, "cards");
            boss["heroicDeck"] = Counted(row, "heroicCards");
            boss["heistDeck"] = true;
            if (hero == "DALA_BOSS_43h") boss["playerTimer"] = true;
            boss["sampleSizes"] = NpcWorldJson.Boolean(row, "pool", false) ? row["sizes"] : Array.Empty<long>();
            boss["lowerRoundTrim"] = row["missing"];
            bosses.Add(boss);
        }
        foreach (string hero in new[] { "DALA_BOSS_99h", "DALA_BOSS_98h" })
        {
            var host = BossRow(hero, "https://hearthstone.wiki.gg/wiki/Bob%27s_Tavern");
            host["heroPower"] = "CS2_034";
            host.Remove("heroicHeroPower");
            host["tavernHost"] = true;
            host["skipMulligan"] = true;
            host["playerTimer"] = false;
            host["firstPlayer"] = 1L;
            host["rounds"] = Array.Empty<long>();
            host["deck"] = Array.Empty<object>();
            bosses.Add(host);
        }
        root.Add("bosses", bosses);

        var bundles = Read("loot-bundles.json");
        foreach (var row in bundles)
        {
            row["title"] = row["id"];
            row["id"] = Slug((string)row["id"]);
            row["sampleDistinct"] = true;
        }
        root.Add("buckets", bundles);
        int poolRows = 0;
        for (int i = 0; i < chapters.Length; i++)
        {
            var chapter = chapters[i];
            var rounds = NpcWorldJson.List(chapter.ContainsKey("rounds") ? chapter : root, "rounds").Cast<object>()
                .Select(row => new Dictionary<string, object>(NpcWorldJson.Object(row))).ToArray();
            for (int round = 1; round <= rounds.Length; round++)
            {
                rounds[round - 1]["bosses"] = pools[(i + 1, round)].Select(Slug).ToArray();
                poolRows++;
            }
            chapter["rounds"] = rounds;
            chapter["taverns"] = new[] { 3L, 5L }.Select(round => new Dictionary<string, object> {
                ["id"] = "tavern-" + round, ["host"] = Bob, ["alternateHost"] = Bartendotron,
                ["scenario"] = 3236L, ["heroicScenario"] = 3359L, ["afterRound"] = round,
            }).ToArray();
        }
        if (pools.Count != poolRows) throw new InvalidDataException("Unexpected Heist boss pool.");
    }

    private static object Counted(IDictionary<string, object> row, string key) =>
        NpcWorldJson.List(row, key, false).Cast<object>().Select(NpcWorldJson.Object)
            .GroupBy(entry => NpcWorldJson.Text(entry, "id"), StringComparer.Ordinal)
            .Select(group => new Dictionary<string, object> {
                ["id"] = group.Key, ["count"] = group.Sum(entry => (long)NpcWorldJson.Integer(entry, "count")),
            }).ToArray();

    private static Dictionary<string, object> BossRow(string heroId, string source)
    {
        var hero = Cards.FromId(heroId);
        int power = hero[GameTag.HERO_POWER];
        int heroic = hero[GameTag.HEROIC_HERO_POWER];
        var row = new Dictionary<string, object> {
            ["id"] = Slug(heroId), ["hero"] = heroId, ["source"] = source,
            ["heroPower"] = power > 0 ? Cards.FromAssetId(power).Id : "CS2_034",
            ["preserveBossVoice"] = true,
        };
        if (heroic > 0 && heroic != power) row["heroicHeroPower"] = Cards.FromAssetId(heroic).Id;
        return row;
    }

    internal static List<string> RandomStart(string cls, Random random, Func<string, bool> playable)
    {
        List<SabberStoneCore.Model.Card> Pool(string cardClass) => RunClassCards.Eligible(cardClass)
            .Where(c => (c.Type == CardType.MINION || c.Type == CardType.SPELL || c.Type == CardType.WEAPON)
                && playable(c.Id) && playable(RunEncounterSpec.CurrentPrinting(c.Id)))
            .Distinct(CardIdentity.Comparer).ToList();
        var neutral = Pool("NEUTRAL");
        if (cls == "NEUTRAL") return RunEngine.Take(neutral, 10, random).Select(c => c.Id).ToList();
        var cards = RunEngine.Take(Pool(cls), 6, random);
        cards.AddRange(RunEngine.Take(neutral.Except(cards, CardIdentity.Comparer).ToList(), 10 - cards.Count, random));
        return RunEngine.Take(cards, cards.Count, random).Select(c => c.Id).ToList();
    }

    internal static IReadOnlyList<string> Deck(RunBoss boss, RunState state, RunDefinition definition, RunAdmission admission)
    {
        // Bolan never draws. Keep his archived lists available for catalog inspection.
        if (boss.Hero == "DALA_BOSS_75h") return Array.Empty<string>();
        // Bosses 16, 21 and 75 have only the Normal list in the source.
        var authored = state.Difficulty == RunDifficulty.Heroic && boss.HeroicDeck.Count > 0 ? boss.HeroicDeck : boss.Deck;
        var cards = authored.Where(id => admission.CanPlay(id) && admission.CanPlay(RunEncounterSpec.CurrentPrinting(id))).ToList();
        var random = new Random(StableSeed.Derive(state.Seed, state.Round, 0x48454953, state.BossesFought.Count));
        if (cards.Count == 0)
            return RandomStart(Cards.FromId(boss.Hero).Class.ToString(), random, admission.CanPlay);
        var rounds = definition.RoundsFor(state.ChapterId).Where(round => round.BossIds.Contains(boss.Id)).ToList();
        bool lower = rounds.Count > 1 && rounds[0].Number == state.Round;
        if (boss.SampleSizes.Count == 0)
        {
            for (int i = 0; lower && i < boss.LowerRoundTrim && cards.Count > 1; i++)
                cards.RemoveAt(random.Next(cards.Count));
            return cards;
        }
        int size = lower ? boss.SampleSizes[0] : boss.SampleSizes[boss.SampleSizes.Count - 1];
        var drawn = new List<string>(size);
        while (drawn.Count < size)
            drawn.AddRange(RunEngine.Take(cards, size - drawn.Count, random));
        return drawn;
    }

    internal static IReadOnlyList<string> Bundle(RunBucket bucket, Func<string, bool> playable) =>
        bucket.Cards.Where(id => playable(id) && playable(RunEncounterSpec.CurrentPrinting(id))).Select(Cards.FromId)
            .Where(card => card.Type != CardType.HERO || card.Cost != 0)
            .Distinct(CardIdentity.Comparer).Select(card => card.Id).ToArray();
}
#endif
