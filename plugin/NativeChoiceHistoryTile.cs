using System;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;

// The history tile of a Choose One play shows the chosen option's art. This postfix gives the tile the played card's art instead;
// the hover preview still shows both cards. A Titan ability keeps its own art, as the client intends. The hook is optional: a miss
// logs one warning and leaves the stock tile.
internal static class NativeChoiceHistoryTile
{
    private static ManualLogSource log;
    private static bool warned;
    private static FieldInfo ownerInfo, portrait;

    internal static void Install(Harmony harmony, ManualLogSource logger)
    {
        log = logger;
        try
        {
            var original = AccessTools.Method(typeof(HistoryManager), "DeterminePortraitTextureForTiles")
                ?? throw new MissingMethodException("HistoryManager", "DeterminePortraitTextureForTiles");
            var info = original.GetParameters()[1].ParameterType.GetElementType();
            ownerInfo = AccessTools.Field(info, "m_ownerInfo") ?? throw new MissingFieldException(info.Name, "m_ownerInfo");
            portrait = AccessTools.Field(info, "m_portraitTexture") ?? throw new MissingFieldException(info.Name, "m_portraitTexture");
            harmony.Patch(original, postfix: new HarmonyMethod(typeof(NativeChoiceHistoryTile), nameof(UsePlayedCardPortrait)));
            ClientChecks.NoteSelfAdapting(original);
        }
        catch (Exception error) { log?.LogWarning("Choose One history tile hook unavailable: " + error.Message); }
    }

    private static void UsePlayedCardPortrait(object[] __args)
    {
        try
        {
            var option = (Entity)__args[0];
            // The copy taken when the card was played: a Druid of the Claw has already changed form by now.
            var owner = ownerInfo.GetValue(__args[1]) as HistoryInfo;
            var played = owner?.GetDuplicatedEntity() ?? owner?.GetOriginalEntity();
            if (played == null || played.GetEntityId() != option.GetTag(GAME_TAG.PARENT_CARD) || played.IsActivatableMinion()) return;
            var texture = NativeCreationPortrait.PortraitOf(GameUtils.TranslateCardIdToDbId(played.GetCardId()), option.GetPremiumType());
            if (texture != null) portrait.SetValue(__args[1], texture);
        }
        catch (Exception error)
        {
            if (warned) return;
            warned = true;
            log?.LogWarning("Choose One history tile kept its stock art: " + error.Message);
        }
    }
}
