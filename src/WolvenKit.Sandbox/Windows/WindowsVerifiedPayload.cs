using System.Security.Cryptography;

namespace WolvenKit.Sandbox.Windows;

internal static class WindowsVerifiedPayload
{
    internal static void Copy(Stream manifest, string source, string destination, CancellationToken token)
    {
        using var reader = new StreamReader(manifest);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (reader.ReadLine() is { } line)
        {
            token.ThrowIfCancellationRequested();
            var entry = line.Split("  ", 2, StringSplitOptions.None);
            if (entry.Length != 2 || entry[0].Length != 64 || !entry[0].All(char.IsAsciiHexDigit) ||
                !seen.Add(entry[1]) || entry[1].Split('/').Any(InvalidSegment))
                throw new InvalidDataException("Invalid W6 payload manifest.");

            var relative = entry[1].Replace('/', Path.DirectorySeparatorChar);
            var input = Path.Combine(source, relative);
            RequirePlainPath(input);
            var output = Path.Combine(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            File.Copy(input, output);
            using var file = File.OpenRead(output);
            if (!Convert.ToHexString(SHA256.HashData(file)).Equals(entry[0], StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"W6 payload hash mismatch: {entry[1]}.");
        }

        if (seen.Count == 0)
            throw new InvalidDataException("The W6 payload manifest is empty.");
    }

    internal static void RequirePlainPath(string path)
    {
        var root = Path.GetPathRoot(path);
        for (var current = path; current is not null && current != root; current = Path.GetDirectoryName(current))
        {
            if (File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("W6 deployment does not allow reparse points.");
        }
    }

    private static bool InvalidSegment(string part) =>
        part.Length == 0 || part is "." or ".." || part.EndsWith('.') || part.EndsWith(' ') ||
        part.Contains('\\') || part.Contains(':') || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0;
}
