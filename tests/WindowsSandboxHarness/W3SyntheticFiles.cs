using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using WolvenKit.Application;
using WolvenKit.WindowsValidation;
using static WolvenKit.Sandbox.Windows.WindowsSandboxNative;

[SupportedOSPlatform("windows")]
internal static partial class W3Probe
{
    private const uint ReadFileAccess = 0x80000000;
    private const uint WriteFileAccess = 0x40000000;
    private const uint OpenReparsePoint = 0x00200000;
    private const uint ReparseAttribute = 0x400;

    private static async Task CheckCandidateCoreAsync(string image, DirectoryInfo root, SecurityIdentifier identity,
        IntPtr sid, bool damaged, CancellationToken token)
    {
        var source = root.CreateSubdirectory(damaged ? "damaged-source" : "known-source");
        var data = root.CreateSubdirectory(damaged ? "damaged-data" : "known-data");
        Grant(data, identity, FileSystemRights.Traverse, InheritanceFlags.None);
        foreach (var name in CoreRed4Smoke.FixtureNames)
        {
            var bytes = CoreRed4Smoke.ReadFixture(AppContext.BaseDirectory, name);
            if (damaged)
                bytes.AsSpan(0, 4).Clear();
            File.WriteAllBytes(Path.Combine(source.FullName, name), bytes);
            StageSyntheticFixture(Path.Combine(source.FullName, name), Path.Combine(data.FullName, name), identity, damaged);
        }
        await using var worker = await StartReadyAsync(image, sid, damaged ? "candidate-damaged" : "candidate-core", token);
        await FrameProtocol.WriteAsync(worker.Input, data.FullName, token).WaitAsync(token);
        var result = await FrameProtocol.ReadAsync<string>(worker.Output, token).WaitAsync(token);
        var exit = await worker.Completion.WaitAsync(token);
        if (exit.ExitCode != 0 || result is null)
        {
            Console.Error.Write(await worker.Diagnostics.WaitAsync(token));
            throw new InvalidDataException($"Core/RED4 diagnostic failed (exit 0x{exit.ExitCode:X8}).");
        }
        Console.WriteLine(result);
        await worker.TerminateAsync(token);
        Require(worker.ReadJobPids().Length == 0, "The Job retained a process after Core/RED4.");
    }

    private static void StageSyntheticFixture(string source, string destination, SecurityIdentifier sid, bool damaged = false)
    {
        var root = Path.GetPathRoot(source);
        if (root is null || root.Length != 3 || !Path.IsPathFullyQualified(source) || source[root.Length..].Contains(':'))
            throw new InvalidDataException("The synthetic source must be a local unnamed stream.");
        for (var path = source; path is not null; path = Path.GetDirectoryName(path))
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Reparse points are not allowed in synthetic source paths.");
        }

        // The broker controls the private directory and publishes only the fixed, hash-checked bytes.
        using var handle = OpenSyntheticFile(source, ReadFileAccess, 1, IntPtr.Zero, 3, OpenReparsePoint, IntPtr.Zero);
        Check(!handle.IsInvalid, "Open fixed synthetic source");
        Check(GetFileInformationByHandleEx(handle, 9, out var info, 8), "Query synthetic source attributes");
        if ((info.Attributes & ReparseAttribute) != 0)
            throw new InvalidDataException("The opened synthetic source is a reparse point.");
        using var stream = new FileStream(handle, FileAccess.Read);
        var bytes = CoreRed4Smoke.ReadFixture(stream, Path.GetFileName(source), damaged);
        using (var target = new FileStream(destination, FileMode.CreateNew, FileAccess.Write))
            target.Write(bytes);
        var file = new FileInfo(destination);
        var acl = file.GetAccessControl();
        acl.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.Read, AccessControlType.Allow));
        file.SetAccessControl(acl);
    }

    private static async Task CheckSyntheticAdsAsync(string image, DirectoryInfo root, SecurityIdentifier identity, IntPtr sid,
        CancellationToken token)
    {
        var name = CoreRed4Smoke.FixtureNames[0];
        var directory = root.CreateSubdirectory("streams");
        Grant(directory, identity, FileSystemRights.Traverse, InheritanceFlags.None);
        var source = Path.Combine(directory.FullName, name);
        File.WriteAllBytes(source, CoreRed4Smoke.ReadFixture(AppContext.BaseDirectory, name));
        var alternate = source + ":wk-synthetic";
        using (var handle = OpenSyntheticFile(alternate, WriteFileAccess, 0, IntPtr.Zero, 2, 0, IntPtr.Zero))
        {
            if (handle.IsInvalid)
                throw new ProbeBlockedException($"The fixture volume could not create an alternate stream (Win32 {Marshal.GetLastPInvokeError()}).");
            using var stream = new FileStream(handle, FileAccess.Write);
            stream.WriteByte(0x71);
        }

        Require(ReadSyntheticAccess(alternate) == "READ", "The ordinary ADS positive control failed.");
        var staged = Path.Combine(directory.FullName, "staged.archive");
        ExpectSyntheticRejection(() => StageSyntheticFixture(alternate, staged, identity), staged);
        StageSyntheticFixture(source, staged, identity);
        var status = await ProbeReadsAsync(image, sid, token, staged, alternate, staged + ":wk-synthetic");
        Require(status.SequenceEqual(["READ", "DENIED", "ABSENT"]),
            $"Unexpected unnamed stream or ADS result: {string.Join(", ", status)}.");
    }

    private static async Task CheckSyntheticReparseAsync(string image, DirectoryInfo root, SecurityIdentifier identity, IntPtr sid,
        CancellationToken token)
    {
        var name = CoreRed4Smoke.FixtureNames[0];
        var directory = root.CreateSubdirectory("reparse-target");
        File.WriteAllBytes(Path.Combine(directory.FullName, name), CoreRed4Smoke.ReadFixture(AppContext.BaseDirectory, name));
        var alias = Path.Combine(root.FullName, "reparse-alias");
        Directory.CreateDirectory(alias);
        try
        {
            CreateSyntheticJunction(alias, directory.FullName);
            var aliased = Path.Combine(alias, name);
            Require(ReadSyntheticAccess(aliased) == "READ", "The ordinary reparse positive control failed.");
            var output = Path.Combine(root.FullName, "reparse-staged.archive");
            ExpectSyntheticRejection(() => StageSyntheticFixture(aliased, output, identity), output);
            var access = await ProbeReadsAsync(image, sid, token, aliased);
            Require(access.SequenceEqual(["DENIED"]), $"Unexpected AppContainer reparse result: {string.Join(", ", access)}.");
        }
        finally { Directory.Delete(alias); }
    }

    private static void CreateSyntheticJunction(string alias, string target)
    {
        // A junction avoids requiring the symbolic-link privilege for this fixed local fixture.
        const uint fsctlSetReparsePoint = 0x000900A4;
        const uint mountPointTag = 0xA0000003;
        const uint backupSemantics = 0x02000000;
        var substituteName = Encoding.Unicode.GetBytes(@"\??\" + target);
        var printName = Encoding.Unicode.GetBytes(target);
        var printOffset = substituteName.Length + 2;
        var buffer = new byte[16 + printOffset + printName.Length + 2];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, mountPointTag);
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(4), checked((ushort)(buffer.Length - 8)));
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(10), checked((ushort)substituteName.Length));
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(12), checked((ushort)printOffset));
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(14), checked((ushort)printName.Length));
        substituteName.CopyTo(buffer, 16);
        printName.CopyTo(buffer, 16 + printOffset);

        using var junction = OpenSyntheticFile(alias, WriteFileAccess, 0, IntPtr.Zero, 3,
            OpenReparsePoint | backupSemantics, IntPtr.Zero);
        if (junction.IsInvalid)
            throw new ProbeBlockedException($"Could not open the synthetic junction directory (Win32 {Marshal.GetLastPInvokeError()}).");
        if (!DeviceIoControl(junction, fsctlSetReparsePoint, buffer, (uint)buffer.Length,
                IntPtr.Zero, 0, out _, IntPtr.Zero))
            throw new ProbeBlockedException($"The local fixture volume could not create a junction (Win32 {Marshal.GetLastPInvokeError()}).");
        Require((File.GetAttributes(alias) & FileAttributes.ReparsePoint) != 0, "The fixture did not become a reparse point.");
    }

    private static void ExpectSyntheticRejection(Action stage, string output)
    {
        try { stage(); }
        catch (InvalidDataException)
        {
            Require(!File.Exists(output), "Rejected staging left an output file.");
            return;
        }
        throw new InvalidDataException("An invalid synthetic source was staged.");
    }

    private static async Task ReportAccessAsync(string image, DirectoryInfo root, IntPtr sid, CancellationToken token)
    {
        var privateFile = Path.Combine(root.FullName, "package-review-private.txt");
        File.WriteAllText(privateFile, "synthetic");
        var candidates = new[]
        {
            ("private synthetic file", privateFile),
            ("system loader", Path.Combine(Environment.SystemDirectory, "kernel32.dll")),
            ("system console host", Path.Combine(Environment.SystemDirectory, "conhost.exe")),
            ("system desktop app", Path.Combine(Environment.SystemDirectory, "notepad.exe")),
            ("system configuration text", Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts"))
        };
        var observed = await ProbeReadsAsync(image, sid, token, candidates.Select(item => item.Item2).ToArray());
        for (var index = 0; index < candidates.Length; index++)
            Console.WriteLine($"{candidates[index].Item1}: ordinary={ReadSyntheticAccess(candidates[index].Item2)}; AppContainer={observed[index]}.");
        Require(observed[0] == "DENIED", "Standard AppContainer unexpectedly opened the private synthetic file.");
    }

    private static async Task<string[]> ProbeReadsAsync(string image, IntPtr sid, CancellationToken token, params string[] paths)
    {
        await using var worker = await StartReadyAsync(image, sid, "candidate-access", token);
        await FrameProtocol.WriteAsync(worker.Input, JsonSerializer.Serialize(paths), token).WaitAsync(token);
        var result = await FrameProtocol.ReadAsync<string[]>(worker.Output, token).WaitAsync(token);
        if ((await worker.Completion.WaitAsync(token)).ExitCode != 0 || result is null || result.Length != paths.Length)
            throw new InvalidDataException("The access probe returned incomplete observations.");
        await worker.TerminateAsync(token);
        Require(worker.ReadJobPids().Length == 0, "The Job retained a process after the access probe.");
        return result;
    }

    private static string ReadSyntheticAccess(string path)
    {
        using var handle = OpenSyntheticFile(path, ReadFileAccess, 7, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (!handle.IsInvalid)
            return "READ";
        var error = Marshal.GetLastPInvokeError();
        return error switch
        {
            2 or 3 => "ABSENT",
            5 => "DENIED",
            _ => $"Win32 {error}"
        };
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileAttributeTag
    {
        internal uint Attributes;
        internal uint Tag;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle OpenSyntheticFile(string path, uint access, uint share, IntPtr security,
        uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle file, uint controlCode, byte[] input, uint inputLength,
        IntPtr output, uint outputLength, out uint bytesReturned, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int informationClass,
        out FileAttributeTag information, uint size);
}
