using Microsoft.EntityFrameworkCore;
using PandaHunt.Data;

namespace PandaHunt.Services;

/// <summary>What a player has done in a task (for the admin's reset list).</summary>
public sealed record TaskPlayerState(string PlayerId, string PlayerName, string Summary, bool Finished);

/// <summary>
/// Admin tool: puts players back to the start of a task (Administrace → Úkoly → Resetovat hráče). Their progress and the
/// "done" mark are removed, the stars of the task are counted again without them, and optionally the points the task gave them
/// go too. Without removing the points, doing the task again doesn't give them twice (each phase's points are given once).
/// </summary>
public sealed class TaskResets(IDbContextFactory<AppDbContext> dbFactory, HuntTasks tasks, WebHunt webHunt, Puzzles puzzles, Scoreboard scoreboard)
{
    /// <summary>The players who have any state in the task (started, solved or marked done), by name.</summary>
    public async Task<IReadOnlyList<TaskPlayerState>> GetStatesAsync(int taskId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var adminIds = Scoreboard.AdminPlayerIds(db);

        var web = await db.WebHuntProgress.AsNoTracking()
            .Where(p => p.TaskId == taskId && !adminIds.Contains(p.PlayerId))
            .Select(p => new { p.PlayerId, Name = p.Player!.Name, p.StartedAtUtc, p.Phase1DoneAtUtc, p.Phase2DoneAtUtc, p.Phase3DoneAtUtc })
            .ToListAsync(cancellationToken);
        var puzzle = await db.PuzzleProgress.AsNoTracking()
            .Where(p => p.TaskId == taskId && !adminIds.Contains(p.PlayerId))
            .Select(p => new { p.PlayerId, Name = p.Player!.Name, p.StartedAtUtc, p.HintsUsed, p.SolvedAtUtc })
            .ToListAsync(cancellationToken);
        var marked = await db.TaskCompletions.AsNoTracking()
            .Where(c => c.TaskId == taskId && !adminIds.Contains(c.PlayerId))
            .Select(c => new { c.PlayerId, Name = c.Player!.Name })
            .ToListAsync(cancellationToken);

        var result = new Dictionary<string, TaskPlayerState>();
        foreach (var p in web)
        {
            var phases = p.Phase3DoneAtUtc is not null ? 3 : p.Phase2DoneAtUtc is not null ? 2 : p.Phase1DoneAtUtc is not null ? 1 : 0;
            var summary = p.StartedAtUtc is null ? "jen otevřel(a) pravidla"
                : p.Phase3DoneAtUtc is { } end ? $"hotovo za {WebHunt.FormatDuration(end - p.StartedAtUtc.Value)}"
                : $"běží, hotové fáze: {phases} ze {WebHunt.PhaseCount}";
            result[p.PlayerId] = new(p.PlayerId, p.Name, summary, p.Phase3DoneAtUtc is not null);
        }
        foreach (var p in puzzle)
        {
            var summary = p.StartedAtUtc is null ? "jen otevřel(a) pravidla"
                : p.SolvedAtUtc is { } end ? $"vyřešeno za {WebHunt.FormatDuration(end - p.StartedAtUtc.Value)}, nápověd: {p.HintsUsed}"
                : $"běží, nápověd: {p.HintsUsed}";
            result[p.PlayerId] = new(p.PlayerId, p.Name, summary, p.SolvedAtUtc is not null);
        }
        foreach (var c in marked.Where(c => !result.ContainsKey(c.PlayerId)))
            result[c.PlayerId] = new(c.PlayerId, c.Name, "označeno jako splněné", true);

        return result.Values.OrderBy(s => s.PlayerName, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>
    /// Resets the players in the task. <paramref name="removePoints"/>: also delete the points the task gave them
    /// (otherwise they keep them and don't get them twice when they do it again).
    /// </summary>
    public async Task ResetAsync(int taskId, IEnumerable<string> playerIds, bool removePoints, CancellationToken cancellationToken = default)
    {
        var ids = playerIds.ToHashSet();
        if (ids.Count == 0)
            return;

        await using (var db = await dbFactory.CreateDbContextAsync(cancellationToken))
        {
            await db.WebHuntProgress.Where(p => p.TaskId == taskId && ids.Contains(p.PlayerId)).ExecuteDeleteAsync(cancellationToken);
            await db.PuzzleProgress.Where(p => p.TaskId == taskId && ids.Contains(p.PlayerId)).ExecuteDeleteAsync(cancellationToken);
            await db.TaskCompletions.Where(c => c.TaskId == taskId && ids.Contains(c.PlayerId)).ExecuteDeleteAsync(cancellationToken);
            if (removePoints)
            {
                var prefix = $"task:{taskId}:";
                await db.PointEntries
                    .Where(e => ids.Contains(e.PlayerId) && e.Source != null && e.Source.StartsWith(prefix))
                    .ExecuteDeleteAsync(cancellationToken);
            }
        }

        // The ones left on the task's leaderboard move up: count the stars again (a puzzle and a web hunt rank differently).
        var type = (await tasks.GetAllAsync(cancellationToken)).FirstOrDefault(t => t.Id == taskId)?.Type;
        if (type == "hadanka")
            await puzzles.RecountStarsAsync(taskId, cancellationToken);
        else if (type == "web")
            await webHunt.RecountStarsAsync(taskId, cancellationToken);

        scoreboard.NotifyChanged(); // scores, stars, the "you got points" popups
        tasks.NotifyChanged();      // the checkmark on /lov
        webHunt.NotifyChanged();    // an open task page of a reset player starts over
        puzzles.NotifyChanged();
    }
}
