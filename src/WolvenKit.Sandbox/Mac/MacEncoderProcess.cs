using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using WolvenKit.Application;

namespace WolvenKit.Sandbox.Mac;

[SupportedOSPlatform("macos")]
public sealed class MacEncoderProcess
{
    private readonly string executable;
    private readonly string supervisor;
    private readonly byte[] expectedDigest;

    public MacEncoderProcess(string executable, string supervisor, byte[] expectedDigest)
    {
        this.executable = Path.GetFullPath(executable);
        this.supervisor = Path.GetFullPath(supervisor);
        this.expectedDigest = expectedDigest.ToArray();
    }

    public event Action<SandboxSessionInfo>? Started;

    public async Task<T> ExchangeAsync<T>(byte[] header, ReadOnlyMemory<byte> input,
        Func<Stream, Task<T>> read, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        foreach (var path in new[] { executable, supervisor })
        {
            for (string? part = path; part is not null; part = Path.GetDirectoryName(part))
                if (File.GetAttributes(part).HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException("An encoder deployment path is a symbolic link.");
            _ = MacProcessInspection.IdentifyRegularFile(path);
        }
        var identity = MacProcessInspection.IdentifyRegularFile(executable);
        using (var image = File.OpenRead(executable))
            if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(image), expectedDigest))
                throw new IOException("The encoder deployment hash does not match.");

        var pathLiteral = "\"" + executable.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        var profile = $"(version 1)(deny default)(allow file-read-metadata)" +
            $"(allow file-read-data file-map-executable (literal {pathLiteral}) (subpath \"/System\") (subpath \"/usr/lib\"))" +
            "(allow file-read-data (literal \"/\") (literal \"/dev/null\") (literal \"/dev/urandom\") (literal \"/dev/random\"))" +
            $"(allow process-exec (literal {pathLiteral}))(allow mach-lookup)(allow sysctl-read)(allow signal (target self))";
        var info = new ProcessStartInfo("/usr/bin/sandbox-exec") { WorkingDirectory = Path.GetDirectoryName(executable)! };
        info.Environment.Clear();
        foreach (var value in new[] { "-p", profile, executable, "--ipc", "1" })
            info.ArgumentList.Add(value);

        var process = MacSupervisorProcess.Start(supervisor, info);
        var ready = false;
        try
        {
            var child = await process.Ready.WaitAsync(token).ConfigureAwait(false);
            ready = true;
            await using var session = new MacSandboxSession(process, child);
            while (MacProcessInspection.ExecutablePath(child.Pid) != executable)
            {
                token.ThrowIfCancellationRequested();
                if (session.Completion.IsCompleted || !MacProcessInspection.IsOwnedWorker(child, process.Pid))
                    throw new IOException("The encoder exited before startup was confirmed.");
                await Task.Delay(5, token).ConfigureAwait(false);
            }
            if (MacProcessInspection.IdentifyRegularFile(executable) != identity)
                throw new IOException("Encoder identity changed at startup.");

            Started?.Invoke(session.Info);

            // macOS supervisor owns synchronous pipe handles. Use separate background
            // readers and writers so pipe backpressure cannot serialize the exchange.
            var response = Task.Run(() => read(session.Output));
            var send = Task.Run(async () =>
            {
                using var stream = session.Input;
                await stream.WriteAsync(header).ConfigureAwait(false);
                await stream.WriteAsync(input).ConfigureAwait(false);
            });
            var budget = MonitorAsync(session, token);
            try
            {
                var pending = new List<Task> { send, response, session.Completion, budget };
                while (pending.Count != 0)
                {
                    var finished = await Task.WhenAny(pending).WaitAsync(token).ConfigureAwait(false);
                    await finished.ConfigureAwait(false);
                    pending.Remove(finished);
                    if (finished == session.Completion && session.Completion.Result.ExitCode != 0)
                        throw new IOException($"Encoder exited with code {session.Completion.Result.ExitCode}.");
                }
                token.ThrowIfCancellationRequested();
                return response.Result;
            }
            finally
            {
                await session.TerminateAsync(CancellationToken.None).ConfigureAwait(false);
                try { await Task.WhenAll(send, response, budget).ConfigureAwait(false); }
                catch (Exception) { /* The exchange already surfaces the first failure. */ }
            }
        }
        finally
        {
            if (!ready)
            {
                await process.DisposeFailedStartupAsync().ConfigureAwait(false);
                if (process.Ready.IsFaulted) _ = process.Ready.Exception;
            }
        }
    }

    private static async Task MonitorAsync(MacSandboxSession session, CancellationToken token)
    {
        while (!session.Completion.IsCompleted)
        {
            await Task.Delay(100, token).ConfigureAwait(false);
            if (session.Completion.IsCompleted) return;
            WorkerResourceUsage usage;
            try { usage = await session.ReadResourceUsageAsync(token).ConfigureAwait(false); }
            catch (WorkerSandboxException) when (session.Completion.IsCompleted) { return; }
            if (!usage.IsComplete)
            {
                if (session.Completion.IsCompleted) return;
                // Identity can disappear just before the supervisor reports exit.
                await session.Completion.WaitAsync(TimeSpan.FromMilliseconds(250), token).ConfigureAwait(false);
                return;
            }
            if (usage.TreeResidentBytes > WorkerPolicy.Default.ResidentLimitBytes)
                throw new IOException("Encoder exceeded the memory budget.");
        }
    }
}
