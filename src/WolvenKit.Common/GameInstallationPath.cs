using System;
using System.IO;

namespace WolvenKit.Common;

public static class GameInstallationPath
{
    public static DirectoryInfo? GetRoot(FileInfo executable)
    {
        var directory = executable.Directory;
        if (directory is { Name: "MacOS", Parent: { Name: "Contents", Parent: { } bundle } } &&
            bundle.Extension.Equals(".app", StringComparison.OrdinalIgnoreCase))
        {
            return bundle.Parent;
        }

        return directory?.Parent?.Parent;
    }

    public static string GetArchiveDirectory(string root)
    {
        var archive = Path.Combine(root, "archive");
        var pc = Path.Combine(archive, "pc");
        var mac = Path.Combine(archive, "Mac");
        return Directory.Exists(Path.Combine(mac, "content")) && !Directory.Exists(Path.Combine(pc, "content"))
            ? mac
            : pc;
    }
}
