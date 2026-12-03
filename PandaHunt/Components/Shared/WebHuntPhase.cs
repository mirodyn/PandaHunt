namespace PandaHunt.Components.Shared;

/// <summary>
/// What WebHuntShell hands to the task page for the phase on screen: which one it is, whether the player has already
/// solved it (they may look back at a solved phase, but can't answer it again), and how to send an answer.
/// </summary>
/// <param name="Number">1..3.</param>
/// <param name="IsDone">Solved already: show the content for reference, not the answer form.</param>
/// <param name="Busy">An answer is being checked.</param>
/// <param name="Error">What was wrong with the last answer (Czech), or null.</param>
/// <param name="SubmitAsync">Sends an answer. The page's <c>Check</c> function decides if it's right (on the server).</param>
/// <param name="Points">What this phase is worth.</param>
public sealed record WebHuntPhase(int Number, bool IsDone, bool Busy, string? Error, Func<string, Task> SubmitAsync, int Points);
