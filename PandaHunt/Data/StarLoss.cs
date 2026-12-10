namespace PandaHunt.Data;

/// <summary>
/// A star a player lost or that got worse (gold became silver...): someone took it over, or the ranking changed. It is kept until the player has
/// been shown the "you lost a star" popup, so they learn about it on their next visit even if they missed the notification.
/// </summary>
public class StarLoss
{
    public int Id { get; set; }

    public required string PlayerId { get; set; }

    public Player? Player { get; set; }

    public int TaskId { get; set; }

    public HuntTask? Task { get; set; }

    /// <summary>The star they had.</summary>
    public StarColor Color { get; set; }

    /// <summary>The star they have now instead (a lower colour); null = none left.</summary>
    public StarColor? NewColor { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    /// <summary>Has the player already been shown the popup?</summary>
    public bool Seen { get; set; }
}
