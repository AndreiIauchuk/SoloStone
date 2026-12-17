// The match tracker's AI log ring buffer (NpcAiLog). Client-free.
internal static class NpcAiLogTests
{
    private static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception("npc ai log: " + name);
        Console.WriteLine("PASS npc ai log: " + name);
    }

    internal static void Run()
    {
        NpcAiLog.Begin("elite", 9000, 3000, 500, 45);
        Check(NpcAiLog.Snapshot().Single() == "npc=elite turnNodes=9000 planNodes=3000 lethalNodes=500 turnSearchSeconds=45", "match start shows the profile budget");
        NpcAiLog.Add("npc=elite WARNING decision-cost=x");
        NpcAiLog.Add("fallback=Timeout");
        Check(NpcAiLog.Snapshot().Length == 1, "other trace lines are ignored");
        NpcAiLog.Add("npc=elite turn=1 reuse=0 nodes=5");
        NpcAiLog.Add("match=m turn=1 action=x candidates=[a=1]");
        NpcAiLog.Add("npc=elite turn-summary turn=1 actions=1");
        Check(NpcAiLog.Snapshot().Length == 4, "decision, candidate and summary lines are kept, newest last");
        string doomed = NpcAiLog.Breakdown("elite", new[] { "HERO_POWER", "END_TURN" }, -999672.6, .25, 3, 7, 2, .5, null, null, null, 0);
        Check(doomed.Contains("path=doomed base=-1000000 survival=0.25(x500=125) resistance=3(atan*100=124.905) faceDamage=7(atan=1.429)"), "doomed breakdown terms");
        string blend = NpcAiLog.Breakdown("elite", new string[0], 10, null, 0, 0, 0, .5, new[] { new KeyValuePair<double, double>(0, 1), new KeyValuePair<double, double>(40, 1) },
            new[] { new KeyValuePair<double, double>(0, 1), new KeyValuePair<double, double>(0, 1) }, 1, 12);
        Check(blend.Contains("path=blend beta=0.5 mean=20 worstQuartile=0 sampleCount=2 scores=0:1,40:1 untested=0 survival=1 softVeto=-12"), "blend breakdown terms");
        NpcAiLog.Add(blend);
        Check(NpcAiLog.Snapshot().Length == 5, "value-breakdown lines are kept");
        string sample = NpcAiLog.Sample("elite", new[] { "PLAY_CARD:57(Azure Drake)" }, .125, 12.5, "END_TURN:0", "ownLife=10,hand=2.5");
        Check(sample == "npc=elite value-breakdown actions=[PLAY_CARD:57(Azure Drake)] sample w=0.125 score=12.5 reply=[END_TURN:0] terms{ownLife=10,hand=2.5}", "sample line");
        NpcAiLog.Add(sample);
        Check(NpcAiLog.Snapshot().Length == 6, "sample lines are kept");
        for (int i = 0; i < NpcAiLog.Capacity + 20; i++) NpcAiLog.Add("npc=elite turn=" + i + " reuse=0");
        var lines = NpcAiLog.Snapshot();
        Check(lines.Length == NpcAiLog.Capacity && lines[^1].Contains("turn=" + (NpcAiLog.Capacity + 19) + " "), "capped to the newest lines");
        int before = NpcAiLog.Version;
        NpcAiLog.Begin("x", 1, 1, 1, 0);
        Check(NpcAiLog.Snapshot().Length == 1 && NpcAiLog.Version != before, "cleared at match start and the version moves");
    }
}
