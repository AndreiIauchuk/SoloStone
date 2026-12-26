using System;
using System.Linq;
using SabberStoneCore.Config;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;
using SabberStoneCore.Tasks.PlayerTasks;
using static ReplyTests;

// The opponent was at 4 health after the attacks and both Soulfires were among the last 12 cards, but the
// bot ended the turn with 6 mana and an unused Life Tap.
public static class WinningDrawTests
{
    private static Game Position(int soulfires, out IEntity power, int life, int demons = 0)
    {
        // The opening draws take four Yetis, so exactly these twelve cards are left and known.
        var cards = Enumerable.Range(0, 16).Select(i => Cards.FromId(i >= 7 && i < 7 + soulfires ? "EX1_308" : i >= 7 && i < 7 + soulfires + demons ? "CS2_065" : "CS2_182")).ToList();
        var other = Enumerable.Repeat(Cards.FromId("CS2_182"), 30).ToList();
        var g = new Game(new GameConfig { Player1HeroClass = CardClass.WARLOCK, Player2HeroClass = CardClass.PALADIN, Player1Deck = cards,
            Player2Deck = other, StartPlayer = 1, Shuffle = false, SkipMulligan = true, History = true, Logging = false, RandomSeed = 7 });
        g.StartGame();
        foreach (var p in new[] { g.Player1, g.Player2 }) {
            foreach (var c in p.HandZone.ToArray()) { p.HandZone.Remove(c); p.SetasideZone.Add(c); }
            p.BaseMana = 10; p.UsedMana = 0;
        }
        while (g.Player2.DeckZone.Count > 15) g.Player2.DeckZone.Remove(g.Player2.DeckZone.First());
        g.Player1.UsedMana = 4; g.Player1.Hero.Damage = 30 - life; g.Player2.Hero.Damage = 26;
        var weapon = (Weapon)Entity.FromCard(g.Player2, Cards.FromId("CS2_097")); g.Player2.Hero.AddWeapon(weapon); weapon.AttackDamage = 5;
        foreach (var (id, attack, health) in new[] { ("EX1_093", 2, 3), ("CS2_182", 4, 5) }) {
            var m = Board(g, true, id); m.AttackDamage = attack; if (m.Health > health) m.Damage = m.Health - health; m.IsExhausted = true; m.HasTaunt = true; }
        Board(g, false, "CS2_182", true); Board(g, false, "CS2_182", true);
        for (int i = 0; i < 4; i++) Entity.FromCard(g.Player2, Cards.FromId("CS2_120"), zone: g.Player2.HandZone);
        power = g.Player1.Hero.HeroPower; return g;
    }
    private static BotAction[] Plan(int soulfires, int life, out bool taps)
    {
        var g = Position(soulfires, out var power, life); var profile = NpcCatalog.All[0];
        var job = new TurnPlannerJob(View(g), profile, DeckPlans.DragonWarrior, 71, profile.Budget.PlanNodes, null); Run(job);
        var line = job.Result.Line.ToArray(); taps = line.Any(a => a.Type == PlayerTaskType.HERO_POWER && a.Source == power.Id);
        return line;
    }
    // At 9 health the tap lets more of the sampled replies kill, so the search itself ends the turn.
    public static void TestDrawsWhenACardWouldWin()
    {
        var line = Plan(2, 9, out bool taps);
        Check(taps && line.Last().Type != PlayerTaskType.END_TURN, "Life Tap with two winning cards among twelve, then plan again: " + string.Join(";", line.Select(a => a.ToString())));
    }
    public static void TestNoWinningDrawChangesNothing()
    {
        var line = Plan(0, 9, out bool taps);
        Check(!taps && line.Single().Type == PlayerTaskType.END_TURN, "no card in the deck wins: keep the safe turn");
    }
    public static void TestTooRiskyDrawStaysUnused()
    {
        Plan(2, 6, out bool taps);
        Check(!taps, "the tap costs more survival than one win in six is worth");
    }
    // Each card in the deck is as likely as any other for a plain draw, but Sense Demons can never draw a Soulfire.
    public static void TestATutorIsNotCreditedWithCardsItCannotDraw()
    {
        foreach (bool tutor in new[] { false, true }) {
            var g = Position(2, out var power, 9, 2); ((Playable)power).IsExhausted = tutor;
            if (tutor) Entity.FromCard(g.Player1, Cards.FromId("EX1_317"), zone: g.Player1.HandZone);
            var root = View(g); var end = root.Actions.First(a => a.Type == PlayerTaskType.END_TURN);
            var play = root.Actions.First(a => a.Source == (tutor ? g.Player1.HandZone[0].Id : power.Id));
            Check(root.Apply(play).DrawnSince(root).Length == (tutor ? 2 : 1), "fixture premise: the play draws");
            System.Collections.Generic.IEnumerable<bool> Safe(TurnLine l) { l.Survival = 1; yield return true; }
            var draws = new WinningDraws(root, new TurnLine { Actions = new System.Collections.Generic.List<BotAction> { end }, Survival = 1, EndTurnAction = end }, Safe);
            while (draws.Step()) {}
            Check(draws.Line == null == tutor, (tutor ? "Sense Demons" : "Life Tap") + ": " + (draws.Line == null ? "ends the turn" : string.Join(";", draws.Line)));
        }
    }
    // The simulated draw names a card before the question "what if it were another one" replaces it.
    public static void TestAReplacedDrawHasItsOwnCost()
    {
        int Cost(string drawn, string named, string board = null)
        {
            var g = Position(0, out var power, 20);
            foreach (var c in g.Player1.DeckZone.ToArray()) { g.Player1.DeckZone.Remove(c); g.Player1.SetasideZone.Add(c); Entity.FromCard(g.Player1, Cards.FromId(drawn), zone: g.Player1.DeckZone); }
            if (board != null) Board(g, true, board);
            for (int i = 0; i < 2; i++) Entity.FromCard(g.Player1, Cards.FromId("CS2_231"), zone: g.Player1.HandZone);
            g.AuraUpdate();
            var before = View(g); var after = before.Apply(before.Actions.First(a => a.Source == power.Id));
            var ids = after.DrawnSince(before); Check(ids.Length == 1, "fixture premise: one card drawn");
            var state = after.WithDrawnCard(named, ids); state = state.WithArtificialSeed(1);
            var card = state.Facts.Own.Hand.Single(c => c.EntityId == ids[0]); Check(card.CardId == named, "the named card: " + card.CardId);
            return card.Cost;
        }
        int giant = Cards.FromId("EX1_105").Cost, yeti = Cards.FromId("CS2_182").Cost, fireball = Cards.FromId("CS2_029").Cost;
        Check(Cost("CS2_182", "EX1_105") == giant - 2, "Mountain Giant costs 1 less for each other card: " + Cost("CS2_182", "EX1_105"));
        Check(Cost("EX1_105", "CS2_182") == yeti, "a Yeti keeps nothing of the Giant it replaces: " + Cost("EX1_105", "CS2_182"));
        Check(Cost("CS2_182", "CS2_029", "EX1_608") == fireball - 1, "Sorcerer's Apprentice: " + Cost("CS2_182", "CS2_029", "EX1_608"));
        Check(Cost("CS2_029", "CS2_182", "EX1_608") == yeti, "a minion after a cheaper spell: " + Cost("CS2_029", "CS2_182", "EX1_608"));
    }
    public static void TestDrawIsWeighedAgainstItsRisk()
    {
        Check(WinningDraws.WorthDrawing(1 / 6.0, 1, 1) && WinningDraws.WorthDrawing(1 / 6.0, .8, 1), "a small risk for one win in six");
        Check(!WinningDraws.WorthDrawing(1 / 6.0, .5, 1) && WinningDraws.WorthDrawing(1 / 6.0, .5, .6), "half of the replies winning is too much, unless the bot is in danger anyway");
        Check(!WinningDraws.WorthDrawing(0, 1, .5), "never without a winning card");
    }
}
