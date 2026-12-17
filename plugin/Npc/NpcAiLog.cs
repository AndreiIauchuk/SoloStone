using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

/// <summary>The NPC's thinking log for the match tracker's AI tab: the last <see cref="Capacity"/> decision, candidate and
/// turn-summary lines, as the runner formats them for LOCAL_AI. Thread-safe; cleared at match start.</summary>
internal static class NpcAiLog
{
    internal const int Capacity = 200;
    private static readonly Queue<string> lines = new Queue<string>();
    internal static int Version { get; private set; }

    internal static void Begin(string id, int turnNodes, int planNodes, int lethalNodes, double turnSearchSeconds)
    {
        lock (lines)
        {
            lines.Clear();
            lines.Enqueue(string.Format(CultureInfo.InvariantCulture, "npc={0} turnNodes={1} planNodes={2} lethalNodes={3} turnSearchSeconds={4:0.##}",
                id, turnNodes, planNodes, lethalNodes, turnSearchSeconds));
            Version++;
        }
    }

    // Raw trace line explaining one finalist's value (journal candidate value); see TurnSearchTrace.Breakdown.
    internal static string Breakdown(string npc, IEnumerable<string> actions, double value, double? survival, double resistance, long face, double unused,
        double beta, IReadOnlyList<KeyValuePair<double, double>> outcomes, IReadOnlyList<KeyValuePair<double, double>> untested, double? survivalBlend, double softVeto,
        string ownTerms = null)
    {
        Func<double, string> f = x => x.ToString("0.###", CultureInfo.InvariantCulture);
        string head = "npc=" + npc + " value-breakdown actions=[" + string.Join(";", actions) + "] value=" + f(value)
            + (ownTerms == null ? "" : " own{" + ownTerms + "}");
        if (survival.HasValue)
            return head + " path=doomed base=-1000000 survival=" + f(survival.Value) + "(x500=" + f(survival.Value * 500) + ") resistance=" + f(resistance)
                + "(atan*100=" + f(Math.Atan(resistance) * 100) + ") faceDamage=" + face + "(atan=" + f(Math.Atan(face)) + ") unusedResources=" + f(unused)
                + "(atan*.01=" + f(Math.Atan(-unused) * .01) + ")";
        if (outcomes.Count == 0) return head + " path=static";
        var sorted = outcomes.OrderBy(p => p.Key).ToArray(); double mass = sorted.Sum(p => p.Value), left = mass * .25, worst = 0;
        foreach (var p in sorted) { double take = Math.Min(left, p.Value); worst += take * p.Key; left -= take; if (left <= 0) break; }
        return head + " path=blend beta=" + f(beta) + " mean=" + f(sorted.Sum(p => p.Key * p.Value) / mass) + " worstQuartile=" + f(worst / (mass * .25))
            + " sampleCount=" + sorted.Length + " scores=" + string.Join(",", sorted.Take(14).Select(p => f(p.Key) + ":" + f(p.Value)))
            + " untested=" + f(untested.Sum(p => p.Key * p.Value) / mass) + " survival=" + (survivalBlend.HasValue ? f(survivalBlend.Value) : "-")
            + (softVeto != 0 ? " softVeto=" + f(-softVeto) : "");
    }

    // One sampled enemy-reply outcome of the finalist whose actions=[...] it repeats: the score is the sum of its terms.
    internal static string Sample(string npc, IEnumerable<string> actions, double weight, double score, string reply, string terms) =>
        "npc=" + npc + " value-breakdown actions=[" + string.Join(";", actions) + "] sample w=" + weight.ToString("0.###", CultureInfo.InvariantCulture)
        + " score=" + score.ToString("0.###", CultureInfo.InvariantCulture) + " reply=[" + reply + "] terms{" + terms + "}";

    /// <summary>Keeps decision lines (" reuse="), candidate lines and turn summaries; other trace lines are not AI thinking.</summary>
    internal static void Add(string line)
    {
        if (line == null || !(line.Contains(" reuse=") || line.Contains(" turn-summary ") || line.Contains(" value-breakdown ") || line.Contains(" candidates=["))) return;
        lock (lines)
        {
            lines.Enqueue(line);
            while (lines.Count > Capacity) lines.Dequeue();
            Version++;
        }
    }

    internal static void Clear() { lock (lines) { lines.Clear(); Version++; } }

    internal static string[] Snapshot() { lock (lines) return lines.ToArray(); }
}
