using System.IO;
using System.Text.Json;

namespace FlipModel.Core;

public static class ElevationHost
{
    public static int Run(string requestPath)
    {
        ElevatedRequest? request = null;
        StreamWriter? writer = null;
        try
        {
            request = JsonSerializer.Deserialize<ElevatedRequest>(File.ReadAllText(requestPath));
            if (request is null || string.IsNullOrWhiteSpace(request.LogPath)) return 2;
            writer = new StreamWriter(new FileStream(request.LogPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite), System.Text.Encoding.UTF8) { AutoFlush = true };
            var writerLocal = writer;
            var def = TaskCatalog.Get(request.TaskId) ?? throw new InvalidOperationException("Unknown task: " + request.TaskId);
            var ctx = new TaskContext
            {
                TaskId = request.TaskId,
                Payload = request.Payload,
                Elevated = true,
                Cancellation = CancellationToken.None,
                Write = line => writerLocal.WriteLine(line)
            };
            ctx.Log("Running with administrator rights.");
            def.Run(ctx).GetAwaiter().GetResult();
            var ok = ctx.Results.Count == 0 || ctx.Results.All(r => r.Ok);
            writer.WriteLine(ok ? "__FLIPMODEL_OK__" : "__FLIPMODEL_FAIL__");
            return ok ? 0 : 1;
        }
        catch (Exception ex)
        {
            try { writer?.WriteLine("Failed: " + ex.Message); writer?.WriteLine("__FLIPMODEL_FAIL__"); } catch { }
            return 1;
        }
        finally
        {
            try { writer?.Dispose(); } catch { }
        }
    }
}
