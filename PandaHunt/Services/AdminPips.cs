namespace PandaHunt.Services;

/// <summary>
/// The notes of the floating admin-preview pip. Several components of one page can have a note (the task page and the puzzle
/// frame inside it); they all go into the one pip in the layout, so pips never pile up on each other. One per browser circuit.
/// </summary>
public sealed class AdminPips
{
    private readonly Dictionary<object, string> notes = [];

    /// <summary>Raised when the notes changed.</summary>
    public event Action? Changed;

    public IReadOnlyList<string> Notes => notes.Values.ToList();

    public void Set(object owner, string text)
    {
        if (notes.TryGetValue(owner, out var old) && old == text)
            return;

        notes[owner] = text;
        Changed?.Invoke();
    }

    public void Remove(object owner)
    {
        if (notes.Remove(owner))
            Changed?.Invoke();
    }
}
