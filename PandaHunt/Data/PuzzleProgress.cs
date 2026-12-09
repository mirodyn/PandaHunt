namespace PandaHunt.Data;

/// <summary>
/// One player's run at a puzzle ("hádanka", see Services/Puzzles.cs): when they first saw the rules, when they pressed Start (the time for the stars is
/// counted from here), how many hints they bought, how many wrong answers they gave and when they solved it.
/// A team shares a player, so it shares the run.
/// </summary>
public class PuzzleProgress
{
    public int TaskId { get; set; }

    public HuntTask? Task { get; set; }

    public required string PlayerId { get; set; }

    public Player? Player { get; set; }

    /// <summary>When the rules popup was first closed; until then it pops up by itself on every visit.</summary>
    public DateTime? RulesSeenAtUtc { get; set; }

    /// <summary>Null until the player presses Start (the row exists from the first look at the rules).</summary>
    public DateTime? StartedAtUtc { get; set; }

    /// <summary>Hints bought so far (0..3). They open in order, so this also says which ones.</summary>
    public int HintsUsed { get; set; }

    public int WrongAnswers { get; set; }

    /// <summary>Null until solved.</summary>
    public DateTime? SolvedAtUtc { get; set; }
}
