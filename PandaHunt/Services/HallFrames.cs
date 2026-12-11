using Microsoft.EntityFrameworkCore;
using PandaHunt.Data;

namespace PandaHunt.Services;

public enum HallFlipOutcome
{
    /// <summary>The hidden point was found just now.</summary>
    Point,

    PointAlready,

    /// <summary>A badge was found just now.</summary>
    Badge,

    BadgeAlready,

    /// <summary>The badge picture, but no window is open right now.</summary>
    ComeLater,

    /// <summary>The picture with nothing behind it.</summary>
    Cobweb,

    /// <summary>The hunt isn't running, so nothing can be found.</summary>
    HuntNotOpen,
}

/// <summary>What is on the back of a picture. <paramref name="Preview"/>: an admin looked, nothing was given.</summary>
public sealed record HallFlipResult(HallFlipOutcome Outcome, BadgeKind? Badge = null, int Points = 0, bool Preview = false);

/// <summary>A badge window with how many players got the badge during it (for the admin page).</summary>
public sealed record BadgeWindowView(int Id, DateTime StartsAtUtc, DateTime EndsAtUtc, BadgeKind Kind, int Found);

/// <summary>
/// The pictures in the Hall of Fame can be flipped. What is behind them is fixed:
///   - <see cref="PointFrame"/>: one point, once per player,
///   - <see cref="BadgeFrame"/>: a badge, but only while a one-hour window is open (see below),
///   - <see cref="CobwebFrame"/>: a cobweb.
/// Windows: for every day, the first time anyone flips a picture that day, <see cref="WindowsPerDay"/> random one-hour
/// windows between <see cref="FirstHour"/> and <see cref="LastHour"/> (local time, at least an hour apart) are drawn and
/// stored in BadgeWindows, each for a different badge of <see cref="Badges.Collectable"/>. Flipping the badge picture
/// inside a window gives that window's badge (once per player); outside of every window it says to come back later.
/// </summary>
public sealed class HallFrames(
    IDbContextFactory<AppDbContext> dbFactory, TimeProvider time, GameSchedule schedule, Scoreboard scoreboard, Badges badges)
{
    public const int CobwebFrame = 0;
    public const int BadgeFrame = 1;
    public const int PointFrame = 2;
    public const int FrameCount = 3;

    public const int WindowsPerDay = 3;
    public const int WindowMinutes = 60;
    public const int FirstHour = 8;
    public const int LastHour = 23;

    public const string PointComment = "Skrytý bod v Síni slávy";
    public const string PointSource = "sin-slavy-bod";

    private readonly SemaphoreSlim gate = new(1, 1);

    /// <summary>
    /// A player flips a picture. <paramref name="playerId"/> (the point goes to the team's player) and <paramref name="userId"/>
    /// (the badge goes to the login); both null = an admin looking (nothing is given).
    /// </summary>
    public async Task<HallFlipResult> FlipAsync(int frame, string? playerId, string? userId, CancellationToken cancellationToken = default)
    {
        var preview = playerId is null || userId is null;
        switch (frame)
        {
            case CobwebFrame:
                return new HallFlipResult(HallFlipOutcome.Cobweb, Preview: preview);

            case PointFrame:
            {
                if (!preview && !schedule.IsHuntOpen)
                    return new HallFlipResult(HallFlipOutcome.HuntNotOpen);
                if (preview)
                    return new HallFlipResult(HallFlipOutcome.Point, Points: 1, Preview: true);

                var given = await scoreboard.AwardOnceAsync(playerId!, 1, PointComment, PointSource, cancellationToken);
                return new HallFlipResult(given ? HallFlipOutcome.Point : HallFlipOutcome.PointAlready, Points: 1);
            }

            case BadgeFrame:
            {
                if (!preview && !schedule.IsHuntOpen)
                    return new HallFlipResult(HallFlipOutcome.HuntNotOpen);

                var window = await GetOpenWindowAsync(cancellationToken);
                if (window is null)
                    return new HallFlipResult(HallFlipOutcome.ComeLater, Preview: preview);
                if (preview)
                    return new HallFlipResult(HallFlipOutcome.Badge, window.Kind, Preview: true);

                var given = await badges.GrantCollectableAsync(userId!, window.Kind, cancellationToken);
                return new HallFlipResult(given ? HallFlipOutcome.Badge : HallFlipOutcome.BadgeAlready, window.Kind);
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(frame));
        }
    }

    /// <summary>The window that is open right now, or null.</summary>
    public async Task<BadgeWindow?> GetOpenWindowAsync(CancellationToken cancellationToken = default)
    {
        await EnsureTodayAsync(cancellationToken);
        var now = time.GetUtcNow().UtcDateTime;
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.BadgeWindows.AsNoTracking()
            .Where(w => w.StartsAtUtc <= now && now < w.EndsAtUtc)
            .OrderByDescending(w => w.StartsAtUtc) // a manually opened window wins over an older overlapping one
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>Admin tool: opens a window for <paramref name="kind"/> right now (for testing or a surprise).</summary>
    public async Task OpenNowAsync(BadgeKind kind, int minutes = WindowMinutes, CancellationToken cancellationToken = default)
    {
        if (!Badges.Collectable.Contains(kind))
            throw new ArgumentException("This badge can't be found in the Hall of Fame.", nameof(kind));

        await EnsureTodayAsync(cancellationToken);
        var now = time.GetUtcNow().UtcDateTime;
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        db.BadgeWindows.Add(new BadgeWindow { StartsAtUtc = now, EndsAtUtc = now.AddMinutes(Math.Clamp(minutes, 1, 24 * 60)), Kind = kind });
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Admin tool: ends every window that is open right now.</summary>
    public async Task CloseOpenAsync(CancellationToken cancellationToken = default)
    {
        var now = time.GetUtcNow().UtcDateTime;
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var open = await db.BadgeWindows.Where(w => w.StartsAtUtc <= now && now < w.EndsAtUtc).ToListAsync(cancellationToken);
        foreach (var window in open)
            window.EndsAtUtc = now;
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Today's windows (drawn if they aren't yet) and the last <paramref name="pastDays"/> days, newest first.</summary>
    public async Task<IReadOnlyList<BadgeWindowView>> GetRecentAsync(int pastDays = 7, CancellationToken cancellationToken = default)
    {
        await EnsureTodayAsync(cancellationToken);
        var since = DayStartUtc(DateOnly.FromDateTime(schedule.LocalNow).AddDays(-pastDays));
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var windows = await db.BadgeWindows.AsNoTracking()
            .Where(w => w.StartsAtUtc >= since)
            .OrderByDescending(w => w.StartsAtUtc)
            .ToListAsync(cancellationToken);
        var grants = await db.UserBadges.AsNoTracking()
            .Where(b => b.GrantedAtUtc >= since)
            .Select(b => new { b.Kind, b.GrantedAtUtc })
            .ToListAsync(cancellationToken);

        return windows
            .Select(w => new BadgeWindowView(w.Id, w.StartsAtUtc, w.EndsAtUtc, w.Kind,
                grants.Count(g => g.Kind == w.Kind && g.GrantedAtUtc >= w.StartsAtUtc && g.GrantedAtUtc < w.EndsAtUtc)))
            .ToList();
    }

    private DateTime DayStartUtc(DateOnly day) =>
        schedule.FromLocal(day.ToDateTime(TimeOnly.MinValue))!.Value.UtcDateTime;

    /// <summary>Draws today's windows if nobody has yet.</summary>
    private async Task EnsureTodayAsync(CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(schedule.LocalNow);
        var from = DayStartUtc(today);
        var to = DayStartUtc(today.AddDays(1));

        await gate.WaitAsync(cancellationToken);
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
            if (await db.BadgeWindows.AnyAsync(w => w.StartsAtUtc >= from && w.StartsAtUtc < to, cancellationToken))
                return;

            db.BadgeWindows.AddRange(Draw(today));
            await db.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Random windows for one day: one per badge in random order, at least an hour apart.</summary>
    private IEnumerable<BadgeWindow> Draw(DateOnly day)
    {
        var kinds = Badges.Collectable.OrderBy(_ => Random.Shared.Next()).Take(WindowsPerDay).ToList();

        // The windows plus an hour of gap after each one take up this much of the day; the rest is spread out randomly.
        var span = (LastHour - FirstHour) * 60;
        var needed = kinds.Count * WindowMinutes + (kinds.Count - 1) * 60;
        var free = span - needed;
        var offsets = kinds.Select(_ => Random.Shared.Next(free + 1)).Order().ToList();

        for (var i = 0; i < kinds.Count; i++)
        {
            var startMinute = FirstHour * 60 + offsets[i] + i * (WindowMinutes + 60);
            var local = day.ToDateTime(TimeOnly.MinValue).AddMinutes(startMinute);
            var start = schedule.FromLocal(local)!.Value.UtcDateTime;
            yield return new BadgeWindow { StartsAtUtc = start, EndsAtUtc = start.AddMinutes(WindowMinutes), Kind = kinds[i] };
        }
    }
}
