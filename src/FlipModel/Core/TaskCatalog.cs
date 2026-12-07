namespace FlipModel.Core;

public sealed record TaskDefinition(string Id, string Label, bool Admin, Func<TaskContext, Task> Run);

public static class TaskCatalog
{
    private static readonly Dictionary<string, TaskDefinition> Defs = new(StringComparer.OrdinalIgnoreCase);
    private static bool _ready;

    public static void EnsureReady()
    {
        if (_ready) return;
        _ready = true;
        Tweaks.SystemTweaks.Register();
        Flip.FlipTasks.Register();
    }

    public static void Register(string id, string label, bool admin, Func<TaskContext, Task> run)
        => Defs[id] = new TaskDefinition(id, label, admin, run);

    public static TaskDefinition? Get(string id)
    {
        EnsureReady();
        return Defs.TryGetValue(id, out var def) ? def : null;
    }

    public static bool IsAdminTask(string id) => Get(id)?.Admin == true;
}
