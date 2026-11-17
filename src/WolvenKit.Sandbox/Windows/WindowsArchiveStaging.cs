using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;
using static WolvenKit.Sandbox.Windows.WindowsSandboxNative;

namespace WolvenKit.Sandbox.Windows;

[SupportedOSPlatform("windows")]
internal static class WindowsArchiveStaging
{
    private const long MaxW4ArchiveBytes = 2L * 1024 * 1024 * 1024;
    private const long W4FreeSpaceReserve = 256L * 1024 * 1024;

    internal static FileStream OpenW4Source(string path)
    {
        const uint readFileAccess = 0x80000000;
        const uint openReparsePoint = 0x00200000;
        const uint overlapped = 0x40000000;
        var handle = CreateFileW(path, readFileAccess, 1, IntPtr.Zero, 3, openReparsePoint | overlapped, IntPtr.Zero);
        try
        {
            Check(!handle.IsInvalid, "Open selected archive read-only");
            Check(ReadFileAttributes(handle, 9, out var info, 8), "Read selected archive attributes");
            if (((uint)info & (uint)(FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
                throw new InvalidDataException("The selected archive must be an ordinary file.");

            var final = new StringBuilder(path.Length + 16);
            var length = GetFinalPathNameByHandleW(handle, final, (uint)final.Capacity, 0);
            Check(length != 0, "Resolve selected archive handle");
            if (length >= final.Capacity || !string.Equals(final.ToString(), @"\\?\" + path, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The selected archive does not match the resolved handle path.");
            return new FileStream(handle, FileAccess.Read, bufferSize: 128 * 1024, isAsync: true);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    internal static string ValidateW4SourcePath(string selection)
    {
        var root = Path.GetPathRoot(selection);
        if (!Path.IsPathFullyQualified(selection) || root is not { Length: 3 } ||
            !char.IsAsciiLetter(root[0]) || root[1] != ':' || selection[root.Length..].Contains(':') ||
            !Path.GetExtension(selection).Equals(".archive", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Select one absolute local .archive path without an alternate data stream.");

        var path = Path.GetFullPath(selection);
        if (new DriveInfo(root).DriveType is not (DriveType.Fixed or DriveType.Removable))
            throw new InvalidDataException("The selected archive must be on a local drive.");
        for (var part = path; part is not null; part = Path.GetDirectoryName(part))
            if ((File.GetAttributes(part) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("The selected archive path contains a reparse point.");
        return path;
    }

    internal static async Task<string> StageW4ArchiveAsync(FileStream source, string path, SecurityIdentifier sid,
        CancellationToken token)
    {
        var length = source.Length;
        if (length <= 0 || length > MaxW4ArchiveBytes)
            throw new InvalidDataException("Select a nonempty archive up to 2 GiB.");
        var drive = new DriveInfo(Path.GetPathRoot(path)!);
        if (drive.AvailableFreeSpace < length + W4FreeSpaceReserve)
            throw new IOException("Local staging requires space for the archive plus 256 MiB.");

        using var sourceHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            bufferSize: 128 * 1024, useAsync: true))
        {
            var buffer = new byte[128 * 1024];
            long copied = 0;
            int count;
            while ((count = await source.ReadAsync(buffer, token)) != 0)
            {
                copied += count;
                if (copied > length)
                    throw new InvalidDataException("The archive grew during staging.");
                sourceHash.AppendData(buffer, 0, count);
                await target.WriteAsync(buffer.AsMemory(0, count), token);
            }
            if (copied != length)
                throw new InvalidDataException("The archive size changed during staging.");
        }

        var expected = sourceHash.GetHashAndReset();
        await using (var staged = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 128 * 1024, useAsync: true))
        {
            var stagedHash = await SHA256.HashDataAsync(staged, token);
            if (staged.Length != length || !expected.AsSpan().SequenceEqual(stagedHash))
                throw new InvalidDataException("The staged archive differs from the selected source.");
        }
        GrantW4ArchiveRead(path, sid);
        return Convert.ToHexString(expected);
    }

    internal static void GrantW4ArchiveRead(string path, SecurityIdentifier sid)
    {
        var file = new FileInfo(path);
        var acl = file.GetAccessControl();
        acl.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.Read, AccessControlType.Allow));
        file.SetAccessControl(acl);
    }

    internal static W4FileStamp ReadW4FileStamp(FileStream file, string path)
    {
        const int fileIdInfo = 18;
        Check(ReadW4FileId(file.SafeFileHandle, fileIdInfo, out var id, 24), "Read selected archive identity");
        var access = file.GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access);
        return new(id.VolumeSerial, id.Identifier, file.Length, File.GetLastWriteTimeUtc(path), access);
    }

    internal sealed record W4FileStamp(ulong VolumeSerial, Guid Identifier, long Bytes, DateTime LastWriteUtc, string Access);

    [StructLayout(LayoutKind.Sequential)]
    private struct W4FileId
    {
        internal ulong VolumeSerial;
        internal Guid Identifier;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle, StringBuilder path, uint capacity, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security,
        uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", ExactSpelling = true, SetLastError = true)]
    private static extern bool ReadFileAttributes(SafeFileHandle handle, int informationClass,
        out ulong attributes, uint size);

    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", ExactSpelling = true, SetLastError = true)]
    private static extern bool ReadW4FileId(SafeFileHandle handle, int informationClass, out W4FileId info, uint size);
}
