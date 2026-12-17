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
        for (int i = 0; i < NpcAiLog.Capacity + 20; i++) NpcAiLog.Add("npc=elite turn=" + i + " reuse=0");
        var lines = NpcAiLog.Snapshot();
        Check(lines.Length == NpcAiLog.Capacity && lines[^1].Contains("turn=" + (NpcAiLog.Capacity + 19) + " "), "capped to the newest lines");
        int before = NpcAiLog.Version;
        NpcAiLog.Begin("x", 1, 1, 1, 0);
        Check(NpcAiLog.Snapshot().Length == 1 && NpcAiLog.Version != before, "cleared at match start and the version moves");
    }
}
