using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace FlipModel.Core;

public static class ElevationHost
{
    public static int Run(string requestPath)
    {
        StreamWriter? writer = null;
        try
        {
            // The log path comes from the request file's own name, never from its contents.
            writer = new StreamWriter(new FileStream(Elevation.LogPathFor(requestPath), FileMode.Append, FileAccess.Write, FileShare.ReadWrite), System.Text.Encoding.UTF8) { AutoFlush = true };
            var request = JsonSerializer.Deserialize<ElevatedRequest>(File.ReadAllText(requestPath))
                ?? throw new InvalidOperationException("The task request was empty.");
            var def = TaskCatalog.Get(request.TaskId) ?? throw new InvalidOperationException("Unknown task: " + request.TaskId);

            if (!string.IsNullOrWhiteSpace(request.DataDir)
                && Path.IsPathFullyQualified(request.DataDir)
                && Path.GetFileName(request.DataDir.TrimEnd('\\')).Equals("FlipModel", StringComparison.OrdinalIgnoreCase))
                Paths.DataDir = request.DataDir;
            if (!string.IsNullOrWhiteSpace(request.UserSid)
                && Registry.Users.OpenSubKey(request.UserSid, true) is { } userHive)
            {
                RegistryUtil.CurrentUser = userHive;
                using var me = System.Security.Principal.WindowsIdentity.GetCurrent();
                RegistryUtil.CurrentUserIsCaller = string.Equals(me.User?.Value, request.UserSid, StringComparison.OrdinalIgnoreCase);
            }

            var writerLocal = writer;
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
            writer.WriteLine(ok ? Elevation.OkMarker : Elevation.FailMarker);
            return ok ? 0 : 1;
        }
        catch (Exception ex)
        {
            try { writer?.WriteLine("Failed: " + ex.Message); writer?.WriteLine(Elevation.FailMarker); } catch { }
            return 1;
        }
        finally
        {
            try { writer?.Dispose(); } catch { }
        }
    }
}
