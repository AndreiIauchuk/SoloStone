using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;
using static ReplyTests;

// Reply samples scored on worker tasks must equal the serial run: value, survival, node count, observed samples, faults.
public static class ParallelReplyTests
{
    private static string R(double x) => x.ToString("R", CultureInfo.InvariantCulture);
    private static string Describe(Game game, int seed, bool parallel, bool corruptFirstSample)
    {
        bool previous = GoldenPilot.ParallelReplyEnabled; GoldenPilot.ParallelReplyEnabled = parallel;
        try {
            var leaf = View(game); var faults = new List<string>(); leaf.FaultReporter = faults.Add;
            var job = ReplyModel.Job(leaf, NpcCatalog.All[0], seed, new DeckPlanEvaluator(DeckPlans.DragonWarrior), null, 24, 4);
            var observed = new List<string>();
            job.ObserveSample = (root, line, score) => observed.Add(string.Join(",", line) + "@" + R(score));
            var scheduler = new NodeScheduler(100000); scheduler.Enqueue(job);
            bool corrupted = false;
            while (!job.IsDone) {
                scheduler.Step(1);
                // A hand that does not match the masked hand fails its sample, which then contributes no mass.
                if (corruptFirstSample && !corrupted && job.Samples.Count > 0) {
                    corrupted = true;
                    var samples = job.Samples.ToArray(); samples[0] = new HandSample(new string[0], samples[0].Weight);
                    typeof(ReplyJob).GetProperty("Samples").GetSetMethod(true).Invoke(job, new object[] { samples });
                }
            }
            bool ran = typeof(ReplyJob).GetField("tasks", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(job) != null;
            Check(ran == parallel, "parallel path " + (parallel ? "did not run" : "ran while disabled"));
            Check(!corruptFirstSample || faults.Count == 1 && job.Outcomes.Count == job.Samples.Count - 1, "failed sample must add a fault and no mass");
            return R(job.Value) + "|" + (job.Survival.HasValue ? R(job.Survival.Value) : "-") + "|" + job.Nodes + "|"
                + string.Join(";", job.Outcomes.Select(o => R(o.Key) + "x" + R(o.Value))) + "|" + string.Join(";", job.Untested.Select(o => R(o.Key)))
                + "|" + job.LethalWitnesses.Count + "|" + string.Join(";", observed) + "|" + string.Join(";", faults.Select(f => string.Join(" ", f.Split(' ').Take(2))));
        }
        finally { GoldenPilot.ParallelReplyEnabled = previous; }
    }
    private static Game Board1()
    {
        var g = Fixture(); Board(g, true, "CS2_182", true); Board(g, false, "CS2_182");
        Entity.FromCard(g.Player2, Cards.FromId("CS2_182"), zone: g.Player2.HandZone);
        return g;
    }
    private static Game OwnSecret()
    {
        var g = Board1(); Entity.FromCard(g.Player1, Cards.FromId("EX1_287"), zone: g.Player1.SecretZone);
        return g;
    }
    // Cancelling mid-reply must leave no worker running.
    public static void TestParallelReplyCancelJoinsWorkers()
    {
        bool previous = GoldenPilot.ParallelReplyEnabled; GoldenPilot.ParallelReplyEnabled = true;
        try {
            var job = ReplyModel.Job(View(Board1()), NpcCatalog.All[0], 5, new DeckPlanEvaluator(DeckPlans.DragonWarrior), null, 24, 4);
            var field = typeof(ReplyJob).GetField("tasks", BindingFlags.Instance | BindingFlags.NonPublic);
            while (!job.IsDone && field.GetValue(job) == null) job.StepNode();
            var tasks = (System.Threading.Tasks.Task[])field.GetValue(job);
            Check(tasks != null, "parallel reply did not launch");
            job.Cancel();
            Check(tasks.All(t => t.IsCompleted), "cancel must join every reply worker");
        }
        finally { GoldenPilot.ParallelReplyEnabled = previous; }
    }
    public static void TestParallelReplyEqualsSerial()
    {
        Check(!GoldenPilot.ParallelReplyEnabled, "parallel reply scoring must default off");
        foreach (var fixture in new Func<Game>[] { Board1, OwnSecret })
            foreach (int seed in new[] { 5, 89 })
                foreach (bool corrupt in new[] { false, true }) {
                    string serial = Describe(fixture(), seed, false, corrupt);
                    int workers = GoldenPilot.ReplyWorkers;
                    try {
                        foreach (int count in new[] { 1, 2, workers })
                        {
                            GoldenPilot.ReplyWorkers = count;
                            Check(serial == Describe(fixture(), seed, true, corrupt),
                                "parallel reply differs from serial (seed " + seed + ", corrupt " + corrupt + ", workers " + count + ")");
                        }
                    }
                    finally { GoldenPilot.ReplyWorkers = workers; }
                }
    }
}
