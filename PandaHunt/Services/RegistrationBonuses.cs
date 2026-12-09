using Microsoft.EntityFrameworkCore;
using PandaHunt.Account;
using PandaHunt.Data;

namespace PandaHunt.Services;

/// <summary>
/// Points a player gets just for registering. The amounts are fixed (<see cref="Phase0Points"/>, <see cref="FirstPlayerPoints"/>).
/// Organisers (configured admins) never get them; they aren't on the leaderboard.
/// </summary>
public sealed class RegistrationBonuses(
    IDbContextFactory<AppDbContext> dbFactory,
    Scoreboard scoreboard,
    AdminBootstrap bootstrap)
{
    public const string Phase0Source = "registrace-faze0";
    public const string FirstPlayerSource = "prvni-registrace";

    /// <summary>For registering with the phase-0 code (i.e. for finding it).</summary>
    public const int Phase0Points = 1;

    /// <summary>For being the very first player to register.</summary>
    public const int FirstPlayerPoints = 1;

    /// <param name="phase0Active">Phase 0 was on when they registered, i.e. they found the code.</param>
    public async Task AwardAsync(ApplicationUser user, bool phase0Active, CancellationToken cancellationToken = default)
    {
        if (bootstrap.IsConfiguredAdmin(user.Email))
            return;

        if (phase0Active)
            await scoreboard.AwardAsync(user.PlayerId, Phase0Points,
                "Bonus za nalezení kódu na Vánočním večírku Výrostků", Phase0Source, cancellationToken);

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
