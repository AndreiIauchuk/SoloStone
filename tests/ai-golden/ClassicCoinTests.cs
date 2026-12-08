using System;
using System.Linq;
using SabberStoneCore.Config;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;
using SabberStoneCore.Tasks.PlayerTasks;
using static ReplyTests;

public static class ClassicCoinTests
{
    private sealed class Opening
    {
        internal Game Game;
        internal DeckPlan Plan;
        internal NpcProfile Profile;
        internal int CoinId, TwoDropId, EnemyId;
    }

    private static Opening Fixture(bool allowTwoDrop, bool twoDrop = false, bool enemyMinion = false)
    {
        var deck = Enumerable.Repeat(Cards.FromId("CS2_120"), 30).ToList();
        var game = new Game(new GameConfig {
            Player1HeroClass = CardClass.WARRIOR, Player2HeroClass = CardClass.MAGE,
            Player1Deck = deck, Player2Deck = deck.ToList(), StartPlayer = 1, Shuffle = false,
            SkipMulligan = true, History = true, Logging = false, RandomSeed = 7
        });
        game.StartGame();
        Check(game.Process(EndTurnTask.Any(game.Player1)), "fixture: first player passes");
        var coin = game.Player2.HandZone.Single(c => c.Card.Id == "GAME_005");
        foreach (var card in game.Player2.HandZone.Where(c => c.Id != coin.Id).ToArray()) {
            game.Player2.HandZone.Remove(card);
            game.Player2.SetasideZone.Add(card);
        }
        if (twoDrop) {
            var minion = Entity.FromCard(game.Player2, Cards.FromId("CS2_120"), zone: game.Player2.HandZone);
            Check(minion.Card.Cost == 2, "fixture: River Crocolisk is a 2-drop");
        }
        int enemyId = 0;
        if (enemyMinion) {
            var minion = (Minion)Entity.FromCard(game.Player1, Cards.FromId("CS2_120"), zone: game.Player1.BoardZone);
            minion.AttackDamage = 4;
            minion.Health = 1;
            enemyId = minion.Id;
        }
        var plan = new DeckPlan("classic-coin-test", "npc-classic-coin-test", null, null, null, null, null,
            null, null, null, null, DeckPlans.DragonWarrior.Weights, allowTwoDrop);
        return new Opening {
            Game = game, Plan = plan, Profile = NpcCatalog.All[0],
            CoinId = coin.Id, TwoDropId = twoDrop ? game.Player2.HandZone.Single(c => c.Card.Id == "CS2_120").Id : 0,
            EnemyId = enemyId
        };
    }

    private static FairBotState View(Opening opening) => FairBotState.Create(opening.Game, 2, 71, DeckStyle.Tempo,
        new FairOptions { RemoveOpponentSecrets = true, TrackOwnDeck = true, MaterializeOwnDeckTriggers = true });

    private static PlannedTurn Plan(Opening opening, FairBotState state = null)
    {
        var job = TurnPlanner.Job(state ?? View(opening), opening.Profile, opening.Plan, 71, 10000);
        Run(job);
        return job.Result;
    }

    public static void TestClassicCoinAndHeroPowerRequiresRemoval()
    {
        var idle = Fixture(allowTwoDrop: false);
        var idleLine = Plan(idle).Line;
        Check(!idleLine.Any(a => a.Source == idle.CoinId), "Classic control must not Coin into a face-only Hero Power");

        var removal = Fixture(allowTwoDrop: false, enemyMinion: true);
        var removalLine = Plan(removal).Line;
        Check(removalLine.Any(a => a.Source == removal.CoinId)
            && removalLine.Any(a => a.Type == PlayerTaskType.HERO_POWER && a.Target == removal.EnemyId),
            "Coin may enable a Hero Power that kills a minion");
    }

    public static void TestClassicAggroAndMidrangeCoinForTwoDropOnly()
    {
        var aggroOrMidrange = Fixture(allowTwoDrop: true, twoDrop: true);
        var line = Plan(aggroOrMidrange).Line;
        Check(line.Any(a => a.Source == aggroOrMidrange.CoinId) && line.Any(a => a.Source == aggroOrMidrange.TwoDropId),
            "Aggro/Midrange may spend Coin to play a 2-drop");
        var control = Fixture(allowTwoDrop: false, twoDrop: true);
        Check(!Plan(control).Line.Any(a => a.Source == control.CoinId),
            "Classic control must not spend Coin on a 2-drop");
    }

    public static void TestClassicCoinRestrictionSurvivesReplanAfterCoin()
    {
        var opening = Fixture(allowTwoDrop: false);
        var coin = opening.Game.Player2.Options().Single(a => a.Source?.Id == opening.CoinId);
        Check(opening.Game.Process(coin), "fixture: play Coin");
        var line = Plan(opening).Line;
        Check(!line.Any(a => a.Type == PlayerTaskType.HERO_POWER),
            "replanned Classic control turn must not use Coin for a face-only Hero Power");
    }
}
