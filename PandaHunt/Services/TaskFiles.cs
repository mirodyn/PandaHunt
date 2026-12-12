using PandaHunt.Account;

namespace PandaHunt.Services;

/// <summary>
/// One file of a task page. <see cref="Phase"/> is the web hunt phase that has to be open to get it (0 = any time after Start).
/// For a puzzle set, <see cref="Hint"/> is the number of hints the player must have bought (0 = any time after opening it).
/// </summary>
public sealed record TaskFile(string Name, string ContentType, int Phase, string? DownloadName = null, int Hint = 0);

/// <summary>The files of one task page, kept in the TaskAssets folder (NOT in wwwroot, which anybody can read).</summary>
/// <param name="IsPuzzle">A puzzle (hádanka) page: files open by the hints bought, not by web hunt phases.</param>
/// <param name="IsPlain">A page of its own (neither web hunt nor puzzle): its files open as soon as the task is active.</param>
public sealed record TaskFileSet(string PageLink, IReadOnlyList<TaskFile> Files, bool IsPuzzle = false, bool IsPlain = false);

/// <summary>
/// Pictures, sounds and downloads that belong to a task page. They are served by <see cref="TaskFiles.MapTaskFileEndpoints"/>
/// only to a logged-in player whose task is active and who has reached the phase the file belongs to (admins always),
/// so a file can't be fetched early by guessing its address. To add a task: put its files in TaskAssets/{key}/
/// and list them here, with the page's address.
/// </summary>
public static class TaskFiles
{
    /// <summary>Key = folder name in TaskAssets and the middle part of the address (/soubory/{key}/{file}).</summary>
    public static readonly IReadOnlyDictionary<string, TaskFileSet> Sets = new Dictionary<string, TaskFileSet>
    {
        // Tasks/Ethel (page: Components/Pages/Tasks/Ethel.razor). Built by Tasks/Ethel/make-assets.py.
        ["web-1"] = new("/lov/web-1",
        [
            new("p1.jpg", "image/jpeg", 1),
            new("p2-cat.webp", "image/webp", 2),
            new("p3.png", "image/png", 3),
            new("p3.mp3", "audio/mpeg", 3, "oiiaoiia-unsuspicious.mp3"),
        ]),

        // Tasks/Zodiac (page: Components/Pages/Tasks/Zodiac.razor). The picture of hint 3 opens only once that hint is bought.
        ["hadanka-1"] = new("/lov/hadanka-1",
        [
            new("cipher.svg", "image/svg+xml", 0),
            new("cipher.png", "image/png", 0, "sifra.png"),
            new("hint.png", "image/png", 0, Hint: 3),
        ], IsPuzzle: true),

        // Tasks/Scrat (page: Components/Pages/Tasks/Scrat.razor).
        ["hadanka-2"] = new("/lov/hadanka-2",
        [
            new("hadanka-vertical.svg", "image/svg+xml", 0),
            new("hadanka-horizontal.svg", "image/svg+xml", 0),
            new("tisk.pdf", "application/pdf", 0, "tisk.pdf"),
        ], IsPuzzle: true),

        // Tasks/RunRosice (page: Components/Pages/Tasks/RunRosice.razor): the 3D model of the first stop.
        ["venku-1"] = new("/lov/venku-1",
        [
            new("zimak.glb", "model/gltf-binary", 0),
        ], IsPlain: true),
    };

    /// <summary>The address of a file, for &lt;img src&gt; and links.</summary>
    public static string Url(string set, string file) => $"/soubory/{set}/{file}";

    public static IEndpointRouteBuilder MapTaskFileEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/soubory/{set}/{file}", async (
                string set, string file, HttpContext http, HuntTasks tasks, Teams teams, WebHunt webHunt, Puzzles puzzles,
                GameSchedule schedule, IWebHostEnvironment environment) =>
            {
                if (!Sets.TryGetValue(set, out var fileSet) || fileSet.Files.FirstOrDefault(f => f.Name == file) is not { } taskFile)
                    return Results.NotFound();

                if (!http.User.IsInRole(AppRoles.Admin))
                {
                    // Same rule as the page itself (TaskShell): the task must be active, otherwise "not found".
                    var task = await tasks.FindByLinkAsync(fileSet.PageLink, http.RequestAborted);
                    var active = task is { OpensAt: { } opens } && schedule.Now >= opens && (schedule.IsHuntOpen || schedule.IsHuntOver);
                    if (task is null || !active || task.IsLocked) // locked for maintenance: no files either
                        return Results.NotFound();

                    var playerId = await teams.GetPlayerIdAsync(http.User, http.RequestAborted);
                    if (playerId is null)
                        return Results.NotFound();

                    if (fileSet.IsPlain)
                    {
                        // Nothing more to check: the task is active and the player is logged in (above).
                    }
                    else if (fileSet.IsPuzzle)
                    {
                        var puzzle = await puzzles.GetStateAsync(task.Id, playerId, http.RequestAborted);
                        if (!puzzle.Started || puzzle.HintsUsed < taskFile.Hint)
                            return Results.NotFound();
                    }
                    else
                    {
                        var state = await webHunt.GetStateAsync(task.Id, playerId, http.RequestAborted);
                        if (!state.Started || state.PhasesDone < taskFile.Phase - 1)
                            return Results.NotFound();
                    }
                }

                var path = Path.Combine(environment.ContentRootPath, "TaskAssets", set, taskFile.Name);
                if (!File.Exists(path))
                    return Results.NotFound();

                // no-cache = the browser may keep the file but must ask again each time (a cheap 304), so the check above
                // always runs: a cached copy never opens a phase for somebody else on the same browser.
                http.Response.Headers.CacheControl = "private, no-cache";
                return Results.File(path, taskFile.ContentType, taskFile.DownloadName, enableRangeProcessing: true);
            })
            .RequireAuthorization();

        return app;
    }
}
