namespace PandaHunt.Services;

/// <summary>What a task page knows about its task and the player viewing it. Handed out by TaskShell.</summary>
public sealed class TaskContext(HuntTasks tasks, HuntTaskView? huntTask, string playerId, bool isCompleted, bool isAdmin = false)
{
    /// <summary>The task linked to this page. Null only while an admin previews a page no task links to yet.</summary>
    public HuntTaskView? HuntTask { get; } = huntTask;

    public string PlayerId { get; } = playerId;

    /// <summary>An admin is looking (organisers aren't players).</summary>
    public bool IsAdmin { get; } = isAdmin;

    /// <summary>
    /// A try-out: an admin is looking, or no task is linked to the page yet. Pages that keep progress or give points
    /// should then keep everything in memory only.
    /// </summary>
    public bool IsPreview => IsAdmin || HuntTask is null;

    /// <summary>Has this player already finished the task?</summary>
    public bool IsCompleted { get; private set; } = isCompleted;

    /// <summary>Call when the player solves the task: their tile on /lov gets the checkmark.</summary>
    public async Task CompleteAsync()
    {
        if (HuntTask is null || IsCompleted)
            return;

        await tasks.MarkCompletedAsync(HuntTask.Id, PlayerId);
        IsCompleted = true;
    }
}
