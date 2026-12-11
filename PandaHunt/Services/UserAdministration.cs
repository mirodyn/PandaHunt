using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PandaHunt.Account;
using PandaHunt.Data;

namespace PandaHunt.Services;

public sealed record UserRow(
    string Id,
    string UserName,
    string? Email,
    DateTime RegisteredAtUtc,
    bool IsAdmin,
    bool IsConfiguredAdmin,
    int MessageCount,
    string PlayerId,
    string? TeamName,
    IReadOnlySet<BadgeKind>? Given = null,
    bool IsApproved = true)
{
    /// <summary>The badges an admin gave this player (see <see cref="Badges.AdminGiven"/>).</summary>
    public IReadOnlySet<BadgeKind> GivenBadges => Given ?? new HashSet<BadgeKind>();
}

public sealed record UserEdit(string Id, string UserName, string Email, string? NewPassword, bool IsAdmin, IReadOnlySet<BadgeKind>? Given = null, bool IsApproved = true);

/// <summary>
/// Player management for the admin page. Each call uses its own scope, so a long-lived admin page
/// never works with stale Identity/EF state. Methods return Czech error messages; empty means success.
/// </summary>
public sealed class UserAdministration(IServiceScopeFactory scopes, AdminBootstrap bootstrap, MessageBoard board, Scoreboard scoreboard, Teams teams, Badges badges, StarRecount starRecount)
{
    public async Task<IReadOnlyList<UserRow>> ListAsync()
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var adminRoleId = await db.Roles
            .Where(r => r.Name == AppRoles.Admin)
            .Select(r => r.Id)
            .FirstOrDefaultAsync();

        var users = await db.Users
            .OrderBy(u => u.RegisteredAtUtc)
            .Select(u => new
            {
                u.Id,
                u.UserName,
                u.Email,
                u.RegisteredAtUtc,
                IsAdmin = db.UserRoles.Any(ur => ur.UserId == u.Id && ur.RoleId == adminRoleId),
                MessageCount = db.Messages.Count(m => m.AuthorId == u.Id),
                u.PlayerId,
                TeamName = u.Player!.IsTeam ? u.Player.Name : null,
                u.IsApproved,
            })
            .ToListAsync();

        var given = (await db.UserBadges.AsNoTracking()
                .Where(b => Badges.AdminGiven.Contains(b.Kind))
                .Select(b => new { b.UserId, b.Kind })
                .ToListAsync())
            .GroupBy(b => b.UserId)
            .ToDictionary(g => g.Key, g => (IReadOnlySet<BadgeKind>)g.Select(b => b.Kind).ToHashSet());

        return users
            .Select(u => new UserRow(u.Id, u.UserName ?? "", u.Email, u.RegisteredAtUtc, u.IsAdmin,
                bootstrap.IsConfiguredAdmin(u.Email), u.MessageCount, u.PlayerId, u.TeamName,
                given.GetValueOrDefault(u.Id), u.IsApproved))
            .ToList();
    }

    public async Task<IReadOnlyList<string>> UpdateAsync(UserEdit edit, string actingUserId)
    {
        await using var scope = scopes.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var errors = new List<string>();

        var user = await users.FindByIdAsync(edit.Id);
        if (user is null)
            return ["Tenhle hráč už neexistuje."];

        var userName = edit.UserName.Trim();
        var email = edit.Email.Trim();

        if (userName.Length is < AccountRules.MinUserNameLength or > AccountRules.MaxUserNameLength)
            errors.Add($"Přezdívka musí mít {AccountRules.MinUserNameLength} až {AccountRules.MaxUserNameLength} znaků.");
        if (!string.IsNullOrEmpty(edit.NewPassword) && edit.NewPassword.Length < AccountRules.MinPasswordLength)
            errors.Add($"Heslo musí mít aspoň {AccountRules.MinPasswordLength} znaků.");
        if (!edit.IsAdmin && await users.IsInRoleAsync(user, AppRoles.Admin))
        {
            if (user.Id == actingUserId)
                errors.Add("Sám sobě admina odebrat nemůžeš.");
            else if (bootstrap.IsConfiguredAdmin(user.Email))
                errors.Add("Tenhle hráč je admin z konfigurace (Admin:Emails), tady mu admina odebrat nejde.");
        }
        if (edit.IsAdmin && !await users.IsInRoleAsync(user, AppRoles.Admin)
            && await scope.ServiceProvider.GetRequiredService<AppDbContext>().Players.AnyAsync(p => p.Id == user.PlayerId && p.IsTeam))
            errors.Add("Člen týmu admin být nemůže. Nejdřív ho z týmu vyndej.");
        if (errors.Count > 0)
            return errors;

        var renamed = user.UserName != userName;
        if (renamed)
        {
            Collect(errors, await users.SetUserNameAsync(user, userName));
            if (errors.Count == 0) // a single login's player is named after it; a team keeps its own name
                await scope.ServiceProvider.GetRequiredService<AppDbContext>().Players
                    .Where(p => p.Id == user.PlayerId && !p.IsTeam)
                    .ExecuteUpdateAsync(set => set.SetProperty(p => p.Name, userName));
        }
        if (errors.Count == 0 && !string.Equals(user.Email, email, StringComparison.OrdinalIgnoreCase))
            Collect(errors, await users.SetEmailAsync(user, email));
        if (errors.Count == 0 && !string.IsNullOrEmpty(edit.NewPassword))
        {
            var token = await users.GeneratePasswordResetTokenAsync(user);
            Collect(errors, await users.ResetPasswordAsync(user, token, edit.NewPassword));
        }
        if (errors.Count == 0)
        {
            var isAdmin = await users.IsInRoleAsync(user, AppRoles.Admin);
            if (edit.IsAdmin && !isAdmin)
            {
                Collect(errors, await users.AddToRoleAsync(user, AppRoles.Admin));
            }
            else if (!edit.IsAdmin && isAdmin)
            {
                Collect(errors, await users.RemoveFromRoleAsync(user, AppRoles.Admin));
                // Kick them out of open admin pages right away instead of waiting for their next login.
                Collect(errors, await users.UpdateSecurityStampAsync(user));
            }
        }

        if (errors.Count == 0 && user.IsApproved != edit.IsApproved)
        {
            user.IsApproved = edit.IsApproved;
            Collect(errors, await users.UpdateAsync(user));
            if (errors.Count == 0 && !edit.IsApproved)
                Collect(errors, await users.UpdateSecurityStampAsync(user)); // logged out, can't come back until approved again
        }

        if (errors.Count == 0)
        {
            foreach (var kind in Badges.AdminGiven)
                await badges.SetAsync(user.Id, kind, edit.Given?.Contains(kind) == true); // refreshes open pages itself
        }

        if (errors.Count == 0 && edit.IsAdmin)
            await starRecount.RecountAllAsync(); // an admin isn't a player: their stars pass to the next in line
        if (renamed)
            board.NotifyChanged();
        scoreboard.NotifyChanged(); // name or admin role (admins are not on the leaderboard) may have changed
        return errors;
    }

    public async Task<IReadOnlyList<string>> DeleteAsync(string userId, string actingUserId)
    {
        if (userId == actingUserId)
            return ["Sám sebe smazat nemůžeš."];

        await using var scope = scopes.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var user = await users.FindByIdAsync(userId);
        if (user is null)
            return [];
        if (bootstrap.IsConfiguredAdmin(user.Email))
            return ["Tenhle hráč je admin z konfigurace (Admin:Emails), smazat ho tady nejde."];

        var errors = new List<string>();
        var playerId = user.PlayerId;
        Collect(errors, await users.DeleteAsync(user)); // their messages are deleted too (cascade)
        if (errors.Count == 0)
            await teams.AfterMemberRemovedAsync(playerId); // the player's points go too, unless teammates remain
        board.NotifyChanged();
        scoreboard.NotifyChanged();
        return errors;
    }

    private static void Collect(List<string> errors, IdentityResult result) =>
        errors.AddRange(result.Errors.Select(e => e.Description));
}
