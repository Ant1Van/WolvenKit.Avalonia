#if WK_ENCODER_IPC
using System.Runtime.Versioning;
using System.Text;
using WolvenKit.Common.Services;
using WolvenKit.Core.Compression;
using WolvenKit.RED4.Archive.IO;
using WolvenKit.RED4.Types;

namespace WolvenKit.Desktop.MacEncoding;

[SupportedOSPlatform("macos")]
internal sealed class WriterOperations(IKrakenEncoder encoder)
{
    internal Task RewriteCr2wAsync(string input, string destination, CancellationToken token)
    {
        if (string.Equals(Path.GetFullPath(input), Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose a separate destination for CR2W output.");
        return WriteAsync(destination, output =>
        {
            using var source = File.OpenRead(input);
            using var reader = new CR2WReader(source);
            reader.ParsingError += TypeGlobal.OnParsingError;
            if (reader.ReadFile(out var file, true) != EFileReadErrorCodes.NoError || file is null)
                throw new InvalidDataException("Could not read the CR2W input.");
            using (file)
            using (var writer = new CR2WWriter(output, Encoding.UTF8, leaveOpen: true))
                writer.WriteFile(file);
        }, token);
    }

    internal Task BuildArchiveAsync(string inputDirectory, string destination, CancellationToken token)
    {
        var input = Path.GetFullPath(inputDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (Path.GetFullPath(destination).StartsWith(input, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose an archive destination outside the input directory.");
        return WriteAsync(destination, output =>
        {
            if (!new ArchiveWriter(new NumericHashService(), new WolvenKit.SerilogWrapper())
                    .WriteArchive(new DirectoryInfo(inputDirectory), output))
                throw new InvalidDataException("The archive writer rejected the input.");
        }, token);
    }

    private Task WriteAsync(string destination, Action<FileStream> write, CancellationToken token) =>
        Task.Run(() =>
        {
            var prior = KrakenNative.Encoder.Value;
            KrakenNative.Encoder.Value = (input, output, level) =>
            {
                token.ThrowIfCancellationRequested();
                var payload = encoder.EncodeAsync(input, level, token).GetAwaiter().GetResult();
                token.ThrowIfCancellationRequested();
                if (payload.Length == 0 || payload.Length > output.Length)
                    throw new InvalidDataException("The encoded payload exceeds the Core output capacity.");
                payload.CopyTo(output, 0);
                return payload.Length;
            };
            try { Publish(destination, write, token); }
            finally { KrakenNative.Encoder.Value = prior; }
        }, token);

    internal static void Publish(string destination, Action<FileStream> write, CancellationToken token)
    {
        destination = Path.GetFullPath(destination);
        // Reject symlink components and archive destinations in the local game install.
        var game = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Library/Application Support/Steam/steamapps/common/Cyberpunk 2077");
        if (destination.StartsWith(game + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Writing inside the game installation is forbidden.");
        for (string? path = destination; path is not null; path = Path.GetDirectoryName(path))
            if (new FileInfo(path).LinkTarget is not null ||
                (Directory.Exists(path) && new DirectoryInfo(path).LinkTarget is not null))
                throw new IOException("Symbolic links are not permitted in the destination path.");

        var temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".wk-{Guid.NewGuid():N}.tmp");
        var created = false;
        try
        {
            token.ThrowIfCancellationRequested();
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                created = true;
                write(output);
                output.Flush(flushToDisk: true);
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: true);
        }
        finally { if (created) File.Delete(temporary); }
    }
}

internal sealed class NumericHashService : IHashService
{
    public Task Loaded => Task.CompletedTask;
    public void Load() { }
    public bool Contains(ulong key, bool checkUserHashes = true) => false;
    public string? Get(ulong key) => null;
    public IEnumerable<ulong> GetAllHashes() => [];
    public IEnumerable<ulong> GetMissingHashes() => [];
    public string? GetGuessedExtension(ulong key) => null;
}
#endif
