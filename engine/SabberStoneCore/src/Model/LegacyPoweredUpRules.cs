using System.Collections.Generic;
using System.Linq;
using SabberStoneCore.Conditions;
using SabberStoneCore.Enums;
using SabberStoneCore.Model.Entities;

namespace SabberStoneCore.Model
{
    /// <summary>Legacy play conditions shared by powers and their hand glow.</summary>
    internal static class LegacyPoweredUpRules
    {
        internal static readonly SelfCondition LowHealth = SelfCondition.IsHealth(12, RelaSign.LEQ);
        internal static readonly SelfCondition Beast = SelfCondition.IsControllingRace(Race.BEAST);
        internal static readonly SelfCondition ShadowformTwo = SelfCondition.IsHeroPowerCard("EX1_625t");
        internal static readonly SelfCondition ShadowformVoid = SelfCondition.IsHeroPowerCard("ICC_830p");

        internal static bool HoldingDragon(IPlayable source) => source.Controller.HandZone
            .Any(p => p != source && p is ICharacter character && character.IsRace(Race.DRAGON));
        internal static bool AnotherMech(IPlayable source) => source.Controller.BoardZone
            .Any(p => p != source && p.IsRace(Race.MECHANICAL));
        internal static bool ControlsBeast(IPlayable source) => Beast.Eval(source);
        internal static bool HasBattlecryTarget(IPlayable source) => source.HasAnyValidPlayTargets;
        internal static bool EmptyHand(IPlayable source) => !source.Controller.HandZone.Any(p => p != source);
        internal static bool FourEnemyMinions(IPlayable source) => source.Controller.Opponent.BoardZone.CountExceptUntouchables >= 4;
        internal static bool MortalStrike(IPlayable source) => LowHealth.Eval(source.Controller.Hero);
        internal static bool WeaponEquipped(IPlayable source) => SelfCondition.IsAnyWeaponEquiped.Eval(source.Controller.Hero);
        internal static bool InShadowform(IPlayable source) => ShadowformTwo.Eval(source) || ShadowformVoid.Eval(source);

        internal static void Apply(Dictionary<string, Card> cards)
        {
            cards["CORE_KAR_062"].PoweredUpWhen(HoldingDragon); // Core Netherspite Historian: Discovers a Dragon if holding one
            cards["CORE_LOE_039"].PoweredUpWhen(AnotherMech); // Core Gorillabot A-3: Discovers a Mech if controlling another
            cards["CORE_TRL_111"].PoweredUpWhen(ControlsBeast); // Core Headhunter's Hatchet: gains Durability with a Beast
            cards["TRL_111"].PoweredUpWhen(ControlsBeast); // Headhunter's Hatchet: gains Durability with a Beast
            cards["CORE_BRM_013"].PoweredUpWhen(EmptyHand); // Core Quick Shot: draws a card if the hand is empty after playing
            cards["EX1_085"].PoweredUpWhen(FourEnemyMinions); // Mind Control Tech: takes a minion if the opponent has four
            cards["EX1_408"].PoweredUpWhen(MortalStrike); // Mortal Strike: deals 6 damage at 12 or less Health
            cards["EX1_409"].PoweredUpWhen(WeaponEquipped); // Upgrade!: buffs an equipped weapon
            cards["EX1_625"].PoweredUpWhen(InShadowform); // Shadowform: upgrades the Hero Power if already in Shadowform
            // #366: the Beast-conditional classic cards share the Headhunter's Hatchet glow predicate, so the hand cue
            // tracks a friendly Beast entering and leaving the board while their powers answer the same condition.
            cards["EX1_539"].PoweredUpWhen(ControlsBeast);   // Kill Command: 5 damage instead of 3
            if (cards.TryGetValue("VAN_EX1_539", out var classicKillCommand))
                classicKillCommand.PoweredUpWhen(ControlsBeast); // Classic Kill Command: 5 damage instead of 3
            if (cards.TryGetValue("VAN_EX1_085", out var classicMindControlTech))
                classicMindControlTech.PoweredUpWhen(FourEnemyMinions); // Classic Mind Control Tech: takes a minion if the opponent has four
            if (cards.TryGetValue("VAN_DS1_070", out var classicHoundmaster))
                classicHoundmaster.PoweredUpWhen(HasBattlecryTarget); // Classic Houndmaster: buffs a friendly Beast
            cards["GVG_080"].PoweredUpWhen(ControlsBeast);   // Druid of the Fang: transforms with a Beast
            cards["AT_010"].PoweredUpWhen(ControlsBeast);    // Ram Wrangler: summons a random Beast with a Beast
            cards["LOE_073"].PoweredUpWhen(ControlsBeast);   // Fossilized Devilsaur: gains Taunt with a Beast
        }
    }
}
