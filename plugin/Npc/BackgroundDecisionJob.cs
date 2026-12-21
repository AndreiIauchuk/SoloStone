using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

// Runs a live Golden/Skilled decision job on a single background worker thread via INpcBackgroundSearch,
// keeping Unity's main thread free for smooth rendering while preserving deterministic node ordering.
//
// Node accounting: NpcTurnRunner books INpcBackgroundSearch.BackgroundNodes as lethal-worker nodes, so only the inner
// job's own lethal workers belong there. The planning steps this worker runs are owner search the runner's scheduler
// never stepped directly: they reach the runner once, via the finished decision's SearchInfo.UnscheduledNodes
// (main-thread steps already count in the scheduler).
internal sealed class BackgroundDecisionJob : IGoldenDecisionJob, INpcThinkingCandidates,
    INpcSearchContinuation, INpcPassValidation, INpcPlanNodeCap, INpcBackgroundSearch,
    INpcSearchDepth, INpcLethalBound
{
    private readonly IGoldenDecisionJob inner;
    private readonly int nodeBudget;
    private readonly Action<string> originalFaultReporter;
    private readonly List<string> bufferedFaults = new List<string>();
    private readonly object faultLock = new object();
    private readonly bool lethalPlausible;

    private Task worker;
    private volatile bool workerStarted;
    private volatile bool workerDone;
    private volatile bool innerDone;
    private int cancelled;
    private int nodesRun;           // worker-thread steps of the inner job
    private GoldenDecision charged; // the decision that already carries nodesRun in UnscheduledNodes
    private long deadlineTicks;
    private Exception workerError;
    private BotAction[] publishedCandidates = Array.Empty<BotAction>();
    private string publishedLethalResult = "unavailable";

    internal BackgroundDecisionJob(IGoldenDecisionJob inner, int nodeBudget,
        Action<Action<string>> rebindFaultReporter, Action<string> originalFaultReporter)
    {
        this.inner = inner ?? throw new ArgumentNullException(nameof(inner));
        this.nodeBudget = Math.Max(1, nodeBudget);
        this.originalFaultReporter = originalFaultReporter;
        this.lethalPlausible = (inner as INpcLethalBound)?.LethalPlausible == true;
        rebindFaultReporter?.Invoke(BufferFault);
        publishedLethalResult = inner.LethalResult;
        if (inner.IsDone)
        {
            innerDone = true;
            workerDone = true;
            publishedCandidates = SnapshotCandidates(inner);
        }
    }

    private void BufferFault(string line)
    {
        if (string.IsNullOrEmpty(line)) return;
        lock (faultLock) bufferedFaults.Add(line);
    }

    private void DrainFaults()
    {
        if (originalFaultReporter == null) return;
        string[] copy;
        lock (faultLock)
        {
            if (bufferedFaults.Count == 0) return;
            copy = bufferedFaults.ToArray();
            bufferedFaults.Clear();
        }
        for (int i = 0; i < copy.Length; i++) originalFaultReporter(copy[i]);
    }

    private static BotAction[] SnapshotCandidates(IGoldenDecisionJob job)
    {
        var list = (job as INpcThinkingCandidates)?.Candidates;
        if (list == null || list.Count == 0) return Array.Empty<BotAction>();
        var copy = new BotAction[list.Count];
        for (int i = 0; i < list.Count; i++) copy[i] = list[i];
        return copy;
    }

    private void EnsureStarted(double milliseconds)
    {
        if (innerDone || workerStarted) return;
        double clampedMs = Math.Max(1.0, milliseconds);
        long ticks = (long)(clampedMs * Stopwatch.Frequency / 1000.0);
        Interlocked.Exchange(ref deadlineTicks, Stopwatch.GetTimestamp() + Math.Max(1L, ticks));
        workerStarted = true;
        worker = Task.Run(RunWorker);
    }

    private void RunWorker()
    {
        try
        {
            int localNodes = 0;
            while (!inner.IsDone && Volatile.Read(ref cancelled) == 0 && localNodes < nodeBudget)
            {
                if (localNodes > 0 && Stopwatch.GetTimestamp() >= Interlocked.Read(ref deadlineTicks)) break;
                inner.StepNode();
                localNodes++;
                Interlocked.Exchange(ref nodesRun, localNodes);
                if (localNodes == 1 || (localNodes & 31) == 0)
                {
                    Volatile.Write(ref publishedCandidates, SnapshotCandidates(inner));
                    Volatile.Write(ref publishedLethalResult, inner.LethalResult);
                }
            }
            Volatile.Write(ref publishedLethalResult, inner.LethalResult);
            if (inner.IsDone)
            {
                Volatile.Write(ref publishedCandidates, SnapshotCandidates(inner));
                innerDone = true;
            }
        }
        catch (Exception error) when (!(error is OutOfMemoryException))
        {
            Volatile.Write(ref workerError, error);
        }
        finally
        {
            workerDone = true;
        }
    }

    private void JoinWorker()
    {
        Interlocked.Exchange(ref cancelled, 1);
        var task = worker;
        if (task != null && !task.IsCompleted)
        {
            try { task.Wait(); }
            catch (AggregateException) { }
        }
        DrainFaults();
    }

    // IGoldenDecisionJob
    public bool IsDone => innerDone || (workerDone && inner.IsDone);
    public GoldenDecision Result
    {
        get
        {
            if (IsDone) DrainFaults();
            return IsDone ? Charge(inner.Result) : inner.Result;
        }
    }

    // Worker steps join the decision once, whichever path finishes it (done, StopSearch, StopValidation).
    private GoldenDecision Charge(GoldenDecision decision)
    {
        if (decision == null || ReferenceEquals(decision, charged) || decision.SearchInfo == null) return decision;
        if (charged == null) decision.SearchInfo.UnscheduledNodes += Volatile.Read(ref nodesRun);
        charged = decision;
        return decision;
    }

    // Worker planning steps of this decision (telemetry and tests).
    internal int WorkerNodes => Volatile.Read(ref nodesRun);
    public string LethalResult => workerDone ? inner.LethalResult : Volatile.Read(ref publishedLethalResult);
    public bool PlanReused => inner.PlanReused;

    public void StepNode()
    {
        if (IsDone) return;
        if (!workerStarted) EnsureStarted(NpcTurnRunner.TurnSearchMilliseconds);
        if (Waiting) return;
        JoinWorker();
        var error = Volatile.Read(ref workerError);
        if (error != null)
        {
            Volatile.Write(ref workerError, null);
            throw error;
        }
        if (!inner.IsDone)
        {
            // A main-thread step: the runner's scheduler counts it, so it is not a worker node.
            inner.StepNode();
            Volatile.Write(ref publishedCandidates, SnapshotCandidates(inner));
            Volatile.Write(ref publishedLethalResult, inner.LethalResult);
            if (inner.IsDone) innerDone = true;
        }
        DrainFaults();
    }

    // INpcThinkingCandidates (thread-safe snapshot read from main thread)
    public IReadOnlyList<BotAction> Candidates => Volatile.Read(ref publishedCandidates);

    // INpcPlanNodeCap (evaluated on main thread BEFORE worker launches to avoid racing NpcTurnRunner)
    public void CapPlanNodes(Func<int> cap)
    {
        if (cap == null) return;
        int snapshot = cap();
        (inner as INpcPlanNodeCap)?.CapPlanNodes(() => snapshot);
    }

    // INpcBackgroundSearch
    // Only the inner job's own lethal workers (the runner adds these to lethalNodes); planning nodes go to UnscheduledNodes.
    public int BackgroundNodes => (inner as INpcBackgroundSearch)?.BackgroundNodes ?? 0;
    public bool Waiting => workerStarted && !workerDone && !innerDone;
    public bool BackgroundClock => true;
    public bool BackgroundRunning => workerStarted && !workerDone;

    public void LimitBackground(double milliseconds)
    {
        if (innerDone) return;
        if (!workerStarted) { EnsureStarted(milliseconds); return; }
        double clampedMs = Math.Max(1.0, milliseconds);
        long ticks = (long)(clampedMs * Stopwatch.Frequency / 1000.0);
        Interlocked.Exchange(ref deadlineTicks, Stopwatch.GetTimestamp() + Math.Max(1L, ticks));
    }

    public void PollBackground()
    {
        DrainFaults();
        if (!workerDone) return;
        var error = Volatile.Read(ref workerError);
        if (error != null)
        {
            Volatile.Write(ref workerError, null);
            throw error;
        }
    }

    public void StopBackground() => JoinWorker();

    // INpcSearchContinuation
    public GoldenDecision StopSearch(SearchStop stop)
    {
        JoinWorker();
        var error = Volatile.Read(ref workerError);
        if (error != null)
        {
            Volatile.Write(ref workerError, null);
            throw error;
        }
        if (inner.IsDone) { innerDone = true; return Charge(inner.Result); }
        var decision = (inner as INpcSearchContinuation)?.StopSearch(stop);
        Volatile.Write(ref publishedCandidates, SnapshotCandidates(inner));
        if (decision != null || inner.IsDone) innerDone = true;
        return Charge(decision);
    }

    // INpcPassValidation
    public bool Validating => workerDone && (inner as INpcPassValidation)?.Validating == true;
    public GoldenDecision StopValidation()
    {
        JoinWorker();
        var decision = (inner as INpcPassValidation)?.StopValidation();
        if (decision != null || inner.IsDone) innerDone = true;
        return Charge(decision);
    }

    // INpcSearchDepth & INpcLethalBound
    public int Deepest => workerDone ? (inner as INpcSearchDepth)?.Deepest ?? 0 : 0;
    public bool LethalPlausible => lethalPlausible;
}
