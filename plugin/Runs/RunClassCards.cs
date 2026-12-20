using System;
using System.Collections.Generic;
using System.Linq;

// The class-card source the run rules ship with: NativeRunModes and tests/runs both hand it to RunAdmission.Evaluate, so
// the plugin's class pools and the suite's are the same cards. Every deckable Wild collectible card of a class, one id per
// name (a reprint shares its original's name). Cards.IsFormatLegal(c, FormatType.FT_WILD) keeps playable Hero cards (the
// Death Knights) while excluding base hero portraits and hero skins (HERO* ids; skins are never collectible) and Classic
// VAN_ cards (legal in the Classic format only), so no extra filtering is needed here.
public static class RunClassCards
{
    internal static IEnumerable<SabberStoneCore.Model.Card> Eligible(string cardClass) =>
        SabberStoneCore.Model.Cards.All.Where(c =>
            SabberStoneCore.Model.Cards.IsFormatLegal(c, SabberStoneCore.Enums.FormatType.FT_WILD)
            && c.Class.ToString() == cardClass)
#if ENGINE_SOURCE
            .Where(SabberStoneCore.Model.OfflinePoolPolicy.Load().AllowsCard)
            // #481: a loot bucket is a random offer, so the retail-banned groups (quests, Fabled, Old Gods, Titans,
            // three-rune) and the conditional groups (Herald, Imbue, C'Thun, Galakrond/Invoke) stay out. Standalone
            // Colossal minions stay eligible. Curated buckets that name their cards by id are unaffected; these are
            // the general class pools.
            .Where(c => !SabberStoneCore.Model.GenerationBans.DraftExcluded(c))
#endif
            .OrderBy(c => c.Id, StringComparer.Ordinal);

    public static IEnumerable<string> ClassCards(string cardClass) => Eligible(cardClass)
            .GroupBy(c => c.Name).Select(g => g.Select(c => c.Id).OrderBy(id => id, StringComparer.Ordinal).First())
            .OrderBy(id => id, StringComparer.Ordinal).ToList();
}
