namespace PandaHunt.Services;

/// <summary>
/// Puts a task page into the catalog of tasks (Administrace → Úkoly): its own name and the type it is, so the admin can pick
/// "Ethel" instead of remembering an address. Put it on every page in Components/Pages/Tasks, next to the @page line:
/// <c>@attribute [TaskPage("Ethel", "web")]</c> (the type is a <see cref="TaskTypes"/> key).
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class TaskPageAttribute(string name, string type) : Attribute
{
    public string Name { get; } = name;

    public string Type { get; } = type;
}
