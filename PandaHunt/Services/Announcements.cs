using Microsoft.EntityFrameworkCore;
using MudBlazor;
using PandaHunt.Data;
using PandaHunt.Services.Notifications;

namespace PandaHunt.Services;

/// <summary>How a kind of announcement looks: its name, icon and colour class (the colours are in AnnouncementBox.razor.css).</summary>
public sealed record AnnouncementStyle(AnnouncementKind Kind, string Label, string Icon, string CssClass);

public sealed record AnnouncementView(AnnouncementKind Kind, string Title, string Text, DateTime PinnedAtUtc);

public sealed record AnnouncementEdit(AnnouncementKind Kind, string Title, string Text, bool NotifyPlayers);

/// <summary>
/// The one announcement pinned to the main page (admin tab "Připnutá zpráva"). Pinning (or changing) it can notify
/// every player on the channels they chose; taking it down just removes the box.
/// To add a kind: a value in <see cref="AnnouncementKind"/>, a line in <see cref="Styles"/> and a colour in AnnouncementBox.razor.css.
/// </summary>
public sealed class Announcements(IDbContextFactory<AppDbContext> dbFactory, TimeProvider time, Notifier notifier)
{
    public static readonly IReadOnlyList<AnnouncementStyle> Styles =
    [
        new(AnnouncementKind.Info, "Oznámení", Icons.Material.Filled.Info, "ph-ann-info"),
        new(AnnouncementKind.Tip, "Tip", Icons.Material.Filled.Lightbulb, "ph-ann-tip"),
        new(AnnouncementKind.Warning, "Upozornění", Icons.Material.Filled.Warning, "ph-ann-warning"),
        new(AnnouncementKind.Maintenance, "Údržba", Icons.Material.Filled.Build, "ph-ann-maintenance"),
        new(AnnouncementKind.News, "Novinka", Icons.Material.Filled.Campaign, "ph-ann-news"),
    ];

    public static AnnouncementStyle StyleOf(AnnouncementKind kind) => Styles.First(s => s.Kind == kind);

    /// <summary>Raised after an announcement is pinned, changed or taken down, so open main pages update.</summary>
    public event Action? Changed;

    /// <summary>The pinned announcement, or null when there is none.</summary>
    public async Task<AnnouncementView?> GetAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var row = await db.Announcements.AsNoTracking().SingleOrDefaultAsync(a => a.Id == Announcement.SingletonId, cancellationToken);
        return row is null ? null : new AnnouncementView(row.Kind, row.Title, row.Text, row.PinnedAtUtc);
    }

    /// <summary>Pins the announcement (replacing the current one). Returns Czech errors; empty means done.</summary>
    public async Task<IReadOnlyList<string>> PinAsync(AnnouncementEdit edit, CancellationToken cancellationToken = default)
    {
        var title = edit.Title.Trim();
        var text = edit.Text.Trim();

        var errors = new List<string>();
        if (title.Length == 0)
            errors.Add("Vyplň nadpis.");
        else if (title.Length > Announcement.MaxTitleLength)
            errors.Add($"Nadpis může mít nejvýš {Announcement.MaxTitleLength} znaků.");
        if (text.Length == 0)
            errors.Add("Vyplň text.");
        else if (text.Length > Announcement.MaxTextLength)
            errors.Add($"Text může mít nejvýš {Announcement.MaxTextLength} znaků.");
        if (!Enum.IsDefined(edit.Kind))
            errors.Add("Vyber druh oznámení.");
        if (errors.Count > 0)
            return errors;

        await using (var db = await dbFactory.CreateDbContextAsync(cancellationToken))
        {
            var row = await db.Announcements.SingleOrDefaultAsync(a => a.Id == Announcement.SingletonId, cancellationToken);
            if (row is null)
            {
                row = new Announcement { Title = title, Text = text };
                db.Announcements.Add(row);
            }

            row.Kind = edit.Kind;
            row.Title = title;
            row.Text = text;
            row.PinnedAtUtc = time.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(cancellationToken);
        }

        Changed?.Invoke();

        if (edit.NotifyPlayers)
            notifier.NotifyAllPlayersInBackground(new NotificationMessage(title, Shorten(text), "/", "announcement"));
        return errors;
    }

    /// <summary>Takes the announcement down. Nothing happens when there is none.</summary>
    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        await using (var db = await dbFactory.CreateDbContextAsync(cancellationToken))
        {
            if (await db.Announcements.Where(a => a.Id == Announcement.SingletonId).ExecuteDeleteAsync(cancellationToken) == 0)
                return;
        }

        Changed?.Invoke();
    }

    // Notifications (a push especially) are short: the full text is on the main page.
    private static string Shorten(string text)
    {
        var oneLine = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return oneLine.Length <= 180 ? oneLine : oneLine[..177].TrimEnd() + "…";
    }
}
