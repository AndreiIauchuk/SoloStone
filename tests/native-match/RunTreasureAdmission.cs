using System;
using System.Collections.Generic;
using System.Linq;
using PegasusGame;
using SabberStoneCore.Enums;

internal static partial class Program
{
    private static void RunTreasureAdmission(string onlyCard = null)
    {
        foreach (string id in new[] { "LOOTA_834", "LOOTA_836", "LOOTA_805", "LOOTA_813", "LOOTA_843", "LOOTA_820", "LOOTA_839", "EX1_279" })
        {
            if (onlyCard != null && onlyCard != id) continue;
            bool takeover = id == "EX1_279";
            var encounter = new EncounterSpec {
                PlayerHero = "HERO_08", PlayerDeck = MageRunDeck.Split(','), PlayerStartingHealth = 25,
                PlayerHand = new[] { id }, NpcHero = takeover ? "LOOTA_BOSS_15h" : "LOOTA_BOSS_18h",
                NpcDeck = GiantRatDeck.Split(','), NpcBoard = new[] { "CS2_120", "CS2_171" },
                NpcCoin = false, FirstPlayer = 1, MissionId = 2663,
            };
            var capture = new Capture();
            var match = new NativeMatch(capture.Send, "warrior", "warrior", 4242) {
                Encounter = encounter, DebugScenario = DebugScenario.Parse("humanMana=10\nhumanSeat=first"), BotTrace = _ => { },
            };
            match.Start();
            match.SendChoices(capture.Last<EntityChoices>(17).Id, new List<int>());

            var game = match.Game;
            var human = game.Player1;
            var boss = game.Player2;
            var card = human.HandZone.Single(other => other.Card.Id == id);
            var minion = boss.BoardZone.First();
            int hand = human.HandZone.Count;
            var previousDeck = human.DeckZone.Select(other => other.Id).ToHashSet();
            if (takeover)
            {
                boss.Hero.Damage = boss.Hero.BaseHealth - 10;
                FlushFieldHistory(match);
            }
            var options = capture.Last<AllOptions>(14);
            int play = options.Options.FindIndex(option => option.MainOption?.Id == card.Id);
            Check(play >= 0, "run admission offers " + id);
            int target = takeover ? boss.Hero.Id : id is "LOOTA_805" or "LOOTA_813" ? minion.Id : 0;
            match.SendOption(options.Id, play, target, -1, 0);

            bool resolved = id switch {
                "LOOTA_834" => human.HandZone.Count == hand + 2,
                "LOOTA_836" => human.HandZone.IsFull,
                "LOOTA_805" => minion.Controller == human,
                "LOOTA_813" => human.BoardZone.Any(copy => copy.Card.Id == minion.Card.Id && copy.Id != minion.Id),
                "LOOTA_843" => boss.BoardZone.IsEmpty && human.DeckZone.Any(shuffled => shuffled.Card.Id == id),
                "LOOTA_820" => human.DeckZone.Any(redealt => !previousDeck.Contains(redealt.Id)),
                "LOOTA_839" => human.BoardZone.Count > 0,
                "EX1_279" => game.State == State.RUNNING && boss.Hero.Card.Id == "LOOTA_BOSS_32h"
                    && game[GameTag.MISSION_EVENT] == 103,
                _ => false,
            };
            Check(resolved, "the run admission fixture exercises " + id);
            AdmitFixture("dungeon-run", id, human.PlayerId, capture.HistorySnapshots(), game);
        }
    }
}
