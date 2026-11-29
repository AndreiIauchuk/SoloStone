using System;
using System.Linq;
using SabberStoneCore.Model;

// A mission keeps its client presentation and uses the shared NPC planner with its own deck.
internal static class RunBossPilot
{
    private static readonly Personality Mission = new Personality(0, 0, 0, 0, new EmoteProfile(0, 0), .35, 0, 0);

    internal static IFrameSlicedGoldenPilot Create(EncounterSpec encounter, int seed, string difficultyId,
        SkillCatalog catalog, out NpcProfile profile)
    {
        string hero = encounter.NpcHero;
        string id = "run-boss:" + hero;
        int round = Math.Max(1, Math.Min(8, encounter.PlayerBossesDefeated + 1));
        var deck = new NpcDeckEntry(id, 1, encounter.NpcName ?? Cards.FromId(hero).Name, Cards.FromId(hero).Class.ToString(),
            hero, "run", "admitted", null, new NpcDeckTags(DeckArchetype.Midrange, 3, 3, 0, 3, LadderBand.Bronze, LadderBand.Legend),
            null, encounter.NpcDeck.GroupBy(card => card, StringComparer.Ordinal).Select(cards => new NpcDeckCard(cards.Key, cards.Count())),
            Array.Empty<NpcDeckSideboard>());
        // With an empty deck, Derive supplies the same baseline weights and empty card rules.
        DeckPlan plan = AutoDeckPlan.Derive(deck);
        SkillProfile skill = null;
        if (catalog?.Tiers.Count > 0)
        {
            int tier = (round - 1) * (catalog.Tiers.Count - 1) / 7;
            int position = (round - 1) * LadderRules.LegendIndex / 7;
            skill = NpcDifficulties.Find(difficultyId).Apply(catalog.Tiers[tier], catalog.Tiers[0], position);
        }
        profile = new NpcProfile(id, 1, deck.Name, deck.Id, null, 0, Mission, skill?.Budget ?? NpcCatalog.All[0].Budget, plan.Id);
        return skill == null ? (IFrameSlicedGoldenPilot)new GoldenPilot(profile, plan) : SkilledPilot.Wrap(profile, skill, seed, plan);
    }
}
