#if WK_ENCODER_IPC_VALIDATION
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using WolvenKit.Application;
using WolvenKit.Core.Compression;
using WolvenKit.RED4.Archive.IO;
using WolvenKit.RED4.Types;
using WolvenKit.Sandbox;
using WolvenKit.Sandbox.Mac;

namespace WolvenKit.Desktop.MacEncoding;

[SupportedOSPlatform("macos")]
internal static class EncoderValidation
{
    internal static async Task RunAsync(string archive, string inputDirectory, string scratch, string fixtures,
        CancellationToken token)
    {
        var root = AppContext.BaseDirectory;
        var launcher = new ObservedReadLauncher();
        await using var worker = new WorkerClient(
            DeploymentValidator.CreateCurrent(Path.Combine(root, "worker", "WolvenKit.Worker.dll")), launcher);
        var before = await worker.QueryAsync(archive, new(Limit: 1), token);
        var readerSession = launcher.Current ?? throw new IOException("Missing read session.");
        var readerPid = readerSession.Info.HostWorkerProcessId;

        EncoderCommands.InstallWriterDecoder();
        var encoder = EncoderCommands.CreateClient();
        var bytes = new byte[EncoderClient.MaxInput];
        for (var i = 0; i < bytes.Length; i++) bytes[i] = (byte)(i % 127);
        var packed = await encoder.EncodeAsync(bytes, 6, token);
        var plain = new byte[bytes.Length];
        Require(KrakenNative.Decompress(packed, plain) == bytes.Length && bytes.SequenceEqual(plain), "4 MiB encode/decode");
        await ExpectAsync<ArgumentOutOfRangeException>(
            () => encoder.EncodeAsync(new byte[EncoderClient.MaxInput + 1], 6, token), "oversize input");

        var fault = Fixture("crash", fixtures, TimeSpan.FromSeconds(15), out var crashed);
        await ExpectAsync<IOException>(() => fault.EncodeAsync(bytes, 4, token), "encoder signal");
        Require(crashed() is { } crashedChild && IsGone(crashedChild), "encoder and supervisor reaped after signal");
        var after = await worker.QueryAsync(archive, new(Limit: 1), token);
        Require(launcher.Starts == 1 && ReferenceEquals(readerSession, launcher.Current) &&
            !readerSession.Completion.IsCompleted && before.MatchCount == after.MatchCount,
            $"same archive read session pid={readerPid} after encoder crash");

        foreach (var mode in new[] { "truncated", "trailing", "length", "status", "version", "exit", "rejected" })
        {
            var fixture = Fixture(mode, fixtures, TimeSpan.FromSeconds(10), out var child);
            if (mode == "rejected")
                await ExpectAsync<EncoderRejectedException>(() => fixture.EncodeAsync(bytes, 4, token), mode);
            else if (mode is "trailing" or "length" or "status" or "version")
                await ExpectAsync<InvalidDataException>(() => fixture.EncodeAsync(bytes, 4, token), mode);
            else
                await ExpectAsync<IOException>(() => fixture.EncodeAsync(bytes, 4, token), mode);
            Require(child() is { } failedChild && IsGone(failedChild), $"cleanup after {mode}");
        }

        var noisy = Fixture("stderr", fixtures, TimeSpan.FromSeconds(10), out var noisyChild);
        Require((await noisy.EncodeAsync(bytes, 4, token)).SequenceEqual(new byte[] { 42 }) &&
            noisyChild() is { } finished && IsGone(finished), "4 MiB stdin with 512 KiB stderr backpressure");
        var hanging = Fixture("hang", fixtures, TimeSpan.FromSeconds(1), out var timedOut);
        await ExpectAsync<TimeoutException>(() => hanging.EncodeAsync(bytes, 4, token), "timeout");
        Require(timedOut() is { } timedOutChild && IsGone(timedOutChild), "cleanup after timeout");

        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(token);
        var cancelFixture = Fixture("hang", fixtures, TimeSpan.FromSeconds(10), out var cancelled);
        var pending = cancelFixture.EncodeAsync(bytes, 4, cancel.Token);
        while (cancelled() is null && !pending.IsCompleted) await Task.Delay(10, token);
        await cancel.CancelAsync();
        await ExpectAsync<OperationCanceledException>(() => pending, "cancel in-flight");
        Require(cancelled() is { } cancelledChild && IsGone(cancelledChild), "cleanup after cancellation");

        Directory.CreateDirectory(scratch);
        var destination = Path.Combine(scratch, "output.archive");
        var broken = new WriterOperations(fault);
        await ExpectAsync<IOException>(() => broken.BuildArchiveAsync(inputDirectory, destination, token),
            "failed writer with new destination");
        Require(!File.Exists(destination), "no new file on failure");
        var old = new byte[] { 1, 2, 3, 4 };
        await File.WriteAllBytesAsync(destination, old, token);
        await ExpectAsync<IOException>(() => broken.BuildArchiveAsync(inputDirectory, destination, token),
            "failed writer replacing destination");
        var preserved = await File.ReadAllBytesAsync(destination, token);
        Require(old.SequenceEqual(preserved), "existing file preserved");

        var writers = new WriterOperations(encoder);
        await writers.BuildArchiveAsync(inputDirectory, destination, token);
        CheckArchive(destination, inputDirectory);
        var newDestination = Path.Combine(scratch, "new.archive");
        await writers.BuildArchiveAsync(inputDirectory, newDestination, token);
        CheckArchive(newDestination, inputDirectory);
        foreach (var input in Directory.GetFiles(inputDirectory).Order())
        {
            var output = Path.Combine(scratch, Path.GetFileName(input));
            await writers.RewriteCr2wAsync(input, output, token);
            Require(File.ReadAllBytes(input).SequenceEqual(File.ReadAllBytes(output)), $"CR2W bytes {Path.GetFileName(input)}");
        }
        Require(!Directory.EnumerateFiles(scratch, ".wk-*.tmp").Any(), "temporary outputs cleaned");
    }

    private static void CheckArchive(string path, string inputDirectory)
    {
        Require(new ArchiveReader().ReadArchive(path, new NumericHashService(), out var archive) ==
            EFileReadErrorCodes.NoError, "original Reader opened published archive");
        using (archive)
        {
            var inputs = Directory.GetFiles(inputDirectory);
            Require(archive.Index.FileEntries.Count == inputs.Length, "archive entry count");
            foreach (var input in inputs)
            {
                using var decoded = new MemoryStream();
                archive.CopyFileToStream(decoded, ulong.Parse(Path.GetFileNameWithoutExtension(input)), false);
                Require(File.ReadAllBytes(input).SequenceEqual(decoded.ToArray()), $"archive payload {Path.GetFileName(input)}");
            }
            Console.WriteLine($"PASS archive segments={archive.Index.FileSegments.Count}");
        }
    }

    private static EncoderClient Fixture(string mode, string root, TimeSpan timeout,
        out Func<SandboxSessionInfo?> session)
    {
        var file = Path.Combine(root, mode);
        var process = new MacEncoderProcess(file, Path.Combine(AppContext.BaseDirectory, "wk-macos-supervisor"),
            SHA256.HashData(File.ReadAllBytes(file)));
        SandboxSessionInfo? info = null;
        process.Started += started => Volatile.Write(ref info, started);
        session = () => Volatile.Read(ref info);
        return new EncoderClient(process, timeout);
    }

    private static bool IsGone(SandboxSessionInfo info) => IsGone(info.HostWorkerProcessId) && IsGone(info.SupervisorProcessId);

    private static bool IsGone(int pid)
    {
        try { using var process = Process.GetProcessById(pid); return process.HasExited; }
        catch (ArgumentException) { return true; }
    }

    private static async Task ExpectAsync<T>(Func<Task> action, string message) where T : Exception
    {
        try { await action(); }
        catch (T) { Console.WriteLine($"PASS {message}"); return; }
        throw new IOException($"Expected {typeof(T).Name}: {message}");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new IOException(message);
        Console.WriteLine($"PASS {message}");
    }

    private sealed class ObservedReadLauncher : IWorkerSandboxLauncher
    {
        private readonly IWorkerSandboxLauncher launcher = SandboxPlatformFactory.CreateCurrent();
        internal IWorkerSandboxSession? Current { get; private set; }
        internal int Starts { get; private set; }
        public async ValueTask<IWorkerSandboxSession> StartAsync(WorkerSandboxRequest request, CancellationToken token)
        {
            Current = await launcher.StartAsync(request, token);
            Starts++;
            return Current;
        }
    }
}
#endif
