namespace FlipModel.Views;

public sealed class TaskRequestEventArgs : EventArgs
{
    public string TaskId { get; }
    public Dictionary<string, string> Payload { get; }

    public TaskRequestEventArgs(string taskId, Dictionary<string, string>? payload = null)
    {
        TaskId = taskId;
        Payload = payload ?? new Dictionary<string, string>();
    }
}
