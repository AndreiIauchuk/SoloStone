using System;
using System.Linq;
using SabberStoneCore.Config;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;
using SabberStoneCore.Tasks.PlayerTasks;
using static ReplyTests;

// Match 8cbdfd3a turn 20: the human was at 4 health after the attacks, both Soulfires were among the last 12 cards, and the
// bot ended the turn with 6 mana and an unused Life Tap.
public static class WinningDrawTests
{
    private static Game Position(int soulfires, out IEntity power, int life)
    {
        // The opening draws take four Yetis, so exactly these twelve cards are left and known.
        var cards = Enumerable.Range(0, 16).Select(i => Cards.FromId(i >= 7 && i < 7 + soulfires ? "EX1_308" : "CS2_182")).ToList();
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
    public static void TestDrawIsWeighedAgainstItsRisk()
    {
        Check(WinningDraws.WorthDrawing(1 / 6.0, 1, 1) && WinningDraws.WorthDrawing(1 / 6.0, .8, 1), "a small risk for one win in six");
        Check(!WinningDraws.WorthDrawing(1 / 6.0, .5, 1) && WinningDraws.WorthDrawing(1 / 6.0, .5, .6), "half of the replies winning is too much, unless the bot is in danger anyway");
        Check(!WinningDraws.WorthDrawing(0, 1, .5), "never without a winning card");
    }
}
