using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using static WolvenKit.Projects.WindowsProjectFileAccess;

namespace WolvenKit.Projects;

[SupportedOSPlatform("windows")]
internal sealed class WindowsProjectFileSave(Action<string>? beforeWrite, Action? afterFirstWrite)
{
    internal void Save(string path, FileIdentity? sessionIdentity, string fingerprint, byte[] bytes,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (sessionIdentity is null)
            throw new IOException("The project file identity was unavailable. Reopen it before saving.");
        var root = ValidateLocalNtfsPath(path);
        var directory = Path.GetDirectoryName(path)!;
        var directories = new List<SafeFileHandle>();
        try
        {
            PinDirectories(directory, root, directories);
            // The verified object stays open with exclusive data access and without delete sharing.
            using var source = OpenFile(path, GenericRead | GenericWrite, FileShare.None);
            VerifyIdentity(source, sessionIdentity.Value);
            var security = ReadSecurity(source);
            var original = ReadBytes(source);
            VerifyHash(original, fingerprint, "Another process changed the metadata. Reopen the project before saving.");

            var backupPath = Path.Combine(directory, $".wk-{Guid.NewGuid():N}.bak");
            WriteWithBackup(path, source, sessionIdentity.Value, security, original, fingerprint, bytes, backupPath, token);
        }
        finally
        {
            foreach (var handle in directories) handle.Dispose();
        }
    }

    private void WriteWithBackup(string path, SafeFileHandle source, FileIdentity identity, byte[] security, byte[] original,
        string fingerprint, byte[] bytes, string backupPath, CancellationToken token)
    {
        using var user = WindowsIdentity.GetCurrent();
        var sid = user.User ?? throw new IOException("Could not determine the recovery file owner.");
        var expectedAcl = new RawAcl(GenericAcl.AclRevision, 1);
        expectedAcl.InsertAce(0, new CommonAce(AceFlags.None, AceQualifier.AccessAllowed,
            (int)FileSystemRights.FullControl, sid, false, null));
        var descriptor = new RawSecurityDescriptor(ControlFlags.DiscretionaryAclPresent |
            ControlFlags.DiscretionaryAclProtected, sid, null, null, expectedAcl);
        var securityBytes = new byte[descriptor.BinaryLength];
        descriptor.GetBinaryForm(securityBytes, 0);

        using var backup = CreateSecureFile(backupPath, securityBytes, GenericRead | GenericWrite | Delete, FileShare.None);
        var mutationStarted = false;
        try
        {
            var backupIdentity = GetIdentity(backup, directory: false);
            if (backupIdentity.Volume != identity.Volume)
                throw new IOException("The recovery file was created on a different volume.");
            var actual = new RawSecurityDescriptor(ReadSecurity(backup), 0);
            if (actual.Owner != sid || !actual.ControlFlags.HasFlag(ControlFlags.DiscretionaryAclProtected) ||
                actual.DiscretionaryAcl is not { } acl || !BinaryForm(expectedAcl).AsSpan().SequenceEqual(BinaryForm(acl)))
                throw new IOException("The empty recovery file does not have the required private DACL.");

            RandomAccess.Write(backup, original, 0);
            RandomAccess.FlushToDisk(backup);
            VerifyHash(ReadBytes(backup), fingerprint, "The recovery copy does not match the original.");

            beforeWrite?.Invoke(backupPath);
            VerifyIdentity(source, identity);
            VerifyName(path, identity);
            VerifyName(backupPath, backupIdentity);
            VerifySecurity(source, security);
            VerifyHash(ReadBytes(source), fingerprint, "The project changed while preparing the recovery copy.");
            token.ThrowIfCancellationRequested();

            // Cancellation is observed before this point. After it, either verify the save or retain recovery.
            mutationStarted = true;
            RandomAccess.SetLength(source, 0);
            if (afterFirstWrite is { } checkpoint)
            {
                var split = bytes.Length / 2;
                RandomAccess.Write(source, bytes.AsSpan(0, split), 0);
                checkpoint();
                RandomAccess.Write(source, bytes.AsSpan(split), split);
            }
            else
                RandomAccess.Write(source, bytes, 0);
            RandomAccess.FlushToDisk(source);
            VerifyHash(ReadBytes(source), Hash(bytes), "The saved XML does not match the prepared bytes.");
            VerifyIdentity(source, identity);
            VerifyName(path, identity);
            VerifySecurity(source, security);
        }
        catch (Exception error)
        {
            if (mutationStarted) throw new WindowsProjectRecoveryException(backupPath, error);
            try { DeleteOnClose(backup, backupPath); }
            catch (IOException cleanup) { error.Data["RecoveryCleanup"] = cleanup.Message; }
            throw;
        }

        try { DeleteOnClose(backup, backupPath); }
        catch (IOException error)
        {
            throw new IOException($"Project save was verified, but the recovery copy remained at '{backupPath}'. Reopen the project.", error);
        }
    }

    private static void VerifyIdentity(SafeFileHandle handle, FileIdentity expected)
    {
        if (GetIdentity(handle, directory: false) != expected)
            throw new IOException("The project file identity changed. Reopen the project before saving.");
    }

    private static void VerifyName(string path, FileIdentity expected)
    {
        // Attribute-only opens can validate the name without a second data handle.
        using var named = OpenFile(path, ReadAttributes, FileShare.ReadWrite | FileShare.Delete);
        VerifyIdentity(named, expected);
    }

    private static void VerifySecurity(SafeFileHandle handle, byte[] expected)
    {
        if (DescribeSecurityDifferences(expected, ReadSecurity(handle)) is { } difference)
            throw new IOException($"The project security descriptor changed. {difference}");
    }

    private static byte[] ReadBytes(SafeFileHandle handle)
    {
        var length = RandomAccess.GetLength(handle);
        if (length > ProjectStore.MaxMetadataBytes)
            throw new InvalidDataException("Project metadata exceeds 1 MiB.");
        var bytes = new byte[(int)length];
        var offset = 0;
        while (offset < bytes.Length)
        {
            var count = RandomAccess.Read(handle, bytes.AsSpan(offset), offset);
            if (count == 0) throw new EndOfStreamException("The project or recovery file ended unexpectedly.");
            offset += count;
        }
        return bytes;
    }

    private static void VerifyHash(byte[] bytes, string expected, string message)
    {
        if (!Hash(bytes).Equals(expected, StringComparison.Ordinal)) throw new IOException(message);
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}

internal sealed class WindowsProjectRecoveryException(string backupPath, Exception error)
    : IOException($"Project save could not be verified after writing began. Recover the original XML from '{backupPath}'.", error)
{
    public string BackupPath { get; } = backupPath;
}
