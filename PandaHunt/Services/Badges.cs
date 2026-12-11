using Microsoft.EntityFrameworkCore;
using PandaHunt.Data;

namespace PandaHunt.Services;

/// <summary>What a badge is called and what it means (the tooltip).</summary>
public sealed record BadgeInfo(BadgeKind Kind, string Title, string Description);

/// <summary>
/// The badges players wear next to their names (leaderboard, profile, message board, admin list).
/// Six kinds:
///   - <see cref="BadgeKind.Admin"/>: follows the admin role,
///   - <see cref="AdminGiven"/> (golden panda, old school): given and taken back by an admin (stored in PlayerBadges),
///   - <see cref="BadgeKind.NumberOne"/>: whoever leads the leaderboard right now (ties share it; nobody before the first point),
///   - <see cref="Collectable"/> (sprout, magnifier, key): found in the Hall of Fame (Services/HallFrames.cs), stored in PlayerBadges.
/// A player can switch any badge they own off in the profile (<see cref="SetVisibleAsync"/>): it is then not shown next to their name.
/// To add a badge: a value in <see cref="BadgeKind"/>, a line in <see cref="Infos"/>, a picture in Components/Shared/BadgeIcon.razor
/// and, if it follows from the game, a rule in <see cref="GetAllAsync"/>.
/// </summary>
/// <summary>A badge a player owns and whether they show it.</summary>
public sealed record OwnedBadge(BadgeKind Kind, bool Visible);

public sealed class Badges(IDbContextFactory<AppDbContext> dbFactory, Scoreboard scoreboard, TimeProvider time)
{
    /// <summary>In the order they are shown (the most special first).</summary>
    public static readonly IReadOnlyList<BadgeInfo> Infos =
    [
        new(BadgeKind.NumberOne, "Zlatá jednička", "Právě vede žebříček."),
        new(BadgeKind.GoldenPanda, "Zlatá panda", "Vítěz některého z minulých ročníků PandaHunt."),
        new(BadgeKind.Key, "Zlatý klíč", "Za pečlivé hledání."),
        new(BadgeKind.Magnifier, "Bystré oko", "Za pečlivé hledání a bystré oko."),
        new(BadgeKind.Sprout, "Bambusový výhonek", "Za pečlivé hledání a trpělivost."),
        new(BadgeKind.OldSchool, "Old School Výrostek", "Za pokročilý věk."),
        new(BadgeKind.Admin, "Panda v helmě", "Organizátor lovu."),
    ];

    /// <summary>The badges that can be found in the Hall of Fame.</summary>
    public static readonly IReadOnlyList<BadgeKind> Collectable = [BadgeKind.Sprout, BadgeKind.Magnifier, BadgeKind.Key];

    /// <summary>How many badges a player can show next to their name at the same time.</summary>
    public const int MaxActive = 3;

    /// <summary>The badges an admin gives and takes back by hand (switches in the user dialog).</summary>
    public static readonly IReadOnlyList<BadgeKind> AdminGiven = [BadgeKind.GoldenPanda, BadgeKind.OldSchool];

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
        var (found, hidden) = await LoadAsync(standings, cancellationToken);
        return found
            .Select(p => (p.Key, Kinds: ActiveOf(p.Value, k => hidden.Contains((p.Key, k)))))
            .Where(p => p.Kinds.Count > 0)
            .ToDictionary(p => p.Key, p => p.Kinds);
    }

    /// <summary>Everything the player owns, shown or not (for the profile).</summary>
    public async Task<IReadOnlyList<OwnedBadge>> GetOwnedAsync(string playerId, CancellationToken cancellationToken = default)
    {
        var (found, hidden) = await LoadAsync(null, cancellationToken);
        if (!found.TryGetValue(playerId, out var kinds))
            return [];

        var active = ActiveOf(kinds, k => hidden.Contains((playerId, k)));
        return Sorted(kinds).Select(k => new OwnedBadge(k, active.Contains(k))).ToList();
    }

    /// <summary>
    /// The badges that are shown: the ones that aren't switched off, at most <see cref="MaxActive"/> (the most special first;
    /// the limit only bites for players who had more switched on before it existed).
    /// </summary>
    private static IReadOnlyList<BadgeKind> ActiveOf(IEnumerable<BadgeKind> owned, Func<BadgeKind, bool> isHidden) =>
        Sorted(owned.Where(k => !isHidden(k))).Take(MaxActive).ToList();

    private async Task<(Dictionary<string, HashSet<BadgeKind>> Found, HashSet<(string PlayerId, BadgeKind Kind)> Hidden)> LoadAsync(
        IReadOnlyList<Standing>? standings, CancellationToken cancellationToken)
    {
        var found = new Dictionary<string, HashSet<BadgeKind>>();
        HashSet<(string, BadgeKind)> hidden;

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

            hidden = (await db.HiddenBadges.AsNoTracking().ToListAsync(cancellationToken))
                .Select(h => (h.PlayerId, h.Kind)).ToHashSet();
        }

        standings ??= await scoreboard.GetStandingsAsync(cancellationToken);
        foreach (var leader in standings.Where(s => s.Rank == 1 && s.Total > 0))
            Add(leader.PlayerId, BadgeKind.NumberOne);

        return (found, hidden);
    }

    /// <summary>
    /// Gives a Hall of Fame badge. False when the player already has it. A team shares a player, so it shares the badge.
    /// </summary>
    public async Task<bool> GrantCollectableAsync(string playerId, BadgeKind kind, CancellationToken cancellationToken = default)
    {
        if (!Collectable.Contains(kind))
            throw new ArgumentException("This badge can't be found in the Hall of Fame.", nameof(kind));

        // A new badge never pushes out one that is shown: with the limit reached it starts switched off (it is in the profile).
        var full = (await GetOwnedAsync(playerId, cancellationToken)).Count(b => b.Visible) >= MaxActive;

        await using (var db = await dbFactory.CreateDbContextAsync(cancellationToken))
        {
            if (await db.PlayerBadges.AnyAsync(b => b.PlayerId == playerId && b.Kind == kind, cancellationToken))
                return false;

            db.PlayerBadges.Add(new PlayerBadge { PlayerId = playerId, Kind = kind, GrantedAtUtc = time.GetUtcNow().UtcDateTime, Seen = false });
            if (full && !await db.HiddenBadges.AnyAsync(h => h.PlayerId == playerId && h.Kind == kind, cancellationToken))
                db.HiddenBadges.Add(new HiddenBadge { PlayerId = playerId, Kind = kind });
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                return false; // two tabs at once: the other one got it
            }
        }

        scoreboard.NotifyChanged();
        return true;
    }

    /// <summary>The stored badges the player hasn't been shown the popup for yet, oldest first.</summary>
    public async Task<IReadOnlyList<BadgeKind>> GetUnseenAsync(string playerId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.PlayerBadges.AsNoTracking()
            .Where(b => b.PlayerId == playerId && !b.Seen)
            .OrderBy(b => b.GrantedAtUtc)
            .Select(b => b.Kind)
            .ToListAsync(cancellationToken);
    }

    /// <summary>The player closed the popup. (Doesn't raise the scoreboard's change event: nothing visible changed.)</summary>
    public async Task MarkSeenAsync(string playerId, IEnumerable<BadgeKind> kinds, CancellationToken cancellationToken = default)
    {
        var list = kinds.ToList();
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await db.PlayerBadges
            .Where(b => b.PlayerId == playerId && list.Contains(b.Kind))
            .ExecuteUpdateAsync(set => set.SetProperty(b => b.Seen, true), cancellationToken);
    }

    /// <summary>
    /// The player shows or hides one of their badges (next to their name, in the leaderboard and on the board).
    /// False when it can't be switched on because <see cref="MaxActive"/> badges are shown already.
    /// </summary>
    public async Task<bool> SetVisibleAsync(string playerId, BadgeKind kind, bool visible, CancellationToken cancellationToken = default)
    {
        var owned = await GetOwnedAsync(playerId, cancellationToken);
        if (owned.All(b => b.Kind != kind))
            return false;

        var activeCount = owned.Count(b => b.Visible);
        if (visible && owned.First(b => b.Kind == kind) is { Visible: false } && activeCount >= MaxActive)
            return false;

        await using (var db = await dbFactory.CreateDbContextAsync(cancellationToken))
        {
            var rows = await db.HiddenBadges.Where(h => h.PlayerId == playerId).ToListAsync(cancellationToken);

            // Make the limit permanent for badges that were left over the limit, so they don't pop up when another one is switched off.
            foreach (var extra in owned.Where(b => !b.Visible && rows.All(r => r.Kind != b.Kind)))
                db.HiddenBadges.Add(new HiddenBadge { PlayerId = playerId, Kind = extra.Kind });

            var row = rows.FirstOrDefault(h => h.Kind == kind);
            if (visible && row is not null)
                db.HiddenBadges.Remove(row);
            else if (!visible && row is null && db.ChangeTracker.Entries<HiddenBadge>().All(e => e.Entity.Kind != kind))
                db.HiddenBadges.Add(new HiddenBadge { PlayerId = playerId, Kind = kind });

            await db.SaveChangesAsync(cancellationToken);
        }

        scoreboard.NotifyChanged();
        return true;
    }

    /// <summary>Gives or takes back a badge that is given by hand. The other kinds can't be set.</summary>
    public async Task SetAsync(string playerId, BadgeKind kind, bool on, CancellationToken cancellationToken = default)
    {
        if (!AdminGiven.Contains(kind))
            throw new ArgumentException("This badge can't be given by hand.", nameof(kind));

        var full = on && (await GetOwnedAsync(playerId, cancellationToken)).Count(b => b.Visible) >= MaxActive;

        await using (var db = await dbFactory.CreateDbContextAsync(cancellationToken))
        {
            var row = await db.PlayerBadges.FirstOrDefaultAsync(b => b.PlayerId == playerId && b.Kind == kind, cancellationToken);
            if (on && row is null)
            {
                db.PlayerBadges.Add(new PlayerBadge { PlayerId = playerId, Kind = kind, GrantedAtUtc = time.GetUtcNow().UtcDateTime });
                if (full && !await db.HiddenBadges.AnyAsync(h => h.PlayerId == playerId && h.Kind == kind, cancellationToken))
                    db.HiddenBadges.Add(new HiddenBadge { PlayerId = playerId, Kind = kind }); // never pushes out a shown badge
            }
            else if (!on && row is not null)
                db.PlayerBadges.Remove(row);
            else
                return;

            await db.SaveChangesAsync(cancellationToken);
        }

        scoreboard.NotifyChanged(); // open leaderboards and boards reload
    }
}
