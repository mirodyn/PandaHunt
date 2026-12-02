using System.Diagnostics;
using Microsoft.AspNetCore.Components.Server.Circuits;

namespace PandaHunt.Services;

/// <summary>A snapshot of how the process is doing (memory, garbage collections, threads, open circuits).</summary>
public sealed record RuntimeSnapshot(
    DateTimeOffset At, TimeSpan Uptime, double WorkingSetMb, double HeapMb, double CommittedMb, double LimitMb,
    int Gen0, int Gen1, int Gen2, double PauseMs, double CpuSeconds, int Threads, long PoolQueue, int Circuits, int PeakCircuits);

/// <summary>
/// For finding out why the app slows down on the small Fly machine: counts the open Blazor circuits and keeps
/// a short history of memory/GC figures (also written to the log every few minutes, so <c>fly logs</c> shows the
/// trend even when nobody has the admin page open). Shown on Administrace → Provoz.
/// </summary>
public sealed class RuntimeDiagnostics(TimeProvider time, ILogger<RuntimeDiagnostics> logger) : CircuitHandler, IHostedService, IDisposable
{
    private static readonly TimeSpan LogInterval = TimeSpan.FromMinutes(5);
    private const int HistorySize = 288; // 24 h at one point per 5 min

    private readonly Queue<RuntimeSnapshot> history = new();
    private readonly object gate = new();
    private int circuits;
    private int peakCircuits;
    private Timer? timer;

    public int Circuits => Volatile.Read(ref circuits);

    public override Task OnCircuitOpenedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        var now = Interlocked.Increment(ref circuits);
        int peak;
        while (now > (peak = Volatile.Read(ref peakCircuits)) && Interlocked.CompareExchange(ref peakCircuits, now, peak) != peak) { }
        return Task.CompletedTask;
    }

    public override Task OnCircuitClosedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        Interlocked.Decrement(ref circuits);
        return Task.CompletedTask;
    }

    public RuntimeSnapshot Now()
    {
        var process = Process.GetCurrentProcess();
        var gc = GC.GetGCMemoryInfo();
        return new RuntimeSnapshot(
            time.GetUtcNow(),
            time.GetUtcNow() - process.StartTime.ToUniversalTime(),
            process.WorkingSet64 / 1048576.0,
            GC.GetTotalMemory(false) / 1048576.0,
            gc.TotalCommittedBytes / 1048576.0,
            gc.TotalAvailableMemoryBytes / 1048576.0,
            GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2),
            GC.GetTotalPauseDuration().TotalMilliseconds,
            process.TotalProcessorTime.TotalSeconds,
            ThreadPool.ThreadCount,
            ThreadPool.PendingWorkItemCount,
            Circuits, Volatile.Read(ref peakCircuits));
    }

    public IReadOnlyList<RuntimeSnapshot> History()
    {
        lock (gate)
            return history.ToList();
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        timer = new Timer(_ => Record(), null, TimeSpan.Zero, LogInterval);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        timer?.Change(Timeout.Infinite, 0);
        return Task.CompletedTask;
    }

    private void Record()
    {
        try
        {
            var s = Now();
            lock (gate)
            {
                history.Enqueue(s);
                while (history.Count > HistorySize)
                    history.Dequeue();
            }

            logger.LogInformation(
                "Runtime: working set {WorkingSet:F0} MB, heap {Heap:F0} MB, committed {Committed:F0} MB of {Limit:F0} MB, "
                + "GC {Gen0}/{Gen1}/{Gen2} (pause {Pause:F0} ms), CPU {Cpu:F0} s, threads {Threads}, queued work {Queue}, circuits {Circuits} (peak {Peak})",
                s.WorkingSetMb, s.HeapMb, s.CommittedMb, s.LimitMb, s.Gen0, s.Gen1, s.Gen2, s.PauseMs, s.CpuSeconds, s.Threads, s.PoolQueue, s.Circuits, s.PeakCircuits);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Recording runtime diagnostics failed");
        }
    }

    public void Dispose() => timer?.Dispose();
}
