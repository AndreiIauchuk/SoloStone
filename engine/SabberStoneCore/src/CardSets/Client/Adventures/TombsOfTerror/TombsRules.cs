// SPDX-License-Identifier: AGPL-3.0-only
// Tombs of Terror: the rules the engine core calls (a turn's draw, a locked hand) and the run facts its cards read (bosses
// defeated, an upgraded tavern, the Hero Power the run starts its games with, damage waiting for a Plague Lord). The campaign,
// not the engine, owns the run; this only carries what a game of it needs.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using SabberStoneCore.Actions;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;

namespace SabberStoneCore.CardSets.Client.Adventures.TombsOfTerror
{
    /// <summary>What one Tombs of Terror game knows about its run, and the hooks the engine core calls for its cards.</summary>
    public static class TombsRules
    {
        private sealed class RunFacts
        {
            public Card HeroPowerChoice;
            public int PlagueLordDamage;
            public bool Escaped;
            public int EscapeHealth = -1;
            public List<Card> NextBossBonus = new List<Card>();
        }

        private static readonly ConditionalWeakTable<Game, RunFacts> Runs = new ConditionalWeakTable<Game, RunFacts>();

        private static RunFacts Facts(Game game) => Runs.GetOrCreateValue(game);

        private const int RunKey = 19023;
        private static IPlayable Run(Game game) => PayloadRules.Entries(game.Player1, RunKey).FirstOrDefault();

        /// <summary>Prepares a game of a run: what the campaign tells the cards of this game.</summary>
        public static void InstallRun(Game game, int bossesDefeated, bool tavernUpgraded = false)
        {
            var run = Run(game) ?? PayloadRules.StoreCard(game.Player1, RunKey, Cards.FromId("GAME_005"), 0);
            run[PayloadRules.Value] = Math.Max(0, bossesDefeated);
            run[PayloadRules.Generation] = tavernUpgraded ? 1 : 0;
        }

        public static bool HasRun(Game game) => Run(game) != null;

        public static int BossesDefeated(Game game) => Run(game)?[PayloadRules.Value] ?? 0;

        public static bool TavernUpgraded(Game game) => Run(game)?[PayloadRules.Generation] == 1;

        /// <summary>The run's Hero Power from now on (Explorer Retraining, Stolen Titan Secrets); null when the run keeps its own.</summary>
        public static Card HeroPowerChoice(Controller owner) => owner == null ? null : Facts(owner.Game).HeroPowerChoice;

        public static void SetHeroPower(Controller owner, Card power)
        {
            if (owner == null || power == null) return;
            Facts(owner.Game).HeroPowerChoice = power;
        }

        /// <summary>Damage carried over to the next fight with the chapter's Plague Lord (Gnomebliterator).</summary>
        public static int PlagueLordDamage(Game game) => Facts(game).PlagueLordDamage;

        public static void AddPlagueLordDamage(Game game, int amount)
        {
            if (amount > 0) Facts(game).PlagueLordDamage += amount;
        }

        /// <summary>Tea Time: cards whose bonus the next boss game receives.</summary>
        public static void AddNextBossBonus(Controller owner, Card card)
        {
            if (owner != null && card != null) Facts(owner.Game).NextBossBonus.Add(card);
        }

        public static IReadOnlyList<Card> NextBossBonus(Game game) => Facts(game).NextBossBonus.ToArray();

        /// <summary>Hearthstone: the player leaves the fight for a tavern. True when the run records the escape.</summary>
        public static bool EscapeToTavern(Controller owner)
        {
            if (owner == null || owner != owner.Game.Player1 || !HasRun(owner.Game)) return false;
            var facts = Facts(owner.Game);
            facts.Escaped = true;
            facts.EscapeHealth = owner.Opponent.Hero?.Health ?? 0;
            return true;
        }

        public static bool Escaped(Game game) => Facts(game).Escaped;

        /// <summary>The boss's Health when the player escaped; -1 when they did not.</summary>
        public static int EscapeHealth(Game game) => Facts(game).EscapeHealth;

        /// <summary>The player is fighting a Bazaar Bob tavern, not a boss.</summary>
        public static bool IsTavern(Game game) =>
            game?.Player2?.Hero != null && SharedAdventure.AdventureTavernRules.IsHost(game.Player2.Hero.Card);

        // ---------------------------------------------------------------- hooks the engine core calls

        /// <summary>Tombs of Terror, Brann's Dino Tracking (ULDA_Brann_HP3): "At the start of your turn, Discover which card you
        /// draw." The turn's draw (Actions/DrawReplacementRules.TryReplaceNormalDraw) becomes the Hero Power's Discover among the
        /// cards of the deck; with an empty deck the ordinary draw (Fatigue) stays.</summary>
        internal static bool ReplacesTurnDraw(Controller c)
        {
            HeroPower power = c?.Hero?.HeroPower;
            if (power == null || power.Card.Id != "ULDA_Brann_HP3" || c.DeckZone.IsEmpty || power.Card.Power?.PowerTask == null) return false;
            power.Card.Power.PowerTask.Process(c.Game, c, power, null);
            return true;
        }

        /// <summary>Tombs of Terror's Disks of Swiftness (its player enchantment ULDA_102e on the other player): "Your opponent
        /// must pass their first 2 turns." While it lasts this player can play no card (Actions/PlayLockRules.BlocksPlay).</summary>
        internal static bool MustPassTurn(Controller c) =>
            c?.Opponent?.AppliedEnchantments?.Exists(e => e.Card.Id == "ULDA_102e") == true;
    }

    /// <summary>A later phase of a Plague Lord: at or below <see cref="HealthAtOrBelow"/> its Hero Power becomes
    /// <see cref="HeroPowerCardId"/>, its deck is replaced by <see cref="Deck"/> and it draws <see cref="ExtraCards"/>.</summary>
    public sealed class TombsBossPhase
    {
        public int HealthAtOrBelow { get; set; }
        public string HeroPowerCardId { get; set; }
        public string[] Deck { get; set; } = Array.Empty<string>();
        public string[] ExtraCards { get; set; } = Array.Empty<string>();
    }

    /// <summary>
    /// A Plague Lord whose Health has reached a later phase's threshold changes phase: its Hero Power becomes that phase's, its
    /// deck is replaced by that phase's deck and it draws the phase's extra cards (wiki Plague Lords, Boss rules). Called by the
    /// Plague Lords' hero cards after they take damage and by effects that lower their Health another way; does nothing for any
    /// other boss, for a dead one, or when no new threshold is reached. Several thresholds crossed at once: the last one counts,
    /// and the boss's maximum Health is capped at that phase's threshold (200/100) while its current Health stays as it is.
    /// </summary>
    public static class TombsBossPhases
    {
        // The later phases wait on the boss's side as payload entries: one header per phase (Value: the Health threshold,
        // Link: the Hero Power, Generation: its order) and one entry per card of its deck (Value 1: an extra card drawn at once).
        private const int PhaseKey = 19021, PhaseCardKey = 19022;

        /// <summary>Installs the phases a fight starts with (empty for an ordinary boss). Call before <see cref="Game.StartGame"/>.</summary>
        public static void Install(Controller boss, IReadOnlyList<TombsBossPhase> phases)
        {
            if (boss == null || phases == null) return;
            for (int i = 0; i < phases.Count; i++)
            {
                var phase = phases[i];
                var power = phase.HeroPowerCardId == null ? null : Cards.FromId(phase.HeroPowerCardId);
                if (phase.HealthAtOrBelow <= 0 || power != null && power.Type != CardType.HERO_POWER)
                    throw new ArgumentException("A boss phase needs a positive Health threshold and a Hero Power card.");
                var header = PayloadRules.StoreCard(boss, PhaseKey, Cards.FromId("GAME_005"), 0);
                header[PayloadRules.Value] = phase.HealthAtOrBelow;
                header[PayloadRules.Link] = power?.AssetId ?? 0;
                header[PayloadRules.Generation] = i + 1;
                foreach (var (ids, extra) in new[] { (phase.Deck, 0), (phase.ExtraCards, 1) })
                    foreach (string id in ids ?? Array.Empty<string>())
                    {
                        var card = Cards.FromId(id);
                        if (card == null || card.Type == CardType.ENCHANTMENT || card.Type == CardType.HERO_POWER) continue;
                        var entry = PayloadRules.StoreCard(boss, PhaseCardKey, card, 0);
                        entry[PayloadRules.Generation] = i + 1;
                        entry[PayloadRules.Value] = extra;
                    }
            }
        }

        /// <summary>Enters the deepest phase whose threshold the boss's Health has reached.</summary>
        public static void Advance(Game game)
        {
            Controller boss = game?.Player2;
            Hero hero = boss?.Hero;
            if (hero == null || hero.Health <= 0 || hero.ToBeDestroyed || game.State == State.COMPLETE) return;
            var reached = PayloadRules.Entries(boss, PhaseKey)
                .Where(p => p[PayloadRules.Value] > 0 && hero.Health <= p[PayloadRules.Value])
                .OrderBy(p => p[PayloadRules.Generation]).ToArray();
            if (reached.Length == 0) return;
            var phase = reached[reached.Length - 1];
            int index = phase[PayloadRules.Generation];
            int threshold = phase[PayloadRules.Value];
            foreach (var done in reached) done[PayloadRules.Value] = 0;
            var power = phase[PayloadRules.Link] > 0 ? Cards.FromAssetId(phase[PayloadRules.Link]) : null;
            if (power != null)
            {
                SharedAdventure.AdventureHeroPowers.Replace(boss, hero, power);
                TombsFinale.ApplyPhaseCost(game);
            }
            // The phase caps the boss's maximum Health (a Plague Lord's phases are 200 and 100) while its current Health stays.
            if (threshold > 0 && hero.BaseHealth > threshold)
            {
                int health = hero.Health;
                hero.BaseHealth = threshold;
                hero.Damage = Math.Max(0, threshold - health);
            }
            // Vesh keeps his undrawn Surprises when his phase changes; every other card of the old deck leaves it.
            bool murlocLord = hero.Card.Id.StartsWith("ULDA_BOSS_39h", StringComparison.Ordinal);
            foreach (var old in boss.DeckZone.ToArray())
                if (!murlocLord || old.Card.Id != "ULDA_801t") boss.SetasideZone.Add(boss.DeckZone.Remove(old));
            var cards = PayloadRules.Entries(boss, PhaseCardKey).Where(e => e[PayloadRules.Generation] == index).ToArray();
            var extras = new List<IPlayable>();
            foreach (var entry in cards)
            {
                if (boss.DeckZone.IsFull) break;
                var card = Entity.FromCard(boss, entry.Card, new EntityData { [GameTag.CREATOR] = hero.Id }, boss.DeckZone);
                if (entry[PayloadRules.Value] != 0) extras.Add(card);
            }
            boss.DeckZone.Shuffle();
            foreach (var extra in extras)
                if (extra.Zone == boss.DeckZone) Generic.Draw(boss, extra);
            if (hero.Card.Id == TombsFinale.BossId)
            {
                if (power?.Id == "ULDA_BOSS_67p3" && boss.DeckZone.FirstOrDefault(card => card.Card.Id == "ULDA_BOSS_67t") is Spell plague)
                {
                    boss.SetasideZone.Add(boss.DeckZone.Remove(plague));
                    Generic.CastSpell(boss, game, plague, null, 0);
                }
                while (boss.HandZone.Count < 9 && !boss.DeckZone.IsEmpty) Generic.Draw(boss);
            }
            game.OnRandomHappened(true);
        }

        /// <summary>How many later phases the boss has entered in this game (0 for an ordinary boss or a Plague Lord still in the
        /// phase it started the game in).</summary>
        public static int PhasesEntered(Game game) => game?.Player2 == null ? 0
            : PayloadRules.Entries(game.Player2, PhaseKey).Count(p => p[PayloadRules.Value] == 0);
    }
}
