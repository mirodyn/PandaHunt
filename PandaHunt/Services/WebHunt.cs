using Microsoft.EntityFrameworkCore;
using PandaHunt.Data;

namespace PandaHunt.Services;

/// <summary>Where a player stands in one web hunt task.</summary>
public sealed record WebHuntState(
    DateTime? RulesSeenAtUtc, DateTime? StartedAtUtc, int PhasesDone, DateTime? FinishedAtUtc, int WrongAnswers)
{
    public static readonly WebHuntState None = new(null, null, 0, null, 0);

    public bool Started => StartedAtUtc is not null;

    public bool Finished => PhasesDone >= WebHunt.PhaseCount;

    /// <summary>Start to finish; null until the last phase is done.</summary>
    public TimeSpan? Duration => StartedAtUtc is { } start && FinishedAtUtc is { } end ? end - start : null;

    /// <summary>The phase the player works on now (1..3), or null before Start and after the last phase.</summary>
    public int? CurrentPhase => Started && !Finished ? PhasesDone + 1 : null;
}

/// <summary>A finished run, for the task's own leaderboard.</summary>
public sealed record WebHuntResult(int Rank, string PlayerId, string PlayerName, TimeSpan Duration);

public enum AnswerOutcome
{
    Correct,
    Wrong,

    /// <summary>Too many wrong answers in a short time; try again in <see cref="WebHunt.SubmitResult.RetryAfter"/>.</summary>
    TooMany,

    /// <summary>The phase isn't open for this player (not started, or an earlier phase isn't done).</summary>
    NotAllowed,
}

/// <summary>
/// The "web hunt" task type: three phases, each worth <see cref="PhasePoints"/>; the next phase opens when the previous
/// one is solved. Pressing Start stores the server time, and stars go to the shortest time from there to the end of the
/// last phase (<see cref="RecountStarsAsync"/>, right after a finish).
/// Answers are checked by the caller's function, on the server; this class keeps the progress, gives the points
/// (once per phase, even if two tabs answer together) and marks the task as done on the last phase.
/// </summary>
public sealed class WebHunt(IDbContextFactory<AppDbContext> dbFactory, TimeProvider time, Scoreboard scoreboard, HuntTasks tasks, TaskStars stars)
{
    public const int PhaseCount = 3;

    /// <summary>What phases 1, 2 and 3 are worth (together the 10 points of a task).</summary>
    public static readonly IReadOnlyList<int> PhasePoints = [2, 3, 5];

    // Wrong answers a player may give in a window before they have to wait (short answers can otherwise be guessed).
    private const int MaxWrongInWindow = 5;
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan Penalty = TimeSpan.FromSeconds(30);

    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Dictionary<string, (int Count, DateTimeOffset WindowStart, DateTimeOffset BlockedUntil)> throttle = [];

    /// <summary>Raised after someone starts or finishes a phase (the leaderboard of a finished player reloads).</summary>
    public event Action? Changed;

    public sealed record SubmitResult(AnswerOutcome Outcome, WebHuntState State, TimeSpan RetryAfter = default);

    public async Task<WebHuntState> GetStateAsync(int taskId, string playerId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var row = await db.WebHuntProgress.AsNoTracking().FirstOrDefaultAsync(p => p.TaskId == taskId && p.PlayerId == playerId, cancellationToken);
        return row is null ? WebHuntState.None : ToState(row);
    }

    public async Task<WebHuntState> MarkRulesSeenAsync(int taskId, string playerId, CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
            var row = await GetOrCreateAsync(db, taskId, playerId, cancellationToken);
            if (row.RulesSeenAtUtc is null)
            {
                row.RulesSeenAtUtc = time.GetUtcNow().UtcDateTime;
                await db.SaveChangesAsync(cancellationToken);
            }

            return ToState(row);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Stores the server time as the start of the run. Pressing it again (second tab, reload) changes nothing.</summary>
    public async Task<WebHuntState> StartAsync(int taskId, string playerId, CancellationToken cancellationToken = default)
    {
        if (await tasks.IsLockedAsync(taskId, cancellationToken))
            return await GetStateAsync(taskId, playerId, cancellationToken); // locked for maintenance: nothing starts

        WebHuntState state;
        var started = false;
        await gate.WaitAsync(cancellationToken);
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
            var row = await GetOrCreateAsync(db, taskId, playerId, cancellationToken);
            if (row.StartedAtUtc is null)
            {
                row.StartedAtUtc = time.GetUtcNow().UtcDateTime;
                await db.SaveChangesAsync(cancellationToken);
                started = true;
            }

            state = ToState(row);
        }
        finally
        {
            gate.Release();
        }

        if (started)
            Changed?.Invoke();
        return state;
    }

    /// <summary>
    /// Checks the answer to <paramref name="phase"/> with <paramref name="check"/> and, when it's right, finishes the
    /// phase: stores the time, gives its points and, after the last one, marks the task as done.
    /// </summary>
    public async Task<SubmitResult> SubmitAsync(
        HuntTaskView task, string playerId, int phase, string answer, Func<int, string, bool> check, CancellationToken cancellationToken = default)
    {
        if (phase is < 1 or > PhaseCount)
            return new(AnswerOutcome.NotAllowed, WebHuntState.None);
        if (await tasks.IsLockedAsync(task.Id, cancellationToken))
            return new(AnswerOutcome.NotAllowed, await GetStateAsync(task.Id, playerId, cancellationToken)); // locked for maintenance

        SubmitResult result;
        await gate.WaitAsync(cancellationToken);
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
            var row = await db.WebHuntProgress.FirstOrDefaultAsync(p => p.TaskId == task.Id && p.PlayerId == playerId, cancellationToken);
            if (row?.StartedAtUtc is null)
                return new(AnswerOutcome.NotAllowed, row is null ? WebHuntState.None : ToState(row));

            var done = PhasesDone(row);
            if (phase <= done)
                return new(AnswerOutcome.Correct, ToState(row)); // already solved (another tab)
            if (phase != done + 1)
                return new(AnswerOutcome.NotAllowed, ToState(row));

            var now = time.GetUtcNow();
            if (BlockedFor(playerId, now) is { } wait)
                return new(AnswerOutcome.TooMany, ToState(row), wait);

            if (!check(phase, answer))
            {
                row.WrongAnswers++;
                await db.SaveChangesAsync(cancellationToken);
                var blocked = RegisterWrong(playerId, now);
                return new(blocked ? AnswerOutcome.TooMany : AnswerOutcome.Wrong, ToState(row), blocked ? Penalty : default);
            }

            var doneAt = now.UtcDateTime;
            switch (phase)
            {
                case 1: row.Phase1DoneAtUtc = doneAt; break;
                case 2: row.Phase2DoneAtUtc = doneAt; break;
                default: row.Phase3DoneAtUtc = doneAt; break;
            }

            await db.SaveChangesAsync(cancellationToken);
            throttle.Remove(playerId);
            result = new(AnswerOutcome.Correct, ToState(row));
        }
        finally
        {
            gate.Release();
        }

        // Outside the gate: these raise events that other pages react to.
        await scoreboard.AwardOnceAsync(playerId, PhasePoints[phase - 1], $"{task.Name} – {phase}. fáze", $"task:{task.Id}:phase:{phase}", cancellationToken);
        if (phase == PhaseCount)
        {
            await tasks.MarkCompletedAsync(task.Id, playerId, cancellationToken);
            await RecountStarsAsync(task.Id, cancellationToken); // before Changed, so the results screen already shows the star
        }
        Changed?.Invoke();
        return result;
    }

    /// <summary>Tells open pages to reload (after an admin reset someone's progress).</summary>
    public void NotifyChanged() => Changed?.Invoke();

    /// <summary>The finished runs of a task, fastest first (admins aren't players and are left out).</summary>
    public async Task<IReadOnlyList<WebHuntResult>> GetLeaderboardAsync(int taskId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var adminIds = Scoreboard.AdminPlayerIds(db);
        var rows = await db.WebHuntProgress
            .AsNoTracking()
            .Where(p => p.TaskId == taskId && p.StartedAtUtc != null && p.Phase3DoneAtUtc != null && !adminIds.Contains(p.PlayerId))
            .Select(p => new { p.PlayerId, p.Player!.Name, Start = p.StartedAtUtc!.Value, End = p.Phase3DoneAtUtc!.Value })
            .ToListAsync(cancellationToken);

        return rows
            .Select(r => new { r.PlayerId, r.Name, r.End, Duration = r.End - r.Start })
            .OrderBy(r => r.Duration)
            .ThenBy(r => r.End)
            .Select((r, i) => new WebHuntResult(i + 1, r.PlayerId, r.Name, r.Duration))
            .ToList();
    }

    /// <summary>Hands the task's stars to the three fastest finished runs.</summary>
    public Task RecountStarsAsync(int taskId, CancellationToken cancellationToken = default) =>
        stars.AwardByRankingAsync(taskId, async ct => (await GetLeaderboardAsync(taskId, ct)).Select(r => r.PlayerId).ToList(), cancellationToken);

    /// <summary>"4:07" or "1:02:33".</summary>
    public static string FormatDuration(TimeSpan duration)
    {
        var total = (long)Math.Round(duration.TotalSeconds);
        return total >= 3600
            ? $"{total / 3600}:{total % 3600 / 60:00}:{total % 60:00}"
            : $"{total / 60}:{total % 60:00}";
    }

    /// <summary>
    /// The running clock of a task, deliberately vague so nobody feels they have to race: "Méně než hodina", "Méně než den",
    /// then whole days ("Asi 3 dny"). Has to match <c>roughElapsed</c> in wwwroot/js/web-hunt.js, which keeps it ticking.
    /// The exact time is only shown once the task is finished.
    /// </summary>
    public static string FormatRoughElapsed(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.FromHours(1))
            return "Méně než hodina";
        if (elapsed < TimeSpan.FromDays(1))
            return "Méně než den";

        var days = (int)elapsed.TotalDays;
        return $"Asi {days} {CzechText.Plural(days, "den", "dny", "dní")}";
    }

    private static async Task<WebHuntProgress> GetOrCreateAsync(AppDbContext db, int taskId, string playerId, CancellationToken cancellationToken)
    {
        var row = await db.WebHuntProgress.FirstOrDefaultAsync(p => p.TaskId == taskId && p.PlayerId == playerId, cancellationToken);
        if (row is null)
        {
            row = new WebHuntProgress { TaskId = taskId, PlayerId = playerId };
            db.WebHuntProgress.Add(row);
        }

        return row;
    }

    private static int PhasesDone(WebHuntProgress row) =>
        row.Phase3DoneAtUtc is not null ? 3 : row.Phase2DoneAtUtc is not null ? 2 : row.Phase1DoneAtUtc is not null ? 1 : 0;

    private static WebHuntState ToState(WebHuntProgress row) =>
        new(row.RulesSeenAtUtc, row.StartedAtUtc, PhasesDone(row), row.Phase3DoneAtUtc, row.WrongAnswers);

    private TimeSpan? BlockedFor(string playerId, DateTimeOffset now) =>
        throttle.TryGetValue(playerId, out var t) && t.BlockedUntil > now ? t.BlockedUntil - now : null;

    /// <summary>Counts a wrong answer; true when the player has now used up their tries and has to wait.</summary>
    private bool RegisterWrong(string playerId, DateTimeOffset now)
    {
        throttle.TryGetValue(playerId, out var t);
        var count = now - t.WindowStart > Window ? 1 : t.Count + 1;
        var windowStart = now - t.WindowStart > Window ? now : t.WindowStart;
        if (count >= MaxWrongInWindow)
        {
            throttle[playerId] = (0, now, now + Penalty);
            return true;
        }

        throttle[playerId] = (count, windowStart, default);
        return false;
    }
}
