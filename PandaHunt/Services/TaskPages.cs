using System.Reflection;
using Microsoft.AspNetCore.Components;

namespace PandaHunt.Services;

/// <summary>One task page of the app: where it is, what it is called and what type of task it is.</summary>
public sealed record TaskPageInfo(string Route, string Name, string TypeKey);

/// <summary>
/// The task pages that exist in the app: every routable component in Components/Pages/Tasks, named by its
/// <see cref="TaskPageAttribute"/>. The admin page offers these when linking a month's task to its page.
/// </summary>
public static class TaskPages
{
    private const string Namespace = "PandaHunt.Components.Pages.Tasks";

    /// <summary>The catalog, by name. A page without the attribute is listed under its address, as an unknown type.</summary>
    public static IReadOnlyList<TaskPageInfo> All { get; } = typeof(TaskPages).Assembly.GetTypes()
        .Where(t => t.Namespace == Namespace && typeof(IComponent).IsAssignableFrom(t))
        .SelectMany(t =>
        {
            var info = t.GetCustomAttribute<TaskPageAttribute>();
            return t.GetCustomAttributes<RouteAttribute>()
                .Where(r => !r.Template.Contains('{'))
                .Select(r => new TaskPageInfo(r.Template, info?.Name ?? r.Template, info?.Type ?? TaskTypes.Unknown.Key));
        })
        .OrderBy(page => page.Name, StringComparer.CurrentCultureIgnoreCase)
        .ToList();

    public static IReadOnlyList<string> Routes => All.Select(page => page.Route).ToList();

    /// <summary>The catalog entry whose address is this link, or null (no link, an external one, or a page that doesn't exist).</summary>
    public static TaskPageInfo? Find(string? link) => All.FirstOrDefault(page => SameLink(page.Route, link));

    public static bool IsExternal(string link) =>
        link.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
        || link.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

    /// <summary>Trims, adds the leading "/" to local paths and drops a trailing one. Empty → null.</summary>
    public static string? Normalize(string? link)
    {
        link = link?.Trim();
        if (string.IsNullOrEmpty(link))
            return null;
        if (IsExternal(link))
            return link;
        link = "/" + link.Trim('/');
        return link;
    }

    public static bool SameLink(string? a, string? b) =>
        a is not null && b is not null && string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);

    public static bool Exists(string? link) => Routes.Any(route => SameLink(route, link));
}
