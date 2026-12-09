using Microsoft.EntityFrameworkCore;
using PandaHunt.Data;

namespace PandaHunt.Services;

/// <summary>What a badge is called and what it means (the tooltip).</summary>
public sealed record BadgeInfo(BadgeKind Kind, string Title, string Description);

/// <summary>
/// The badges players wear next to their names (leaderboard, profile, message board, admin list).
/// Three kinds, three sources:
///   - <see cref="BadgeKind.Admin"/>: follows the admin role,
///   - <see cref="BadgeKind.GoldenPanda"/>: given and taken back by an admin (stored in PlayerBadges),
///   - <see cref="BadgeKind.NumberOne"/>: whoever leads the leaderboard right now (ties share it; nobody before the first point).
/// To add a badge: a value in <see cref="BadgeKind"/>, a line in <see cref="Infos"/>, a picture in Components/Shared/BadgeIcon.razor
/// and, if it follows from the game, a rule in <see cref="GetAllAsync"/>.
/// </summary>
public sealed class Badges(IDbContextFactory<AppDbContext> dbFactory, Scoreboard scoreboard, TimeProvider time)
{
    /// <summary>In the order they are shown (the most special first).</summary>
    public static readonly IReadOnlyList<BadgeInfo> Infos =
    [
        new(BadgeKind.NumberOne, "Zlatá jednička", "Právě vede žebříček."),
        new(BadgeKind.GoldenPanda, "Zlatá panda", "Vítěz některého z minulých ročníků PandaHunt."),
        new(BadgeKind.Admin, "Panda v helmě", "Organizátor lovu."),
    ];

    public static BadgeInfo Info(BadgeKind kind) => Infos.First(i => i.Kind == kind);

    /// <summary>Sorted for display.</summary>
    public static IReadOnlyList<BadgeKind> Sorted(IEnumerable<BadgeKind> kinds) =>
        Infos.Select(i => i.Kind).Where(kinds.Contains).ToList();

    /// <summary>
    /// The badges of everybody who has any, by player id. Pass the standings if the page has them already,
    /// otherwise they are read here (for the "number one" badge).
    /// </summary>
    public async Task<IReadOnlyDictionary<string, IReadOnlyList<BadgeKind>>> GetAllAsync(
        IReadOnlyList<Standing>? standings = null, CancellationToken cancellationToken = default)
    {
        var found = new Dictionary<string, HashSet<BadgeKind>>();

        void Add(string playerId, BadgeKind kind)
        {
            if (!found.TryGetValue(playerId, out var set))
                found[playerId] = set = [];
            set.Add(kind);
        }

        await using (var db = await dbFactory.CreateDbContextAsync(cancellationToken))
        {
            foreach (var playerId in await Scoreboard.AdminPlayerIds(db).ToListAsync(cancellationToken))
                Add(playerId, BadgeKind.Admin);

            foreach (var badge in await db.PlayerBadges.AsNoTracking().ToListAsync(cancellationToken))
                Add(badge.PlayerId, badge.Kind);
        }

        standings ??= await scoreboard.GetStandingsAsync(cancellationToken);
        foreach (var leader in standings.Where(s => s.Rank == 1 && s.Total > 0))
            Add(leader.PlayerId, BadgeKind.NumberOne);

        return found.ToDictionary(p => p.Key, p => Sorted(p.Value));
    }

    /// <summary>Gives or takes back a badge that is given by hand. The other kinds can't be set.</summary>
    public async Task SetAsync(string playerId, BadgeKind kind, bool on, CancellationToken cancellationToken = default)
    {
        if (kind != BadgeKind.GoldenPanda)
            throw new ArgumentException("This badge can't be given by hand.", nameof(kind));

        await using (var db = await dbFactory.CreateDbContextAsync(cancellationToken))
        {
            var row = await db.PlayerBadges.FirstOrDefaultAsync(b => b.PlayerId == playerId && b.Kind == kind, cancellationToken);
            if (on && row is null)
                db.PlayerBadges.Add(new PlayerBadge { PlayerId = playerId, Kind = kind, GrantedAtUtc = time.GetUtcNow().UtcDateTime });
            else if (!on && row is not null)
                db.PlayerBadges.Remove(row);
            else
                return;

            await db.SaveChangesAsync(cancellationToken);
        }

        scoreboard.NotifyChanged(); // open leaderboards and boards reload
    }
}
