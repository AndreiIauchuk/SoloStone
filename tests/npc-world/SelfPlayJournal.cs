using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SabberStoneCore.Model;
using SabberStoneCore.Tasks.PlayerTasks;

// Writes a self-play game as the journal of a played match, so tools that read those journals can review it. Seat 2 is the
// reviewed bot, with its search data; seat 1 takes the human's place and keeps only its actions.
internal sealed class SelfPlayJournal : IDisposable
{
    private readonly Game game;
    private readonly PlaytestRecord record;
    private readonly MatchRecorder recorder;
    private readonly MatchEventLog events;
    private readonly List<string> lines = new List<string>();
    private readonly List<string> problems = new List<string>();
    internal string Problem => problems.Count > 0 ? string.Join("; ", problems) : record.Enabled ? null : "journal stopped";

    internal SelfPlayJournal(string directory, string id, Game game, NpcProfile bot, LocalDeck first, LocalDeck second,
        int seed, SkillProfile skill)
    {
        if (id.Length == 0 || id.Any(c => !(char.IsLetterOrDigit(c) || c == '-')))
            throw new ArgumentException("A journalled game needs a label of letters, digits and dashes: " + id);
        this.game = game;
        Directory.CreateDirectory(directory);
        // Not PlaytestRecord.Open: that keeps only the newest matches of the folder.
        var writer = new StreamWriter(new FileStream(Path.Combine(directory, id + ".jsonl"), FileMode.Create, FileAccess.Write, FileShare.Read),
            new UTF8Encoding(false));
        record = new PlaytestRecord(writer, PlaytestRecord.Header(id, bot, first, second, seed, PlaytestRecord.EngineSourceIdentity, null,
            PlaytestRecord.AssemblyHash(typeof(SelfPlayJournal).Assembly), null, encounter: new Dictionary<string, object> {
                { "skill", skill.Id }, { "personality", "self-play" } }, firstPlayer: game.FirstPlayer.PlayerId), problems.Add);
        recorder = new MatchRecorder(problems.Add) { Inner = record };
        events = new MatchEventLog(id, lines.Add);
        Observe();
    }
    internal void Mulligan(int seat, IReadOnlyList<int> keeps) { recorder.OnMulligan(seat, keeps); After(); }
    internal void Action(int seat, int turn, PlayerTask task, DriverTrace trace, GoldenContext context, GoldenDecision decision, double milliseconds)
    {
        string action = BotAction.From(task).ToString();
        if (seat == 1) recorder.OnHumanAction(turn, action, -1, new int[0], false);
        // A forced move or a driver fallback has no search of its own.
        else if (decision == null || trace.FallbackReason != null || decision.Action.ToString() != action) record.OnNpcAction(turn, action);
        else recorder.OnDecision(context, decision, "none", decision.SearchInfo.Reused, decision.Nodes, milliseconds, 0);
        After();
    }
    internal void MainBegin() => After("main-begin");
    // The journal's result is seat 1's.
    internal void Result(string result) => recorder.OnResult(result, game.Turn);
    private void After(string kind = null) { recorder.PostAction(game, kind); Observe(); }
    private void Observe()
    {
        events.Observe(game, game.PowerHistory.Last);
        if (lines.Count > 0) { record.OnEvents(lines.ToArray()); lines.Clear(); }
        // Self-play outruns the disk queue, and a full queue closes the journal.
        record.FlushAndWait(5000);
    }
    public void Dispose() => record.Dispose();
}
