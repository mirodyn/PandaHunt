using MudBlazor;

namespace PandaHunt.Components.Admin;

/// <summary>
/// What an admin list's edit dialog hands back when the admin picks one of its extra actions (who claimed it,
/// delete, ...) instead of saving. The list page does the action (it owns the confirm dialogs).
/// </summary>
public sealed record AdminRowAction(string Name)
{
    public static DialogResult Close(string name) => DialogResult.Ok(new AdminRowAction(name));
}
