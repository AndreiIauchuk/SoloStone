using System.Collections.Generic;
using System.Linq;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;
using SabberStoneCore.Tasks.PlayerTasks;
using static ReplyTests;

// Self-play b7-2-divine-spirit turn 15: a proven win began with needless steps. One drew a card, so the changed hand ended the plan,
// the lethal budget was gone, and the opponent lived on 2 health.
public static class LethalTrimTests
{
    private static IPlayable Hand(Game g, string id, int cost) { var c = Entity.FromCard(g.Player1, Cards.FromId(id), zone: g.Player1.HandZone); c.Cost = cost; return c; }
    private static BotAction Act(FairBotState s, IEntity source, IEntity target) => s.Actions.First(a => a.Source == source.Id && a.Target == target.Id);
    private static BotAction[] Trim(Game g, params (IEntity Source, IEntity Target)[] steps)
    {
        var state = View(g); var line = new List<BotAction>();
        foreach (var (source, target) in steps) { var a = Act(state, source, target); line.Add(a); state = state.Apply(a); }
        Check(state.Facts.Own.PlayState == PlayState.WON, "fixture premise: the line wins");
        var job = new LethalTrim(View(g), line); Run(job, 1); return job.Line.ToArray();
    }
    public static void TestNeedlessStepsAreLeftOut()
    {
        var g = Fixture(CardClass.PRIEST, CardClass.SHAMAN); g.Player2.Hero.Damage = 18;
        var attacker = Board(g, true, "CS2_182", true); attacker.AttackDamage = 4; attacker.Health = 6; var own = Board(g, true, "CS2_231");
        var shield = Hand(g, "CS2_004", 1); var spirit = Hand(g, "CS2_236", 2); var fire = Hand(g, "CS1_129", 1);
        var line = Trim(g, (shield, own), (spirit, attacker), (fire, attacker), (attacker, g.Player2.Hero));
        Check(line.Select(a => a.Source).SequenceEqual(new[] { spirit.Id, fire.Id, attacker.Id }), "the draw goes, both needed buffs stay: " + string.Join(";", line.Select(a => a.ToString())));
    }
    public static void TestASecretKeepsEveryStep()
    {
        var g = Fixture(CardClass.PRIEST, CardClass.MAGE); g.Player2.Hero.Damage = 27;
        var attacker = Board(g, true, "CS2_182", true); var own = Board(g, true, "CS2_231"); var spirit = Hand(g, "CS2_236", 2);
        var line = new[] { Act(View(g), spirit, own), Act(View(g), attacker, g.Player2.Hero) };
        Entity.FromCard(g.Player2, Cards.FromId("EX1_287"), zone: g.Player2.SecretZone);
        var job = new LethalTrim(View(g), line); Check(job.IsDone && job.Line.Count == 2, "a step can test for the Secret");
    }
    // The win is played to its end without searching again, even with the lethal budget spent.
    public static void TestProvenWinIsPlayedToItsEnd()
    {
        var g = Fixture(CardClass.PRIEST, CardClass.SHAMAN); g.Player2.Hero.Damage = 10; g.Player1.BaseMana = 5;
        for (int i = 0; i < 2; i++) Board(g, true, "CS2_231");
        var attacker = Board(g, true, "CS2_182", true); attacker.AttackDamage = 4; attacker.Health = 6;
        Hand(g, "CS2_236", 2); Hand(g, "CS2_236", 2); Hand(g, "CS1_129", 1); Hand(g, "CS2_004", 1);
        var profile = NpcCatalog.All[0]; var pilot = new GoldenPilot(profile);
        for (int step = 1; step <= 6 && g.State != State.COMPLETE; step++) {
            var view = View(g); var job = pilot.Job(view, new GoldenContext(1, step, 71, profile)); Run(job, 1);
            Check(job.Result.Value >= 999000, "step " + step + " still follows the win: " + job.Result.Action + " replan=" + job.Result.SearchInfo.Replan + " line=" + string.Join(";", pilot.LastLine.Select(x => x.ToString())));
            if (step == 1) while (pilot.RemainingLethalNodes > 0) pilot.ChargeLethal();
            var a = job.Result.Action;
            Check(g.Process(g.Player1.Options().First(t => BotActionOf(t).Equals(a))), "play " + a);
        }
        Check(g.Player1.PlayState == PlayState.WON, "the proven win is reached");
    }
    // The live runner finishes a decision's lethal search before the decision's first step.
    public static void TestTheRunnerPlaysAProvenWinWithoutSearching()
    {
        var g = Fixture(CardClass.PRIEST, CardClass.SHAMAN); g.Player2.Hero.Damage = 18; g.Player1.BaseMana = 6;
        var attacker = Board(g, true, "CS2_182", true); attacker.AttackDamage = 4; attacker.Health = 6; Board(g, true, "CS2_231");
        var shield = Hand(g, "CS2_004", 1); Hand(g, "CS2_236", 2); Hand(g, "CS1_129", 1);
        var profile = InfiniteStatsTests.Elite(); var pilot = new GoldenPilot(profile); var played = new List<BotAction>();
        double clock = 0; int decision = 0, lethal = 0; bool ended = false;
        var runner = new NpcTurnRunner(profile, "proven-win", () => clock += .001, () => !ended, () => new GoldenContext(1, ++decision, 71, profile),
            context => { var job = pilot.Job(View(g), context); lethal = pilot.RemainingLethalNodes; return job; },
            reason => throw new System.InvalidOperationException("fallback " + reason),
            result => {
                Check(pilot.RemainingLethalNodes > 0, "fixture premise: lethal budget is left");
                if (played.Count > 0) Check(pilot.RemainingLethalNodes == lethal && result.Nodes <= 1, "step " + (played.Count + 1) + " searched again: " + result.Nodes);
                played.Add(result.Action); g.Process(g.Player1.Options().First(t => BotActionOf(t).Equals(result.Action)));
                ended = g.State == State.COMPLETE || result.Action.Type == PlayerTaskType.END_TURN;
            }, () => true, _ => { }, turnNodes: profile.Budget.TurnNodes);
        runner.Start(); for (int i = 0; runner.Active && i < 100000; i++) { runner.Tick(); clock += 14; }
        Check(g.Player1.PlayState == PlayState.WON, "the proven win is reached");
        Check(played.Count == 3 && played.All(a => a.Source != shield.Id), "the trimmed draw stays out: " + string.Join(";", played.Select(a => a.ToString())));
    }
    private static BotAction BotActionOf(PlayerTask t) => BotAction.From(t);
}
