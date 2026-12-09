namespace PandaHunt.Data;

/// <summary>What kind of announcement it is: decides its icon and colour (see Services/Announcements.cs).</summary>
public enum AnnouncementKind
{
    Info,
    Tip,
    Warning,
    Maintenance,
    News,
}

/// <summary>
/// The message an admin pins to the main page, above the message board. There is at most one (Id = 1);
/// pinning another one replaces it. Shown to everybody who is logged in until an admin takes it down.
/// </summary>
public class Announcement
{
    public const int SingletonId = 1;
    public const int MaxTitleLength = 80;
    public const int MaxTextLength = 1000;

    public int Id { get; set; } = SingletonId;

    public AnnouncementKind Kind { get; set; }

    public required string Title { get; set; }

    /// <summary>Plain text; line breaks are kept.</summary>
    public required string Text { get; set; }

    public DateTime PinnedAtUtc { get; set; }
}
