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

    /// <summary>Keeps decision lines (" reuse="), candidate lines and turn summaries; other trace lines are not AI thinking.</summary>
    internal static void Add(string line)
    {
        if (line == null || !(line.Contains(" reuse=") || line.Contains(" turn-summary ") || line.Contains(" candidates=["))) return;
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
