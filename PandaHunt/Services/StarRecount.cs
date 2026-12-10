using Microsoft.EntityFrameworkCore;
using PandaHunt.Data;

namespace PandaHunt.Services;

/// <summary>
/// Redoes the stars of every task from scratch: after a player is removed or becomes an admin, the ones behind them move up.
/// (A normal solve only recounts its own task, see <see cref="Puzzles.RecountStarsAsync"/> and <see cref="WebHunt.RecountStarsAsync"/>.)
/// </summary>
public sealed class StarRecount(IDbContextFactory<AppDbContext> dbFactory, Puzzles puzzles, WebHunt webHunt)
{
    public async Task RecountAllAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        // A task can have stars only if someone finished it, so the tasks with progress (or with stars to clear) are all there is.
        var puzzleTasks = await db.PuzzleProgress.Select(p => p.TaskId).Distinct().ToListAsync(cancellationToken);
        var webTasks = await db.WebHuntProgress.Select(p => p.TaskId).Distinct().ToListAsync(cancellationToken);

        foreach (var taskId in puzzleTasks)
            await puzzles.RecountStarsAsync(taskId, cancellationToken);
        foreach (var taskId in webTasks.Except(puzzleTasks))
            await webHunt.RecountStarsAsync(taskId, cancellationToken);
    }
}
