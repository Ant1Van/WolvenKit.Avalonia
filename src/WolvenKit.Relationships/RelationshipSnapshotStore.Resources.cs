using System.IO.Compression;
using System.Security.Cryptography;

namespace WolvenKit.Relationships;

public sealed partial class RelationshipSnapshotStore
{
    public async Task InstallResourcesAsync(HttpClient client, ResourcesKarkDecoder decoder,
        Action<string>? progress, CancellationToken token)
    {
        progress?.Invoke("Downloading and verifying WolvenKit Resources…");
        var zip = await DownloadPublishedAsync(client, token);
        await ImportResourceFileAsync(zip, decoder, progress, token);
    }

    public async Task ImportResourceFileAsync(string path, ResourcesKarkDecoder decoder,
        Action<string>? progress, CancellationToken token)
    {
        EnsureRoot();
        var extension = Path.GetExtension(path);
        if (extension.Equals(".db", StringComparison.OrdinalIgnoreCase))
        {
            await ImportPublishedAsync(path, token);
            return;
        }
        var id = Guid.NewGuid().ToString("N");
        var kark = Path.Combine(root, id + ".kark");
        var raw = Path.Combine(root, id + ".raw");
        try
        {
            var source = path;
            if (extension.Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, FileOptions.Asynchronous);
                if (input.Length != PublishedZipBytes ||
                    Convert.ToHexString(await SHA256.HashDataAsync(input, token)) != PublishedZipSha)
                    throw new InvalidDataException("The Resources ZIP does not match the verified release.");
                input.Position = 0;
                using var archive = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
                if (archive.Entries.Count != 1 || archive.Entries[0].FullName != "red.kark" ||
                    archive.Entries[0].Length != ResourcesKarkDecoder.KarkBytes)
                    throw new InvalidDataException("Unexpected Resources ZIP entries.");
                await using var data = archive.Entries[0].Open();
                await CopyAndCheckAsync(data, kark, ResourcesKarkDecoder.KarkBytes, ResourcesKarkDecoder.KarkSha, token);
                source = kark;
            }
            if (source != kark)
            {
                await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, FileOptions.Asynchronous);
                await CopyAndCheckAsync(input, kark, ResourcesKarkDecoder.KarkBytes, ResourcesKarkDecoder.KarkSha, token);
            }
            progress?.Invoke("Decoding verified red.kark into a staged database…");
            await decoder.DecodeAsync(kark, raw, token);
            progress?.Invoke("Verifying SQLite and preparing the reverse index…");
            await ImportPublishedAsync(raw, token);
            progress?.Invoke("WolvenKit Resources installed. Historical coverage is available offline.");
        }
        finally
        {
            TryRemove(kark);
            TryRemove(raw);
        }
    }
}
