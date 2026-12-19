using System;
using System.IO;
using System.Linq;
using WolvenKit.Common.Services;
using WolvenKit.Core.Interfaces;
using WolvenKit.RED4.Archive.IO;
using WolvenKit.RED4.Types;

namespace WolvenKit.Desktop.Services;

public static class ProjectPackHelper
{
    public static Type[] GetConcreteSubtypes(Type baseType)
    {
        var assembly = typeof(RedBaseClass).Assembly;
        return assembly.GetTypes()
            .Where(t => !t.IsAbstract && !t.IsInterface && baseType.IsAssignableFrom(t))
            .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static (string? ArchivePath, int ResourceFilesCopied) PackProjectToDirectory(
        string projectRootPath,
        string modName,
        IHashService hashService,
        ILoggerService logger)
    {
        var modDir = Path.Combine(projectRootPath, "source", "archive");
        var resourcesDir = Path.Combine(projectRootPath, "source", "resources");
        var packedRoot = Path.Combine(projectRootPath, "packed");
        var hasArchiveFiles = Directory.Exists(modDir) && Directory.EnumerateFiles(modDir, "*", SearchOption.AllDirectories).Any();
        var hasResourceFiles = Directory.Exists(resourcesDir) && Directory.EnumerateFiles(resourcesDir, "*", SearchOption.AllDirectories).Any();

        if (!hasArchiveFiles && !hasResourceFiles)
        {
            throw new InvalidOperationException("No files in source/archive or source/resources to pack.");
        }

        string? archivePath = null;
        if (hasArchiveFiles)
        {
            var packedModDir = Path.Combine(packedRoot, "archive", "pc", "mod");
            Directory.CreateDirectory(packedModDir);
            archivePath = Path.Combine(packedModDir, modName + ".archive");
            var writer = new ArchiveWriter(hashService, logger);
            using var fs = new FileStream(archivePath, FileMode.Create, FileAccess.Write, FileShare.None);
            if (!writer.WriteArchive(new DirectoryInfo(modDir), fs))
            {
                throw new IOException("ArchiveWriter failed to pack the mod.");
            }
        }

        var copiedResources = 0;
        if (hasResourceFiles)
        {
            foreach (var srcFile in Directory.EnumerateFiles(resourcesDir, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(resourcesDir, srcFile);
                var dstFile = Path.Combine(packedRoot, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dstFile)!);
                File.Copy(srcFile, dstFile, overwrite: true);
                copiedResources++;
            }
        }

        return (archivePath, copiedResources);
    }

    public static int InstallPackedToGame(string packedRoot, string gameRoot)
    {
        if (!Directory.Exists(packedRoot))
        {
            return 0;
        }

        var isMacArchiveLayout = Directory.Exists(Path.Combine(gameRoot, "archive", "Mac"));
        var installed = 0;
        foreach (var srcFile in Directory.EnumerateFiles(packedRoot, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(packedRoot, srcFile);
            if (isMacArchiveLayout)
            {
                var normalized = rel.Replace('\\', '/');
                if (normalized.StartsWith("archive/pc/mod/", StringComparison.OrdinalIgnoreCase))
                {
                    rel = Path.Combine("archive", "Mac", "mod", normalized["archive/pc/mod/".Length..]);
                }
            }

            var dstFile = Path.Combine(gameRoot, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dstFile)!);
            File.Copy(srcFile, dstFile, overwrite: true);
            installed++;
        }

        return installed;
    }
}
