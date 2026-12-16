using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml;
using System.Xml.Linq;
using WolvenKit.Core.Extensions;

namespace WolvenKit.App.Helpers;

public static class Commonfunctions
{
    /// <summary>
    /// Deletes a non-empty directory.
    /// </summary>
    public static void DeleteDirectory(string targetDir)
    {
        var files = Directory.GetFiles(targetDir);
        var dirs = Directory.GetDirectories(targetDir);

        foreach (var file in files)
        {
            File.SetAttributes(file, FileAttributes.Normal);
            File.Delete(file);
        }

        foreach (var dir in dirs)
        {
            DeleteDirectory(dir);
        }

        Directory.Delete(targetDir, false);
    }

    /// <summary>
    /// Deletes files and folders in given folder.
    /// </summary>
    public static void DeleteFilesAndFoldersRecursively(string targetDir)
    {
        foreach (var file in Directory.EnumerateFiles(targetDir))
        {
            File.Delete(file);
        }

        foreach (var subDir in Directory.GetDirectories(targetDir))
        {
            DeleteFilesAndFoldersRecursively(subDir);
        }

        Thread.Sleep(1);
        Directory.Delete(targetDir);
    }

    /// <summary>
    /// Copies the contents of a directory.
    /// </summary>
    public static List<XElement> DirectoryCopy(string sourceDirName, string destDirName, bool copySubDirs)
    {
        var ret = new List<XElement>();
        var dir = new DirectoryInfo(sourceDirName);
        var dirs = dir.GetDirectories();

        if (!dir.Exists)
        {
            throw new DirectoryNotFoundException("Source directory does not exist or could not be found: " + sourceDirName);
        }

        if (!Directory.Exists(destDirName))
        {
            Directory.CreateDirectory(destDirName);
        }

        foreach (var file in dir.GetFiles())
        {
            var temppath = Path.Combine(destDirName, file.Name);
            ret.Add(new XElement("file", temppath));
            file.CopyTo(temppath, true);
        }

        if (copySubDirs)
        {
            foreach (var subdir in dirs)
            {
                var temppath = Path.Combine(destDirName, subdir.Name);
                if (Directory.GetFiles(subdir.FullName, "*", SearchOption.AllDirectories).Any())
                {
                    ret.Add(new XElement("Directory", new XAttribute("Path", temppath), DirectoryCopy(subdir.FullName, temppath, copySubDirs)));
                }
            }
        }

        return ret;
    }

    /// <summary>
    /// Moves a directory's contents to another directory.
    /// </summary>
    public static void DirectoryMove(string sourcePath, string destinationPath)
    {
        var oi = new DirectoryInfo(sourcePath);
        var newdir = Path.Combine(oi.Parent.NotNull().FullName, oi.Name + "_old");
        oi.MoveTo(newdir);
        foreach (var dirPath in Directory.GetDirectories(newdir, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(dirPath.Replace(newdir, destinationPath));
        }

        foreach (var newPath in Directory.GetFiles(newdir, "*.*", SearchOption.AllDirectories))
        {
            File.Move(newPath, newPath.Replace(newdir, destinationPath));
        }

        DeleteDirectory(newdir);
    }

    /// <summary>
    /// Gets relative path from absolute path.
    /// </summary>
    public static string GetRelativePath(string filespec, string folder)
    {
        var pathUri = new Uri(filespec);
        if (!folder.EndsWith(Path.DirectorySeparatorChar.ToString()))
        {
            folder += Path.DirectorySeparatorChar;
        }

        var folderUri = new Uri(folder);
        return Uri.UnescapeDataString(folderUri.MakeRelativeUri(pathUri).ToString().Replace('/', Path.DirectorySeparatorChar));
    }

    /// <summary>
    /// Opens a terminal / shell at the given location.
    /// </summary>
    public static void OpenConsoleAtPath(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        if (OperatingSystem.IsWindows())
        {
            using var process = Process.Start(new ProcessStartInfo("cmd.exe")
            {
                UseShellExecute = false,
                WorkingDirectory = path
            });
            process?.WaitForExit();
        }
        else if (OperatingSystem.IsMacOS())
        {
            Process.Start(new ProcessStartInfo("open", $"-a Terminal \"{path}\"") { UseShellExecute = false });
        }
        else
        {
            Process.Start(new ProcessStartInfo("xdg-open", $"\"{path}\"") { UseShellExecute = false });
        }
    }

    /// <summary>
    /// Reveals the given file in the OS file manager (Finder / Explorer / xdg-open).
    /// </summary>
    public static void ShowFileInExplorer(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        if (OperatingSystem.IsMacOS())
        {
            Process.Start(new ProcessStartInfo("open") { ArgumentList = { "-R", path }, UseShellExecute = false });
        }
        else if (OperatingSystem.IsWindows())
        {
            Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { $"/select,\"{path}\"" }, UseShellExecute = false });
        }
        else
        {
            var parent = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
            {
                Process.Start(new ProcessStartInfo("xdg-open") { ArgumentList = { parent }, UseShellExecute = false });
            }
        }
    }

    /// <summary>
    /// Opens the given folder in the OS file manager (Finder / Explorer / xdg-open).
    /// </summary>
    public static void ShowFolderInExplorer(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        if (OperatingSystem.IsMacOS())
        {
            Process.Start(new ProcessStartInfo("open") { ArgumentList = { path }, UseShellExecute = false });
        }
        else if (OperatingSystem.IsWindows())
        {
            Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { path }, UseShellExecute = false });
        }
        else
        {
            Process.Start(new ProcessStartInfo("xdg-open") { ArgumentList = { path }, UseShellExecute = false });
        }
    }

    /// <summary>
    /// Converts an XDocument to a byte array.
    /// </summary>
    public static byte[] XDocToByteArray(XDocument xdoc)
    {
        using var ms = new MemoryStream();
        var xws = new XmlWriterSettings
        {
            OmitXmlDeclaration = true,
            Indent = true
        };

        using (var xw = XmlWriter.Create(ms, xws))
        {
            xdoc.WriteTo(xw);
        }

        return ms.ToArray();
    }
}
