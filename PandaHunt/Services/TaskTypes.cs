using MudBlazor;

namespace PandaHunt.Services;

public sealed record TaskType(string Key, string Label, string Icon);

/// <summary>
/// Kinds of tasks, each with its own icon: the four types of the hunt (rules text in Components/Rules/TaskRules.razor)
/// plus <see cref="Unknown"/> for tasks whose type isn't chosen yet. The key is what's stored in the database,
/// so keep a key once tasks use it (changing the label or icon is always fine).
/// Icons: https://mudblazor.com/features/icons
/// </summary>
public static class TaskTypes
{
    /// <summary>Not decided yet. New tasks (and the 12 monthly ones created at start) use this.</summary>
    public static readonly TaskType Unknown = new("neznamy", "Zatím neznámý", Icons.Material.Filled.QuestionMark);

    public static readonly IReadOnlyList<TaskType> All =
    [
        Unknown,
        new("web", "Webový lov", Icons.Material.Filled.Language),
        new("venku", "Venkovní lov", Icons.Material.Filled.Hiking),
        new("hadanka", "Hádanka", Icons.Material.Filled.Psychology),
        new("minihra", "Minihra", Icons.Material.Filled.SportsEsports),
    ];

    public static bool Exists(string? key) => All.Any(t => t.Key == key);

    /// <summary>The type for a key; an unknown key (e.g. a removed type) counts as <see cref="Unknown"/>.</summary>
    public static TaskType Get(string? key) => All.FirstOrDefault(t => t.Key == key) ?? Unknown;
}
