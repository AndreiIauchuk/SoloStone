using System.Linq;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;
using static ReplyTests;

// Self-play b8-2-doomguard-zoo turn 15: with a charge minion in hand and the opponent on 1 health, the bot played Knife Juggler and
// another minion as a proven win. The knife had two targets and hit the wrong one.
public static class RandomLethalTests
{
    private static Game Position(bool enemyMinion, bool charge)
    {
        var g = Fixture(CardClass.WARLOCK, CardClass.WARLOCK); g.Player2.Hero.Damage = 29; g.Player1.BaseMana = 5;
        Board(g, true, "NEW1_019"); if (enemyMinion) Board(g, false, "CS2_182");
        foreach (var id in charge ? new[] { "CS2_231", "CS2_124" } : new[] { "CS2_231" }) {
            var c = Entity.FromCard(g.Player1, Cards.FromId(id), zone: g.Player1.HandZone); c.Cost = 3;
        }
        return g;
    }
    // The position is the same every time; only the random numbers differ.
    private static LethalJob[] Search(Game g) => Enumerable.Range(1, 60).Select(seed => {
        var view = FairBotState.Create(g, g.Player1.PlayerId, seed, DeckStyle.Tempo, new FairOptions { RemoveOpponentSecrets = true });
        var job = LethalSolver.Job(view, 4000); Run(job, 1); return job;
    }).ToArray();

    public static void TestALuckyHitIsNotAProvenWin()
    {
        var found = Search(Position(true, false)).Count(j => j.Result.Outcome == LethalOutcome.Found);
        Check(found == 0, "a 50% knife was called a proven win " + found + " of 60 times");
    }
    public static void TestTheCertainWinIsFoundInstead()
    {
        var g = Position(true, true); int charger = g.Player1.HandZone.Last().Id;
        var jobs = Search(g);
        Check(jobs.All(j => j.Result.Outcome == LethalOutcome.Found), "the charge minion always wins");
        int lucky = jobs.Count(j => j.Result.Line.All(a => a.Source != charger));
        Check(lucky == 0, "the win relied on the knife " + lucky + " of 60 times");
    }
    public static void TestARandomHitWithOneTargetStaysAWin()
    {
        Check(Search(Position(false, false)).All(j => j.Result.Outcome == LethalOutcome.Found), "the knife can only hit the hero");
    }
}
