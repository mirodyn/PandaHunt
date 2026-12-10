using Microsoft.EntityFrameworkCore;
using PandaHunt.Data;
using PandaHunt.Services.Notifications;

namespace PandaHunt.Services;

/// <summary>How many stars of each colour a player holds right now.</summary>
public sealed record StarCounts(int Gold, int Silver, int Bronze)
{
    public static readonly StarCounts None = new(0, 0, 0);

    public int Count => Gold + Silver + Bronze;

    /// <summary>What the stars add to the score.</summary>
    public int Points => StarColors.All.Sum(color => this[color] * StarColors.Points(color));

    public int this[StarColor color] => color switch
    {
        StarColor.Gold => Gold,
        StarColor.Silver => Silver,
        _ => Bronze,
    };

    public static StarCounts From(IEnumerable<StarColor> colors)
    {
        var list = colors as IReadOnlyCollection<StarColor> ?? colors.ToList();
        return new(list.Count(c => c == StarColor.Gold), list.Count(c => c == StarColor.Silver), list.Count(c => c == StarColor.Bronze));
    }
}

/// <summary>A star someone holds: from which task, and since when.</summary>
public sealed record HeldStar(int TaskId, string TaskName, StarColor Color, DateTime SinceUtc);

/// <summary>A star a player lost (or that got a lower colour) and hasn't been told about in the popup yet.</summary>
public sealed record LostStar(int Id, int TaskId, string TaskName, StarColor Color, StarColor? NewColor);

/// <summary>Who holds one of a task's stars.</summary>
public sealed record StarHolder(StarColor Color, string PlayerId, string PlayerName, DateTime SinceUtc);

/// <summary>What the star colours are worth and what they're called.</summary>
public static class StarColors
{
    /// <summary>Best first.</summary>
    public static readonly IReadOnlyList<StarColor> All = [StarColor.Gold, StarColor.Silver, StarColor.Bronze];

    public static int Points(StarColor color) => color switch
    {
        StarColor.Gold => 3,
        StarColor.Silver => 2,
        _ => 1,
    };

    /// <summary>"Zlatá hvězda".</summary>
    public static string Label(StarColor color) => color switch
    {
        StarColor.Gold => "Zlatá hvězda",
        StarColor.Silver => "Stříbrná hvězda",
        _ => "Bronzová hvězda",
    };

    /// <summary>"1 zlatá hvězda", "3 stříbrné hvězdy", "0 bronzových hvězd".</summary>
    public static string Count(StarColor color, int n) => color switch
    {
        StarColor.Gold => $"{n} {CzechText.Plural(n, "zlatá hvězda", "zlaté hvězdy", "zlatých hvězd")}",
        StarColor.Silver => $"{n} {CzechText.Plural(n, "stříbrná hvězda", "stříbrné hvězdy", "stříbrných hvězd")}",
        _ => $"{n} {CzechText.Plural(n, "bronzová hvězda", "bronzové hvězdy", "bronzových hvězd")}",
    };

    /// <summary>"Zlatou hvězdu" (for "Zlatou hvězdu už nemáš").</summary>
    public static string Accusative(StarColor color) => color switch
    {
        StarColor.Gold => "Zlatou hvězdu",
        StarColor.Silver => "Stříbrnou hvězdu",
        _ => "Bronzovou hvězdu",
    };

    /// <summary>"stříbrná" (for "Zlatá hvězda je teď stříbrná").</summary>
    public static string Adjective(StarColor color) => color switch
    {
        StarColor.Gold => "zlatá",
        StarColor.Silver => "stříbrná",
        _ => "bronzová",
    };

    public static string CssClass(StarColor color) => color switch
    {
        StarColor.Gold => "ph-star-gold",
        StarColor.Silver => "ph-star-silver",
        _ => "ph-star-bronze",
    };
}

/// <summary>
/// Bonus stars of the tasks: who holds which. Each task has a gold, a silver and a bronze star (worth
/// <see cref="StarColors.Points"/>); a star counts towards its holder's score for as long as they hold it,
/// and moves when someone takes it over. Stars are awarded by the task's ranking: when a task is solved (or a player is
/// removed) the task's service hands the ranking to <see cref="AwardByRankingAsync"/>, and the top three get gold, silver and bronze.
/// </summary>
public sealed class TaskStars(IDbContextFactory<AppDbContext> dbFactory, TimeProvider time, Scoreboard scoreboard, Notifier notifier)
{
    // One change at a time, so two players finishing a task together can't hand out the same star twice.
    private readonly SemaphoreSlim gate = new(1, 1);

    /// <summary>The stars a player holds, in task order (best colour first within a task).</summary>
    public async Task<IReadOnlyList<HeldStar>> GetHeldAsync(string playerId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var stars = await db.TaskStars
            .AsNoTracking()
            .Where(s => s.PlayerId == playerId)
            .Select(s => new { s.TaskId, s.Task!.Name, s.Task.OpensAt, s.Color, s.SinceUtc })
            .ToListAsync(cancellationToken);

        // Same order as the tasks on /lov (sorted here: SQLite can't order by DateTimeOffset).
        return stars
            .OrderBy(s => s.OpensAt is null)
            .ThenBy(s => s.OpensAt)
            .ThenBy(s => s.TaskId)
            .ThenByDescending(s => StarColors.Points(s.Color))
            .Select(s => new HeldStar(s.TaskId, s.Name, s.Color, s.SinceUtc))
            .ToList();
    }

    /// <summary>Who holds the task's stars (colours nobody holds yet are missing).</summary>
    public async Task<IReadOnlyList<StarHolder>> GetHoldersAsync(int taskId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var holders = await db.TaskStars
            .AsNoTracking()
            .Where(s => s.TaskId == taskId)
            .Select(s => new StarHolder(s.Color, s.PlayerId, s.Player!.Name, s.SinceUtc))
            .ToListAsync(cancellationToken);
        return holders.OrderByDescending(h => StarColors.Points(h.Color)).ToList();
    }

    /// <summary>The stars the player has not been told about yet (for the "you got points" popup).</summary>
    public async Task<IReadOnlyList<HeldStar>> GetUnannouncedAsync(string playerId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var stars = await db.TaskStars
            .AsNoTracking()
            .Where(s => s.PlayerId == playerId && !s.Announced)
            .Select(s => new { s.TaskId, s.Task!.Name, s.Color, s.SinceUtc })
            .ToListAsync(cancellationToken);
        return stars.OrderBy(s => s.SinceUtc).Select(s => new HeldStar(s.TaskId, s.Name, s.Color, s.SinceUtc)).ToList();
    }

    /// <summary>The player closed the popup. (Only stars they still hold are marked: a star that moved away meanwhile stays as it is.)</summary>
    public async Task MarkAnnouncedAsync(string playerId, IEnumerable<HeldStar> stars, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        foreach (var star in stars)
        {
            await db.TaskStars
                .Where(s => s.TaskId == star.TaskId && s.Color == star.Color && s.PlayerId == playerId)
                .ExecuteUpdateAsync(set => set.SetProperty(s => s.Announced, true), cancellationToken);
        }
    }

    /// <summary>The stars the player lost and hasn't seen the popup about yet, oldest first.</summary>
    public async Task<IReadOnlyList<LostStar>> GetUnseenLossesAsync(string playerId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.StarLosses
            .AsNoTracking()
            .Where(l => l.PlayerId == playerId && !l.Seen)
            .OrderBy(l => l.Id)
            .Select(l => new LostStar(l.Id, l.TaskId, l.Task!.Name, l.Color, l.NewColor))
            .ToListAsync(cancellationToken);
    }

    public async Task MarkLossesSeenAsync(string playerId, IEnumerable<int> lossIds, CancellationToken cancellationToken = default)
    {
        var ids = lossIds.ToList();
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await db.StarLosses
            .Where(l => l.PlayerId == playerId && ids.Contains(l.Id))
            .ExecuteUpdateAsync(set => set.SetProperty(l => l.Seen, true), cancellationToken);
    }

    /// <summary>
    /// Gives the task's gold, silver and bronze star to the first three of the ranking (best first); with fewer players the
    /// other colours go to nobody. <paramref name="rank"/> runs inside the lock, so two solves at once can't apply a stale
    /// ranking over a newer one. A star that moves gets a new "since" date and is announced to its new holder; the others stay.
    /// Players who lose their last star of the task get a notification. Admins and unknown players are skipped.
    /// </summary>
    public async Task AwardByRankingAsync(
        int taskId, Func<CancellationToken, Task<IReadOnlyList<string>>> rank, CancellationToken cancellationToken = default)
    {
        var changed = false;
        var setbacks = new List<(string PlayerId, StarColor Old, StarColor? New)>();
        var taskName = "";
        await gate.WaitAsync(cancellationToken);
        try
        {
            var ranking = await rank(cancellationToken);
            await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
            var task = await db.HuntTasks.AsNoTracking().FirstOrDefaultAsync(t => t.Id == taskId, cancellationToken);
            if (task is null)
                return;
            taskName = task.Name;

            var adminIds = Scoreboard.AdminPlayerIds(db);
            var valid = await db.Players
                .Where(p => ranking.Contains(p.Id) && !adminIds.Contains(p.Id))
                .Select(p => p.Id)
                .ToListAsync(cancellationToken);
            var winners = ranking.Where(valid.Contains).Distinct().Take(StarColors.All.Count).ToList();

            var current = await db.TaskStars.Where(s => s.TaskId == taskId).ToListAsync(cancellationToken);
            var oldColors = current.ToDictionary(s => s.PlayerId, s => s.Color); // before the loop below changes the rows
            var before = oldColors.ToDictionary(o => o.Key, o => StarColors.Points(o.Value));
            var now = time.GetUtcNow().UtcDateTime;
            for (var i = 0; i < StarColors.All.Count; i++)
            {
                var color = StarColors.All[i];
                var star = current.FirstOrDefault(s => s.Color == color);
                var holder = i < winners.Count ? winners[i] : null;
                if (star?.PlayerId == holder)
                    continue;

                changed = true;
                if (holder is null)
                {
                    db.TaskStars.Remove(star!);
                    continue;
                }

                // Moving down from a better star of the same task isn't news (the popup is for what they gained).
                var announced = before.TryGetValue(holder, out var had) && had >= StarColors.Points(color);
                if (star is null)
                {
                    db.TaskStars.Add(new TaskStar { TaskId = taskId, Color = color, PlayerId = holder, SinceUtc = now, Announced = announced });
                }
                else
                {
                    star.PlayerId = holder;
                    star.SinceUtc = now;
                    star.Announced = announced;
                }
            }

            // Whoever lost a star of the task, or has a lower colour now, is told on their next visit (popup) and gets a notification.
            foreach (var (playerId, oldColor) in oldColors)
            {
                var index = winners.IndexOf(playerId);
                StarColor? newColor = index >= 0 ? StarColors.All[index] : null;
                if (newColor is null || StarColors.Points(newColor.Value) < StarColors.Points(oldColor))
                    setbacks.Add((playerId, oldColor, newColor));
            }

            // Anything they weren't told yet is out of date now: whoever holds a star again, or has a new setback, starts afresh.
            var affected = winners.Concat(setbacks.Select(b => b.PlayerId)).ToList();
            db.StarLosses.RemoveRange(await db.StarLosses.Where(l => l.TaskId == taskId && !l.Seen && affected.Contains(l.PlayerId)).ToListAsync(cancellationToken));
            foreach (var (playerId, oldColor, newColor) in setbacks)
                db.StarLosses.Add(new StarLoss { PlayerId = playerId, TaskId = taskId, Color = oldColor, NewColor = newColor, CreatedAtUtc = now });
            await db.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            gate.Release();
        }

        if (changed)
            scoreboard.NotifyChanged(); // scores, leaderboards and the "you got a star" popup

        // The notification (the popup on the next visit is already saved above).
        foreach (var (playerId, oldColor, newColor) in setbacks)
        {
            var message = newColor is { } to
                ? new NotificationMessage(
                    "Hvězda se změnila",
                    $"{StarColors.Label(oldColor)} z úkolu „{taskName}“ je teď {StarColors.Adjective(to)}.",
                    "/lov", $"star-lost:{taskId}")
                : new NotificationMessage(
                    "Přišel jsi o hvězdu",
                    $"{StarColors.Accusative(oldColor)} z úkolu „{taskName}“ už nemáš.",
                    "/lov", $"star-lost:{taskId}");
            notifier.NotifyPlayersInBackground([playerId], message);
        }
    }
}
