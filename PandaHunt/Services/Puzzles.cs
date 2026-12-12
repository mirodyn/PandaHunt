using Microsoft.EntityFrameworkCore;
using PandaHunt.Data;

namespace PandaHunt.Services;

/// <summary>Where a player stands in one puzzle.</summary>
public sealed record PuzzleState(DateTime? StartedAtUtc, int HintsUsed, int WrongAnswers, DateTime? SolvedAtUtc, DateTime? RulesSeenAtUtc = null)
{
    public static readonly PuzzleState None = new(null, 0, 0, null);

    public bool Started => StartedAtUtc is not null;

    public bool Solved => SolvedAtUtc is not null;

    /// <summary>Start to the right answer; null until solved.</summary>
    public TimeSpan? Duration => StartedAtUtc is { } start && SolvedAtUtc is { } end ? end - start : null;
}

/// <summary>A solved run, for the puzzle's own leaderboard (in the order of the rules: hints, attempts, time).</summary>
public sealed record PuzzleResult(int Rank, string PlayerId, string PlayerName, int HintsUsed, int Attempts, TimeSpan Duration);

/// <summary>
/// The "puzzle" (hádanka) task type: one answer, three hints that open in order and each cost points from the 10 the task is worth.
/// The clock starts when the player presses Start (until then the puzzle stays hidden, its files too). Stars go to the three who solved it best: fewest hints,
/// then fewest attempts, then shortest time (<see cref="RecountStarsAsync"/>, right after each solve).
/// The answer is checked by the page's function, on the server. Points are given once, when the puzzle is solved.
/// </summary>
public sealed class Puzzles(IDbContextFactory<AppDbContext> dbFactory, TimeProvider time, Scoreboard scoreboard, HuntTasks tasks, TaskStars stars)
{
    public const int HintCount = 3;

    /// <summary>What a puzzle is worth before hints are taken off.</summary>
    public const int FullPoints = 10;

    // Same guard as the web hunt: a few wrong answers, then a wait.
    private const int MaxWrongInWindow = 5;
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan Penalty = TimeSpan.FromSeconds(30);

    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Dictionary<string, (int Count, DateTimeOffset WindowStart, DateTimeOffset BlockedUntil)> throttle = [];

    /// <summary>Raised after someone solves a puzzle (a solved player's leaderboard reloads).</summary>
    public event Action? Changed;

    /// <summary>Tells open pages to reload (after an admin reset someone's progress).</summary>
    public void NotifyChanged() => Changed?.Invoke();

    public sealed record SubmitResult(AnswerOutcome Outcome, PuzzleState State, TimeSpan RetryAfter = default);

    /// <summary>What the player gets for solving with this many hints taken: the full points minus the prices of the hints used.</summary>
    public static int PointsFor(int hintsUsed, IReadOnlyList<int> hintPrices) =>
        Math.Max(0, FullPoints - hintPrices.Take(Math.Clamp(hintsUsed, 0, HintCount)).Sum());

    public async Task<PuzzleState> GetStateAsync(int taskId, string playerId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var row = await db.PuzzleProgress.AsNoTracking().FirstOrDefaultAsync(p => p.TaskId == taskId && p.PlayerId == playerId, cancellationToken);
        return row is null ? PuzzleState.None : ToState(row);
    }

    /// <summary>The player closed the rules popup for the first time: from now on it only opens from the "Pravidla" button.</summary>
    public async Task<PuzzleState> MarkRulesSeenAsync(int taskId, string playerId, CancellationToken cancellationToken = default)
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

    /// <summary>The Start button: stores the server time (the clock for the stars runs from here). Pressing it again changes nothing.</summary>
    public async Task<PuzzleState> StartAsync(int taskId, string playerId, CancellationToken cancellationToken = default)
    {
        if (await tasks.IsLockedAsync(taskId, cancellationToken))
            return await GetStateAsync(taskId, playerId, cancellationToken); // locked for maintenance: nothing starts

        await gate.WaitAsync(cancellationToken);
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
            var row = await GetOrCreateAsync(db, taskId, playerId, cancellationToken);
            if (row.StartedAtUtc is null)
            {
                row.StartedAtUtc = time.GetUtcNow().UtcDateTime;
                await db.SaveChangesAsync(cancellationToken);
            }

            return ToState(row);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Buys the next hint. Only the next one in order can be bought (asking for another number changes nothing).</summary>
    public async Task<PuzzleState> RevealHintAsync(int taskId, string playerId, int hint, CancellationToken cancellationToken = default)
    {
        if (await tasks.IsLockedAsync(taskId, cancellationToken))
            return await GetStateAsync(taskId, playerId, cancellationToken); // locked for maintenance: no hints are bought

        await gate.WaitAsync(cancellationToken);
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
            var row = await db.PuzzleProgress.FirstOrDefaultAsync(p => p.TaskId == taskId && p.PlayerId == playerId, cancellationToken);
            if (row is null)
                return PuzzleState.None;
            if (row.StartedAtUtc is null)
                return ToState(row);

            if (row.SolvedAtUtc is null && hint == row.HintsUsed + 1 && hint <= HintCount)
            {
                row.HintsUsed = hint;
                await db.SaveChangesAsync(cancellationToken);
            }

            return ToState(row);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Checks the answer with <paramref name="check"/> and, when it is right, stores the time, gives the points
    /// (full points minus the hints used) and marks the task as done.
    /// </summary>
    public async Task<SubmitResult> SubmitAsync(
        HuntTaskView task, string playerId, string answer, Func<string, bool> check, IReadOnlyList<int> hintPrices, CancellationToken cancellationToken = default)
    {
        if (await tasks.IsLockedAsync(task.Id, cancellationToken))
            return new(AnswerOutcome.NotAllowed, await GetStateAsync(task.Id, playerId, cancellationToken)); // locked for maintenance

        SubmitResult result;
        int hintsUsed;
        await gate.WaitAsync(cancellationToken);
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
            var row = await db.PuzzleProgress.FirstOrDefaultAsync(p => p.TaskId == task.Id && p.PlayerId == playerId, cancellationToken);
            if (row is null)
                return new(AnswerOutcome.NotAllowed, PuzzleState.None);
            if (row.StartedAtUtc is null)
                return new(AnswerOutcome.NotAllowed, ToState(row));
            if (row.SolvedAtUtc is not null)
                return new(AnswerOutcome.Correct, ToState(row)); // already solved (another tab)

            var now = time.GetUtcNow();
            if (throttle.TryGetValue(playerId, out var t) && t.BlockedUntil > now)
                return new(AnswerOutcome.TooMany, ToState(row), t.BlockedUntil - now);

            if (!check(answer))
            {
                row.WrongAnswers++;
                await db.SaveChangesAsync(cancellationToken);
                var blocked = RegisterWrong(playerId, now);
                return new(blocked ? AnswerOutcome.TooMany : AnswerOutcome.Wrong, ToState(row), blocked ? Penalty : default);
            }

            row.SolvedAtUtc = now.UtcDateTime;
            await db.SaveChangesAsync(cancellationToken);
            throttle.Remove(playerId);
            hintsUsed = row.HintsUsed;
            result = new(AnswerOutcome.Correct, ToState(row));
        }
        finally
        {
            gate.Release();
        }

        // Outside the gate: these raise events that other pages react to.
        var points = PointsFor(hintsUsed, hintPrices);
        if (points > 0)
            await scoreboard.AwardOnceAsync(playerId, points, $"{task.Name} – vyřešeno", $"task:{task.Id}:solved", cancellationToken);
        await tasks.MarkCompletedAsync(task.Id, playerId, cancellationToken);
        await RecountStarsAsync(task.Id, cancellationToken); // before Changed, so the results screen already shows the star
        Changed?.Invoke();
        return result;
    }

    /// <summary>The solved runs of a puzzle in the order of the rules (admins aren't players and are left out).</summary>
    public async Task<IReadOnlyList<PuzzleResult>> GetLeaderboardAsync(int taskId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var adminIds = Scoreboard.AdminPlayerIds(db);
        var rows = await db.PuzzleProgress
            .AsNoTracking()
            .Where(p => p.TaskId == taskId && p.SolvedAtUtc != null && p.StartedAtUtc != null && !adminIds.Contains(p.PlayerId))
            .Select(p => new { p.PlayerId, p.Player!.Name, p.HintsUsed, p.WrongAnswers, Start = p.StartedAtUtc!.Value, End = p.SolvedAtUtc!.Value })
            .ToListAsync(cancellationToken);

        return rows
            .Select(r => new { r.PlayerId, r.Name, r.HintsUsed, Attempts = r.WrongAnswers + 1, r.End, Duration = r.End - r.Start })
            .OrderBy(r => r.HintsUsed)
            .ThenBy(r => r.Attempts)
            .ThenBy(r => r.Duration)
            .Select((r, i) => new PuzzleResult(i + 1, r.PlayerId, r.Name, r.HintsUsed, r.Attempts, r.Duration))
            .ToList();
    }

    /// <summary>Hands the task's stars to the best three of the leaderboard (only players who solved it are in it).</summary>
    public Task RecountStarsAsync(int taskId, CancellationToken cancellationToken = default) =>
        stars.AwardByRankingAsync(taskId, async ct => (await GetLeaderboardAsync(taskId, ct)).Select(r => r.PlayerId).ToList(), cancellationToken);

    private static PuzzleState ToState(PuzzleProgress row) =>
        new(row.StartedAtUtc, row.HintsUsed, row.WrongAnswers, row.SolvedAtUtc, row.RulesSeenAtUtc);

    private static async Task<PuzzleProgress> GetOrCreateAsync(AppDbContext db, int taskId, string playerId, CancellationToken cancellationToken)
    {
        var row = await db.PuzzleProgress.FirstOrDefaultAsync(p => p.TaskId == taskId && p.PlayerId == playerId, cancellationToken);
        if (row is null)
        {
            row = new PuzzleProgress { TaskId = taskId, PlayerId = playerId };
            db.PuzzleProgress.Add(row);
        }

        return row;
    }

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
