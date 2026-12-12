using System.Text.Json;
using FlipModel.Core;
using FlipModel.Tweaks;

namespace FlipModel.Flip;

/// <summary>
/// Administrator variants of apply/restore. They run inside the elevated child process,
/// where HKLM is writable, and write the same state file the UI then reloads.
/// </summary>
public static class FlipTasks
{
    public const string ApplyAllUsers = "flip_apply_all_users";
    public const string RevertAllUsers = "flip_revert_all_users";
    public const string DeleteAllUsers = "flip_delete_all_values";

    public static void Register()
    {
        TaskCatalog.Register(ApplyAllUsers, "Apply flip flags and all-user compatibility flags", true, RunApply);
        TaskCatalog.Register(RevertAllUsers, "Restore flip flags and all-user compatibility flags", true, RunRevert);
        TaskCatalog.Register(DeleteAllUsers, "Delete all FlipModel values", true, RunDelete);
    }

    private static string? Value(TaskContext ctx, string key)
        => ctx.Payload.TryGetValue(key, out var value) ? value : null;

    private static List<string> ReadPaths(TaskContext ctx)
    {
        try
        {
            return JsonSerializer.Deserialize<List<string>>(Value(ctx, "paths") ?? "[]") ?? new List<string>();
        }
        catch
        {
            return new List<string>();
        }
    }

    private static Task RunApply(TaskContext ctx)
    {
        FlipStore.Load();
        var paths = ReadPaths(ctx);
        if (paths.Count == 0)
        {
            ctx.Add(new TweakResult("All users", "Flip and compatibility flags", "No executables were passed to the elevated task.", false));
            return Task.CompletedTask;
        }

        var mode = FlipModes.ById(Value(ctx, "mode") ?? "") ?? FlipModes.ById("indep") ?? FlipModes.All[0];
        var flags = int.TryParse(Value(ctx, "flags"), out var parsed) ? parsed : mode.Flags ?? 0x11;
        var fso = Value(ctx, "fso") == "1";
        var dpi = Value(ctx, "dpi") == "1";
        var allUsers = Value(ctx, "allUsers") == "1";

        var result = FlipEngine.ApplyAsync(paths, mode, flags, fso, dpi, ctx.Log, allUsers).GetAwaiter().GetResult();
        ctx.Add(new TweakResult("All users", "Flip and compatibility flags", result.Message, result.Failed == 0));
        return Task.CompletedTask;
    }

    private static Task RunDelete(TaskContext ctx)
    {
        FlipStore.Load();
        var paths = ReadPaths(ctx);
        if (paths.Count == 0)
        {
            ctx.Add(new TweakResult("All users", "Delete all values", "No executables were passed to the elevated task.", false));
            return Task.CompletedTask;
        }

        var result = FlipEngine.DeleteAll(paths, ctx.Log);
        ctx.Add(new TweakResult("All users", "Delete all values", result.Message, result.Failed == 0));
        return Task.CompletedTask;
    }

    private static Task RunRevert(TaskContext ctx)
    {
        FlipStore.Load();
        var paths = ReadPaths(ctx);
        if (paths.Count == 0)
        {
            ctx.Add(new TweakResult("All users", "Restore", "No executables were passed to the elevated task.", false));
            return Task.CompletedTask;
        }

        var result = FlipEngine.Revert(paths, ctx.Log);
        ctx.Add(new TweakResult("All users", "Restore", result.Message, result.Failed == 0));
        return Task.CompletedTask;
    }
}
