namespace PandaHunt.Data;

/// <summary>
/// A badge shown next to a player's name (see Services/Badges.cs). Only the badges an admin gives by hand are stored
/// (<see cref="BadgeKind.GoldenPanda"/>); the other kinds follow from the game and are worked out when needed.
/// </summary>
public enum BadgeKind
{
    /// <summary>A panda in a hard hat: an organiser. Follows the admin role.</summary>
    Admin,

    /// <summary>A golden panda: won the PandaHunt in a previous year. Given by an admin.</summary>
    GoldenPanda,

    /// <summary>A golden number one: leads the leaderboard right now. Automatic.</summary>
    NumberOne,
}

/// <summary>A badge an admin gave to a player. A team shares a player, so it shares the badge.</summary>
public class PlayerBadge
{
    public required string PlayerId { get; set; }

    public Player? Player { get; set; }

    public BadgeKind Kind { get; set; }

    public DateTime GrantedAtUtc { get; set; }
}
