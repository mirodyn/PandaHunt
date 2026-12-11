namespace PandaHunt.Data;

/// <summary>
/// A badge shown next to a name (see Services/Badges.cs). Badges belong to a login (the profile), not to the player a team
/// shares. Only the badges that are given or found are stored (golden panda, old school, the Hall of Fame ones); the others
/// (admin, number one) follow from the game and are worked out when needed.
/// </summary>
public enum BadgeKind
{
    /// <summary>A panda in a hard hat: an organiser. Follows the admin role.</summary>
    Admin,

    /// <summary>A golden panda: won the PandaHunt in a previous year. Given by an admin.</summary>
    GoldenPanda,

    /// <summary>A golden number one: leads the leaderboard right now. Automatic.</summary>
    NumberOne,

    // The three badges players can find in the Hall of Fame (behind a picture, in a random one-hour window).
    // See Services/HallFrames.cs. They are stored in PlayerBadges like the golden panda.

    /// <summary>A bamboo shoot. Found in the Hall of Fame.</summary>
    Sprout,

    /// <summary>A magnifying glass. Found in the Hall of Fame.</summary>
    Magnifier,

    /// <summary>A golden key. Found in the Hall of Fame.</summary>
    Key,

    /// <summary>"Old School Výrostek": a dark bottle. For advanced age.</summary>
    OldSchool,

    /// <summary>"Platinové X": three platinum crosses. For taking part in the Christmas party 2026. Given by an admin or a bonus event.</summary>
    PlatinumX,

    /// <summary>"Vánoční stromek": a Christmas tree. For taking part in the Christmas party 2026. Given by an admin or a bonus event.</summary>
    ChristmasTree,
}

/// <summary>A badge a login owns. Teammates share a player but not their badges.</summary>
public class UserBadge
{
    public required string UserId { get; set; }

    public ApplicationUser? User { get; set; }

    public BadgeKind Kind { get; set; }

    public DateTime GrantedAtUtc { get; set; }

    /// <summary>Has the player already been shown the "you got a badge" popup for it?</summary>
    public bool Seen { get; set; }
}

/// <summary>A badge the player has switched off in their profile: owned, but not shown next to their name.</summary>
public class HiddenUserBadge
{
    public required string UserId { get; set; }

    public ApplicationUser? User { get; set; }

    public BadgeKind Kind { get; set; }
}

/// <summary>
/// A one-hour window in which the badge picture in the Hall of Fame gives <see cref="Kind"/>. A few of them are
/// drawn for every day the first time somebody opens that day (Services/HallFrames.cs).
/// </summary>
public class BadgeWindow
{
    public int Id { get; set; }

    public DateTime StartsAtUtc { get; set; }

    public DateTime EndsAtUtc { get; set; }

    public BadgeKind Kind { get; set; }
}