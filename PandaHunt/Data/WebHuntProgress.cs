namespace PandaHunt.Data;

/// <summary>
/// One player's run through a web hunt task (three phases, see Services/WebHunt.cs): when they first saw the rules,
/// when they pressed Start (server time; the stars go to the fastest runs, counted from here) and when they
/// finished each phase. A team shares a player, so it shares the run.
/// </summary>
public class WebHuntProgress
{
    public int TaskId { get; set; }

    public HuntTask? Task { get; set; }

    public required string PlayerId { get; set; }

    public Player? Player { get; set; }

    /// <summary>The player has seen (and closed) the rules popup of this task.</summary>
    public DateTime? RulesSeenAtUtc { get; set; }

    /// <summary>When the player pressed Start. Null = hasn't started, so they see no task content yet.</summary>
    public DateTime? StartedAtUtc { get; set; }

    public DateTime? Phase1DoneAtUtc { get; set; }

    public DateTime? Phase2DoneAtUtc { get; set; }

    /// <summary>The last phase: the run is over and the time is final.</summary>
    public DateTime? Phase3DoneAtUtc { get; set; }

    /// <summary>Wrong answers over the whole run (for the organisers' curiosity, and stars if it ever matters).</summary>
    public int WrongAnswers { get; set; }
}
