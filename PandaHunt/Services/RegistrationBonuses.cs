using Microsoft.EntityFrameworkCore;
using PandaHunt.Account;
using PandaHunt.Data;

namespace PandaHunt.Services;

/// <summary>
/// Points a player gets just for registering. The amount is fixed (<see cref="FirstPlayerPoints"/>). (The bonus for finding the phase-0 code was dropped; entries given before stay.)
/// Organisers (configured admins) never get them; they aren't on the leaderboard.
/// </summary>
public sealed class RegistrationBonuses(
    IDbContextFactory<AppDbContext> dbFactory,
    Scoreboard scoreboard,
    AdminBootstrap bootstrap)
{
    public const string FirstPlayerSource = "prvni-registrace";

    /// <summary>For being the very first player to register.</summary>
    public const int FirstPlayerPoints = 1;

    public async Task AwardAsync(ApplicationUser user, CancellationToken cancellationToken = default)
    {
        if (bootstrap.IsConfiguredAdmin(user.Email))
            return;

        if (await IsFirstPlayerAsync(user.Id, cancellationToken))
            await scoreboard.AwardAsync(user.PlayerId, FirstPlayerPoints,
                "Bonus za první registraci ze všech", FirstPlayerSource, cancellationToken);
    }

    /// <summary>
    /// Nobody has the first-player bonus yet and this is the earliest registered player (admins don't count).
    /// Comparing registration times, not "am I alone?", keeps it fair if two people register at once.
    /// </summary>
    private async Task<bool> IsFirstPlayerAsync(string userId, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        if (await db.PointEntries.AnyAsync(e => e.Source == FirstPlayerSource, cancellationToken))
            return false;

        var adminIds = db.UserRoles
            .Where(ur => db.Roles.Any(r => r.Id == ur.RoleId && r.Name == AppRoles.Admin))
            .Select(ur => ur.UserId);

        var firstPlayerId = await db.Users
            .Where(u => !adminIds.Contains(u.Id))
            .OrderBy(u => u.RegisteredAtUtc)
            .ThenBy(u => u.Id)
            .Select(u => u.Id)
            .FirstOrDefaultAsync(cancellationToken);

        return firstPlayerId == userId;
    }
}
