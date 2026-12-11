using Microsoft.EntityFrameworkCore;
using PandaHunt.Account;
using PandaHunt.Data;

namespace PandaHunt.Services;

/// <summary>What a badge is called and what it means (the tooltip).</summary>
public sealed record BadgeInfo(BadgeKind Kind, string Title, string Description);

/// <summary>
/// The badges players wear next to their names (leaderboard, profile, message board, admin list).
/// Six kinds:
///   - <see cref="BadgeKind.Admin"/>: follows the admin role,
///   - <see cref="AdminGiven"/> (golden panda, old school): given and taken back by an admin (stored in PlayerBadges),
///   - <see cref="BadgeKind.NumberOne"/>: whoever leads the leaderboard right now (ties share it; nobody before the first point).
///     A single player wears it like any badge; when a TEAM leads, the badge belongs to the team row (and its members' chat
///     messages), outside the limit and the profile switches,
///   - <see cref="Collectable"/> (sprout, magnifier, key): found in the Hall of Fame (Services/HallFrames.cs), stored in PlayerBadges.
/// Badges belong to a login (the profile), not to the player a team shares: teammates collect, show and switch their own.
/// A player can switch any badge they own off in the profile (<see cref="SetVisibleAsync"/>): it is then not shown next to their name.
/// To add a badge: a value in <see cref="BadgeKind"/>, a line in <see cref="Infos"/>, a picture in Components/Shared/BadgeIcon.razor
/// and, if it follows from the game, a rule in <see cref="GetAllAsync"/>.
/// </summary>
/// <summary>A badge a login owns and whether it shows it.</summary>
public sealed record OwnedBadge(BadgeKind Kind, bool Visible);

/// <summary>The badges for display: those of each login, and which teams lead the leaderboard.</summary>
public sealed class BadgeBoard(
    IReadOnlyDictionary<string, IReadOnlyList<BadgeKind>> byUser, IReadOnlySet<string> leadingTeams)
{
    /// <summary>The badges the login shows next to its name (at most <see cref="Badges.MaxActive"/>).</summary>
    public IReadOnlyList<BadgeKind>? Of(string userId) => byUser.GetValueOrDefault(userId);

    /// <summary>A team (player id) that leads the leaderboard: its row wears the "number one" badge.</summary>
    public bool TeamLeads(string playerId) => leadingTeams.Contains(playerId);

    /// <summary>A login's badges plus the "number one" of its team when the team leads (for the message board).</summary>
    public IReadOnlyList<BadgeKind>? OfMember(string userId, string playerId) =>
        TeamLeads(playerId) ? [BadgeKind.NumberOne, .. Of(userId) ?? []] : Of(userId);
}

public sealed class Badges(IDbContextFactory<AppDbContext> dbFactory, Scoreboard scoreboard, TimeProvider time)
{
    /// <summary>In the order they are shown (the most special first).</summary>
    public static readonly IReadOnlyList<BadgeInfo> Infos =
    [
        new(BadgeKind.NumberOne, "Zlatá jednička", "Právě vede žebříček."),
        new(BadgeKind.GoldenPanda, "Zlatá panda", "Vítěz některého z minulých ročníků PandaHunt."),
        new(BadgeKind.ChristmasTree, "Vánoční stromek", "Za účast na vánočním večírku 2026."),
        new(BadgeKind.PlatinumX, "Platinové X", "xXx"),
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
    public static readonly IReadOnlyList<BadgeKind> AdminGiven = [BadgeKind.GoldenPanda, BadgeKind.OldSchool, BadgeKind.PlatinumX, BadgeKind.ChristmasTree];

    /// <summary>The badges that are stored for a login (found, given by hand or won): what a bonus event can give.</summary>
    public static readonly IReadOnlyList<BadgeKind> Stored = [.. Collectable, .. AdminGiven];

    public static BadgeInfo Info(BadgeKind kind) => Infos.First(i => i.Kind == kind);

    /// <summary>Sorted for display.</summary>
    public static IReadOnlyList<BadgeKind> Sorted(IEnumerable<BadgeKind> kinds) =>
        Infos.Select(i => i.Kind).Where(kinds.Contains).ToList();

    /// <summary>
    /// The badges of everybody, for the leaderboard and the message board. Pass the standings if the page has them already,
    /// otherwise they are read here (for the "number one" badge).
    /// </summary>
    public async Task<BadgeBoard> GetAllAsync(IReadOnlyList<Standing>? standings = null, CancellationToken cancellationToken = default)
    {
        var (found, hidden, leadingTeams) = await LoadAsync(standings, cancellationToken);
        var byUser = found
            .Select(p => (p.Key, Kinds: ActiveOf(p.Value, k => hidden.Contains((p.Key, k)))))
            .Where(p => p.Kinds.Count > 0)
            .ToDictionary(p => p.Key, p => p.Kinds);
        return new BadgeBoard(byUser, leadingTeams);
    }

    /// <summary>Everything the login owns, shown or not (for the profile).</summary>
    public async Task<IReadOnlyList<OwnedBadge>> GetOwnedAsync(string userId, CancellationToken cancellationToken = default)
    {
        var (found, hidden, _) = await LoadAsync(null, cancellationToken);
        if (!found.TryGetValue(userId, out var kinds))
            return [];

        var active = ActiveOf(kinds, k => hidden.Contains((userId, k)));
        return Sorted(kinds).Select(k => new OwnedBadge(k, active.Contains(k))).ToList();
    }

    /// <summary>
    /// The badges that are shown: the ones that aren't switched off, at most <see cref="MaxActive"/> (the most special first;
    /// the limit only bites for logins that had more switched on before it existed).
    /// </summary>
    private static IReadOnlyList<BadgeKind> ActiveOf(IEnumerable<BadgeKind> owned, Func<BadgeKind, bool> isHidden) =>
        Sorted(owned.Where(k => !isHidden(k))).Take(MaxActive).ToList();

    private async Task<(Dictionary<string, HashSet<BadgeKind>> Found, HashSet<(string UserId, BadgeKind Kind)> Hidden, HashSet<string> LeadingTeams)> LoadAsync(
        IReadOnlyList<Standing>? standings, CancellationToken cancellationToken)
    {
        var found = new Dictionary<string, HashSet<BadgeKind>>();
        HashSet<(string, BadgeKind)> hidden;

        void Add(string userId, BadgeKind kind)
        {
            if (!found.TryGetValue(userId, out var set))
                found[userId] = set = [];
            set.Add(kind);
        }

        await using (var db = await dbFactory.CreateDbContextAsync(cancellationToken))
        {
            var adminUserIds = db.UserRoles
                .Where(ur => db.Roles.Any(r => r.Id == ur.RoleId && r.Name == AppRoles.Admin))
                .Select(ur => ur.UserId);
            foreach (var userId in await adminUserIds.ToListAsync(cancellationToken))
                Add(userId, BadgeKind.Admin);

            foreach (var badge in await db.UserBadges.AsNoTracking().ToListAsync(cancellationToken))
                Add(badge.UserId, badge.Kind);

            hidden = (await db.HiddenUserBadges.AsNoTracking().ToListAsync(cancellationToken))
                .Select(h => (h.UserId, h.Kind)).ToHashSet();
        }

        // A single leader wears "number one" like a badge of their own; a leading team's row wears it (not its members).
        var leadingTeams = new HashSet<string>();
        standings ??= await scoreboard.GetStandingsAsync(cancellationToken);
        foreach (var leader in standings.Where(s => s.Rank == 1 && s.Total > 0))
        {
            if (leader.IsTeam)
                leadingTeams.Add(leader.PlayerId);
            else if (leader.Members?.FirstOrDefault() is { } only)
                Add(only.UserId, BadgeKind.NumberOne);
        }

        return (found, hidden, leadingTeams);
    }

    /// <summary>Does the login own the (stored) badge?</summary>
    public async Task<bool> OwnsAsync(string userId, BadgeKind kind, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.UserBadges.AnyAsync(b => b.UserId == userId && b.Kind == kind, cancellationToken);
    }

    /// <summary>
    /// Gives a stored badge (Hall of Fame, bonus event...). False when the login already has it. Teammates don't share it.
    /// </summary>
    public async Task<bool> GrantAsync(string userId, BadgeKind kind, CancellationToken cancellationToken = default)
    {
        if (!Stored.Contains(kind))
            throw new ArgumentException("This badge can't be given like this.", nameof(kind));

        // A new badge never pushes out one that is shown: with the limit reached it starts switched off (it is in the profile).
        var full = (await GetOwnedAsync(userId, cancellationToken)).Count(b => b.Visible) >= MaxActive;

        await using (var db = await dbFactory.CreateDbContextAsync(cancellationToken))
        {
            if (await db.UserBadges.AnyAsync(b => b.UserId == userId && b.Kind == kind, cancellationToken))
                return false;

            db.UserBadges.Add(new UserBadge { UserId = userId, Kind = kind, GrantedAtUtc = time.GetUtcNow().UtcDateTime, Seen = false });
            if (full && !await db.HiddenUserBadges.AnyAsync(h => h.UserId == userId && h.Kind == kind, cancellationToken))
                db.HiddenUserBadges.Add(new HiddenUserBadge { UserId = userId, Kind = kind });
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

    /// <summary>The stored badges the login hasn't been shown the popup for yet, oldest first.</summary>
    public async Task<IReadOnlyList<BadgeKind>> GetUnseenAsync(string userId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.UserBadges.AsNoTracking()
            .Where(b => b.UserId == userId && !b.Seen)
            .OrderBy(b => b.GrantedAtUtc)
            .Select(b => b.Kind)
            .ToListAsync(cancellationToken);
    }

    /// <summary>The login closed the popup. (Doesn't raise the scoreboard's change event: nothing visible changed.)</summary>
    public async Task MarkSeenAsync(string userId, IEnumerable<BadgeKind> kinds, CancellationToken cancellationToken = default)
    {
        var list = kinds.ToList();
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await db.UserBadges
            .Where(b => b.UserId == userId && list.Contains(b.Kind))
            .ExecuteUpdateAsync(set => set.SetProperty(b => b.Seen, true), cancellationToken);
    }

    /// <summary>
    /// The login shows or hides one of its badges (next to its name, in the leaderboard and on the board).
    /// False when it can't be switched on because <see cref="MaxActive"/> badges are shown already.
    /// </summary>
    public async Task<bool> SetVisibleAsync(string userId, BadgeKind kind, bool visible, CancellationToken cancellationToken = default)
    {
        var owned = await GetOwnedAsync(userId, cancellationToken);
        if (owned.All(b => b.Kind != kind))
            return false;

        var activeCount = owned.Count(b => b.Visible);
        if (visible && owned.First(b => b.Kind == kind) is { Visible: false } && activeCount >= MaxActive)
            return false;

        await using (var db = await dbFactory.CreateDbContextAsync(cancellationToken))
        {
            var rows = await db.HiddenUserBadges.Where(h => h.UserId == userId).ToListAsync(cancellationToken);

            // Make the limit permanent for badges that were left over the limit, so they don't pop up when another one is switched off.
            foreach (var extra in owned.Where(b => !b.Visible && rows.All(r => r.Kind != b.Kind)))
                db.HiddenUserBadges.Add(new HiddenUserBadge { UserId = userId, Kind = extra.Kind });

            var row = rows.FirstOrDefault(h => h.Kind == kind);
            if (visible && row is not null)
                db.HiddenUserBadges.Remove(row);
            else if (!visible && row is null && db.ChangeTracker.Entries<HiddenUserBadge>().All(e => e.Entity.Kind != kind))
                db.HiddenUserBadges.Add(new HiddenUserBadge { UserId = userId, Kind = kind });

            await db.SaveChangesAsync(cancellationToken);
        }

        scoreboard.NotifyChanged();
        return true;
    }

    /// <summary>Gives or takes back a badge that is given by hand. The other kinds can't be set.</summary>
    public async Task SetAsync(string userId, BadgeKind kind, bool on, CancellationToken cancellationToken = default)
    {
        if (!AdminGiven.Contains(kind))
            throw new ArgumentException("This badge can't be given by hand.", nameof(kind));

        var full = on && (await GetOwnedAsync(userId, cancellationToken)).Count(b => b.Visible) >= MaxActive;

        await using (var db = await dbFactory.CreateDbContextAsync(cancellationToken))
        {
            var row = await db.UserBadges.FirstOrDefaultAsync(b => b.UserId == userId && b.Kind == kind, cancellationToken);
            if (on && row is null)
            {
                db.UserBadges.Add(new UserBadge { UserId = userId, Kind = kind, GrantedAtUtc = time.GetUtcNow().UtcDateTime });
                if (full && !await db.HiddenUserBadges.AnyAsync(h => h.UserId == userId && h.Kind == kind, cancellationToken))
                    db.HiddenUserBadges.Add(new HiddenUserBadge { UserId = userId, Kind = kind }); // never pushes out a shown badge
            }
            else if (!on && row is not null)
                db.UserBadges.Remove(row);
            else
                return;

            await db.SaveChangesAsync(cancellationToken);
        }

        scoreboard.NotifyChanged(); // open leaderboards and boards reload
    }
}
