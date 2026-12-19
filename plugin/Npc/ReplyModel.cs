using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SabberStoneCore.Model;
using SabberStoneCore.Tasks.PlayerTasks;

public static class ReplyModel
{
    internal const int BeamWidth = 4;
    internal static int VerificationAllowance(int witnessLength) => 4 * witnessLength;
    internal static int WitnessLimit(int replyNodes, bool ownSecrets = false) =>
        Math.Min(Math.Max(1, replyNodes), TurnBeam.MaxLineActions) + (ownSecrets ? 2 : 1) * (TurnBeam.SettlementLimit + 1);
    // Search/settlement reservation, before the shared verification pool.
    internal static int SearchAllowance(int samples, int replyNodes, bool ownSecrets = false) =>
        samples * (replyNodes + BeamWidth * (TurnBeam.SettlementLimit + 1) + 3
            + (ownSecrets ? WitnessLimit(replyNodes, true) : 0)) + 3;
    // Honest worst-case job bound; ordinary samples need no verification.
    internal static int NodeAllowance(int samples, int replyNodes, bool ownSecrets = false) =>
        SearchAllowance(samples, replyNodes, ownSecrets) + samples * VerificationAllowance(WitnessLimit(replyNodes, ownSecrets));
    public static ReplyJob Job(FairBotState leaf, NpcProfile profile, int seed, DeckPlanEvaluator evaluator,
        IEnumerable<string> publiclyPlayed = null, int replyNodes = -1, int samples = -1) => new ReplyJob(leaf, profile, seed, evaluator, publiclyPlayed, replyNodes, samples);
    internal static (FairBotState Actual, FairBotState Policy) SampleRoots(FairBotState ended, HandSample sample,
        int seed, bool keepDeckOrder, bool searchPolicy = false)
    {
        var determinized = ended.Determinize(sample.Cards, seed);
        var actual = determinized.ForReply(keepDeckOrder: keepDeckOrder);
        var policy = searchPolicy && ended.HasOwnSecrets
            ? determinized.ForReply(sampleSecrets: true, keepDeckOrder: keepDeckOrder) : null;
        return (actual, policy);
    }
    internal static double Blend(IEnumerable<KeyValuePair<double, double>> outcomes, double beta)
    {
        var sorted = outcomes.OrderBy(p => p.Key).ToArray(); double mass = sorted.Sum(p => p.Value);
        if (mass <= 0) throw new InvalidOperationException("Reply weights must be positive.");
        double mean = sorted.Sum(p => p.Key * p.Value) / mass, left = mass * .25, worst = 0;
        foreach (var p in sorted) { double take = Math.Min(left, p.Value); worst += take * p.Key; left -= take; if (left <= 0) break; }
        return (1 - beta) * mean + beta * worst / (mass * .25);
    }
}

internal sealed class ReplyLethalWitness
{
    internal readonly HandSample Sample;
    internal readonly IReadOnlyList<BotAction> Line;
    internal readonly int Seed;
    internal readonly bool KeepDeckOrder;

    internal ReplyLethalWitness(HandSample sample, IReadOnlyList<BotAction> line, int seed, bool keepDeckOrder)
    {
        Sample = sample; Line = line; Seed = seed; KeepDeckOrder = keepDeckOrder;
    }
}

public sealed class ReplyJob : INodeJob
{
    private FairBotState leaf;
    private FairFacts facts;
    private int settledChoices;
    private readonly NpcProfile profile;
    private readonly DeckPlanEvaluator evaluator;
    private readonly int seed, replyNodes, samples;
    private readonly double uncertainValue;
    private readonly string[] played;
    private FairBotState ended;
    private ReplySample current;
    private int index;
    // Parallel mode (GoldenPilot.ParallelReplyEnabled): one forked sample per task; the owner reduces in index order.
    private ReplySample[] running;
    private Task[] tasks;
    private List<string>[] faults;
    private List<(FairBotState Root, IReadOnlyList<BotAction> Line, double Score)>[] observed;
    private int cancelled, owed;
    private bool reduced;
    private readonly List<KeyValuePair<double, double>> outcomes = new List<KeyValuePair<double, double>>();
    private readonly List<KeyValuePair<double, double>> survivals = new List<KeyValuePair<double, double>>();
    private readonly List<KeyValuePair<double, double>> unknowns = new List<KeyValuePair<double, double>>();
    private readonly List<ReplyLethalWitness> lethalWitnesses = new List<ReplyLethalWitness>();
    internal IReadOnlyList<ReplyLethalWitness> LethalWitnesses => lethalWitnesses.AsReadOnly();
    internal bool HasUntestedLoss { get; private set; }
    private int SampleSeed(int i) => unchecked(seed + 7919 * (i + 1));
    // True while worker samples run; the runner polls this instead of stepping, so waiting charges no nodes.
    internal bool Waiting => tasks != null && !reduced && tasks.Any(t => !t.IsCompleted);
    // Joined so no worker outlives the decision; each stops after its current node.
    internal void Cancel() { Interlocked.Exchange(ref cancelled, 1); if (tasks != null && !reduced) try { Task.WaitAll(tasks); } catch (AggregateException) { } }
    private bool KeepDeckOrder => profile.Fixes.On("own-deck-value");
    internal IReadOnlyList<KeyValuePair<double, double>> Outcomes => GoldenData.Copy(outcomes);
    internal IReadOnlyList<KeyValuePair<double, double>> Untested => GoldenData.Copy(unknowns);
    internal Action<FairBotState, IReadOnlyList<BotAction>, double> ObserveSample { get; set; }
    public bool IsDone { get; private set; }
    public int Nodes { get; private set; }
    public double Value { get; private set; }
    // Conservative lower bound: verified losses and untested holdouts both withhold survival credit.
    internal double? Survival { get; private set; }
    private void Finish()
    {
        if (outcomes.Sum(o => o.Value) > 0) {
            double beta = GoldenAblation.MeanReply ? 0 : profile.Personality.ReplyBlendBeta;
            Value = ReplyModel.Blend(outcomes, beta);
            if (survivals.Any(o => o.Key < 1 && o.Value > 0))
                Survival = ReplyModel.Blend(survivals, beta);
        } else if (Value <= -999000) Survival = 0;
        // Reply settlement has no verified root-to-end witness; sampled wins cannot certify own lethal.
        if (Value >= 999000) Value = uncertainValue;
        IsDone = true;
    }
    public IReadOnlyList<HandSample> Samples { get; private set; } = new HandSample[0];
    internal ReplyJob(FairBotState leaf, NpcProfile profile, int seed, DeckPlanEvaluator evaluator, IEnumerable<string> publiclyPlayed, int replyNodes, int samples = -1)
    {
        this.samples = samples < 0 ? profile.Budget.ReplyK : samples;
        this.leaf = leaf; facts = leaf.Facts; this.profile = profile; this.seed = seed; this.evaluator = evaluator;
        this.replyNodes = replyNodes < 0 ? profile.Budget.ReplyR : replyNodes;
        played = (publiclyPlayed ?? Enumerable.Empty<string>()).ToArray(); Value = leaf.Evaluate(evaluator);
        uncertainValue = Math.Max(-998000, Math.Min(998000, Value));
    }
    public void StepNode()
    {
        if (IsDone) return; Nodes++;
        if (ended == null) {
            if (Math.Abs(Value) >= 999000) { Finish(); return; }
            // A capped own line can stop inside a pending choice (Discover, Reborn picks): answer it with the
            // engine-ordered pick, one node each, as TurnBeam settles reply leaves; never END_TURN over it.
            if (leaf.HasPendingChoice) {
                if (settledChoices++ < TurnBeam.SettlementLimit && leaf.CanExpand) {
                    try { leaf = leaf.Apply(leaf.OrderedActions.First()); facts = leaf.Facts; Value = leaf.Evaluate(evaluator); }
                    catch (Exception error) when (FairHistory.IsPrivate(error)) { Finish(); }
                    catch (SimulationFailureException error) { leaf.ReportFault(error); Finish(); }
                } else Finish();
                return;
            }
            try { ended = leaf.ForReplyEndTurn(); }
            catch (Exception error) when (FairHistory.IsPrivate(error)) {
                Finish(); return;
            }
            Value = GoldenAblation.LegacyEval ? ended.Evaluate() : ended.Evaluate(evaluator);
            if (Math.Abs(Value) >= 999000 || ended.Facts.CurrentPlayerId == facts.Own.PlayerId) { Finish(); return; }
            return;
        }
        if (Samples.Count == 0) {
            var f = ended.Facts;
            var brain = profile.Budget.Brain;
            Samples = brain != null && brain.ReplyPrior != ReplyPrior.Class
                ? CardFrequencies.Sample(DeckInference.Table(ended.ReplyClass, played, brain), f.Opponent.Hand.Count(c => c.Unknown),
                    samples, f.Opponent.Mana, seed, played)
                : CardFrequencies.Sample(ended.ReplyClass, f.Opponent.Hand.Count(c => c.Unknown),
                    samples, f.Opponent.Mana, seed, played);
            return;
        }
        if (index == 0 && current == null && tasks == null && GoldenPilot.ParallelReplyEnabled && Samples.Count > 1) { Launch(); return; }
        if (tasks != null) { StepParallel(); return; }
        if (index >= Samples.Count) {
            Finish(); return;
        }
        current = current ?? NewSample(index, ended, (root, line, score) => ObserveSample?.Invoke(root, line, score));
        current.Step();
        if (current.IsDone) { Reduce(current, index++); current = null; }
    }
    private ReplySample NewSample(int i, FairBotState root, Action<FairBotState, IReadOnlyList<BotAction>, double> observe) =>
        new ReplySample(root, facts, profile, evaluator, Samples[i], i, SampleSeed(i), KeepDeckOrder, replyNodes, Value, uncertainValue, observe);
    // Forks run on the owner thread; workers touch only their fork and buffers. Nothing reaches pilot budgets, logs or Unity.
    private void Launch()
    {
        int n = Samples.Count;
        running = new ReplySample[n]; faults = new List<string>[n];
        observed = new List<(FairBotState, IReadOnlyList<BotAction>, double)>[n];
        for (int i = 0; i < n; i++) {
            var fault = faults[i] = new List<string>();
            var seen = observed[i] = new List<(FairBotState, IReadOnlyList<BotAction>, double)>();
            running[i] = NewSample(i, ended.ForkForSearch(fault.Add), (root, line, score) => seen.Add((root, line, score)));
        }
        // Workers claim samples in index order; each sample's result is independent of which worker runs it.
        int next = -1;
        tasks = Enumerable.Range(0, Math.Max(1, Math.Min(n, GoldenPilot.ReplyWorkers))).Select(_ => Task.Run(() => {
            int i;
            while (Volatile.Read(ref cancelled) == 0 && (i = Interlocked.Increment(ref next)) < n) {
                var s = running[i];
                while (!s.IsDone && Volatile.Read(ref cancelled) == 0) s.Step();
            }
        })).ToArray();
    }
    // Reduces in sample index order and then pays the samples' node count one step per call, so budgets match the serial
    // run whatever the thread timing: launch + (total - 1) paid steps + the finishing step equals serial's total + 1.
    private void StepParallel()
    {
        if (!reduced) {
            Task.WaitAll(tasks);
            int total = 0;
            for (int i = 0; i < running.Length; i++) {
                foreach (var seen in observed[i]) ObserveSample?.Invoke(seen.Root, seen.Line, seen.Score);
                foreach (var fault in faults[i]) leaf.FaultReporter?.Invoke(fault);
                Reduce(running[i], i); total += running[i].Steps;
            }
            owed = total - 1; reduced = true;
        }
        if (owed > 0) { owed--; return; }
        Finish();
    }
    private void Reduce(ReplySample sample, int i)
    {
        // A failing artificial sample contributes no mass; surviving weights normalize in Blend.
        if (!sample.Contributes) return;
        double weight = Samples[i].Weight;
        outcomes.Add(new KeyValuePair<double, double>(sample.Score, weight));
        // Unknown holdouts are not evidence of survival. Keep their mass separate and rank its lower bound.
        survivals.Add(new KeyValuePair<double, double>(Math.Max(0, 1 - sample.VerifiedLoss - sample.Untested), weight));
        unknowns.Add(new KeyValuePair<double, double>(sample.Untested, weight));
        if (sample.VerifiedLoss > 0) lethalWitnesses.Add(new ReplyLethalWitness(Samples[i], sample.Witness, SampleSeed(i), KeepDeckOrder));
        HasUntestedLoss |= sample.Untested > 0;
    }
}

// One hand sample: width-4 reply beam, actual-root replay and loss verification, one node per Step. It reads only its
// own state and immutable inputs, so ReplyJob runs it inline or on a worker with a forked state, with the same result.
internal sealed class ReplySample
{
    private readonly FairBotState ended;
    private readonly FairFacts facts;
    private readonly NpcProfile profile;
    private readonly DeckPlanEvaluator evaluator;
    private readonly HandSample sample;
    private readonly int index, seed, replyNodes;
    private readonly bool keepDeckOrder;
    private readonly double baseValue, uncertainValue;
    private readonly Action<FairBotState, IReadOnlyList<BotAction>, double> observe;
    private FairBotState sampleRoot, actualRoot, actualReply;
    private IReadOnlyList<BotAction> actualLine, verificationLine;
    private int actualIndex, actualSettlements;
    private bool actualEnded;
    private readonly List<BotAction> actualWitness = new List<BotAction>();
    private TurnBeam beam;
    private LethalJob verification;
    private double sampleValue;
    internal int Steps { get; private set; }
    internal bool IsDone { get; private set; }
    internal bool Contributes { get; private set; }
    internal double Score { get; private set; }
    internal double VerifiedLoss { get; private set; }
    internal double Untested { get; private set; }
    internal IReadOnlyList<BotAction> Witness { get; private set; }
    internal ReplySample(FairBotState ended, FairFacts facts, NpcProfile profile, DeckPlanEvaluator evaluator, HandSample sample,
        int index, int seed, bool keepDeckOrder, int replyNodes, double baseValue, double uncertainValue,
        Action<FairBotState, IReadOnlyList<BotAction>, double> observe)
    {
        this.ended = ended; this.facts = facts; this.profile = profile; this.evaluator = evaluator; this.sample = sample;
        this.index = index; this.seed = seed; this.keepDeckOrder = keepDeckOrder; this.replyNodes = replyNodes;
        this.baseValue = baseValue; this.uncertainValue = uncertainValue; this.observe = observe;
    }
    internal void Step()
    {
        Steps++;
        try {
            if (actualLine != null) {
                if (!actualEnded && actualIndex < actualLine.Count && actualReply.CanExpand
                    && actualReply.Actions.Contains(actualLine[actualIndex])) {
                    var action = actualLine[actualIndex++];
                    actualReply = actualReply.Apply(action); actualWitness.Add(action);
                    actualEnded = action.Type == PlayerTaskType.END_TURN;
                    return;
                }
                // A different Secret can invalidate the policy tail. Settle the real prefix before scoring it.
                if (!actualReply.IsTerminal && actualReply.Facts.CurrentPlayerId == actualRoot.Facts.Own.PlayerId
                    && !actualEnded) {
                    if (actualReply.HasPendingChoice) {
                        if (actualSettlements++ >= TurnBeam.SettlementLimit || !actualReply.CanExpand) {
                            Complete(uncertainValue, 0); return;
                        }
                        var choice = actualReply.OrderedActions.First();
                        actualReply = actualReply.Apply(choice); actualWitness.Add(choice);
                    } else {
                        var end = actualReply.ReplyEndTurnAction;
                        actualReply = actualReply.ForReplyEndTurn(); actualWitness.Add(end); actualEnded = true;
                    }
                    return;
                }
                double actualScore = GoldenAblation.LegacyEval ? -actualReply.Evaluate()
                    : evaluator.ReplyValue(actualReply.Facts, facts, actualReply.ForReplyHand(facts));
                var line = actualWitness.ToArray(); actualLine = null;
                sampleRoot = actualRoot;
                ScoreSample(actualScore, line, actualReply);
                return;
            }
            if (verification != null) {
                verification.StepNode();
                if (verification.IsDone) Complete(sampleValue, verification.VerifiedReplyWinShare, verification.UntestedReplyShare);
                return;
            }
            if (beam == null) {
                var roots = ReplyModel.SampleRoots(ended, sample, seed, keepDeckOrder, searchPolicy: true);
                actualRoot = roots.Policy != null ? roots.Actual : null;
                sampleRoot = roots.Policy ?? roots.Actual;
                beam = GoldenAblation.LegacyEval ? new TurnBeam(sampleRoot, s => s.Evaluate(), replyNodes, ReplyModel.BeamWidth, true)
                    : new TurnBeam(sampleRoot, s => -evaluator.ReplyValue(s.Facts, facts, s.ForReplyHand(facts)), replyNodes, ReplyModel.BeamWidth, true,
                        prune: profile.Budget.Brain != null && profile.Budget.Brain.Prune);
                beam.SettleFallback = profile.Fixes.On("settle-fallback");
                return;
            }
            beam.StepNode();
            if (beam.IsDone) {
                var best = beam.Leaves.Where(n => !double.IsNegativeInfinity(n.Value))
                    .OrderByDescending(n => n.Value).ThenBy(n => n.Key, StringComparer.Ordinal).FirstOrDefault();
                if (best == null && beam.Leaves.Count > 0) throw new InvalidOperationException("No settled reply leaf.");
                double score = best == null ? baseValue : -best.Value;
                if (actualRoot != null && best != null && best.Actions.Count > 0) {
                    // Policy searches a belief; only the real, owner-known Secret determines the scored outcome.
                    actualReply = actualRoot; actualLine = best.Actions; actualIndex = 0; actualSettlements = 0; actualEnded = false; actualWitness.Clear();
                } else ScoreSample(score, best?.Actions, best?.State);
            }
        }
        catch (Exception error) when (!(error is OutOfMemoryException)) {
            if (!FairHistory.IsPrivate(error)) ended.FaultReporter?.Invoke("reply-sample-fault index=" + index + " error=" + error);
            if (verification != null) { Complete(sampleValue, verification.VerifiedReplyWinShare, verification.UntestedReplyShare); return; }
            IsDone = true;
        }
    }
    private void ScoreSample(double score, IReadOnlyList<BotAction> line, FairBotState state)
    {
        observe?.Invoke(sampleRoot, line, score);
        // Terminal sentinels select the reply policy, never its continuous utility. Verified losses
        // contribute only to Survival; independent holdouts measure random danger without the optimized roll.
        sampleValue = Math.Abs(score) >= 999000
            ? state != null && !GoldenAblation.LegacyEval
                ? evaluator.ReplyValue(state.Facts, facts, state.ForReplyHand(facts), terminal: false)
                : uncertainValue
            : score;
        if (score <= -999000 && line != null && line.Count > 0) {
            // Reserved upstream, independently of how much of R the beam consumed. Each replay action is charged.
            verification = LethalJob.Verify(sampleRoot, line, ReplyModel.VerificationAllowance(line.Count), measureReplies: true);
            verificationLine = line;
        } else Complete(sampleValue, 0, score <= -999000 ? 1 : 0);
    }
    private void Complete(double score, double verifiedLoss, double untested = 0)
    {
        Score = score; VerifiedLoss = verifiedLoss; Untested = untested; Witness = verificationLine;
        Contributes = IsDone = true;
    }
}
