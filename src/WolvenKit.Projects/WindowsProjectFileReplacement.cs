using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using static WolvenKit.Projects.WindowsProjectFileAccess;

namespace WolvenKit.Projects;

[SupportedOSPlatform("windows")]
internal sealed class WindowsProjectFileReplacement(Action<string>? beforeWrite, Action? beforeCommit, Action<string>? trace)
{
    internal void Replace(string path, string fingerprint, byte[] bytes, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var root = ValidateLocalNtfsPath(path);
        var directory = Path.GetDirectoryName(path)!;
        var directories = new List<SafeFileHandle>();
        var staging = Path.Combine(directory, $".wk-{Guid.NewGuid():N}.tmp");
        var backup = Path.Combine(directory, $".wk-{Guid.NewGuid():N}.bak");
        FileIdentity? stagedIdentity = null;
        var committed = false;
        Exception? failure = null;
        try
        {
            PinDirectories(directory, root, directories);
            using var source = OpenFile(path, GenericRead, FileShare.Read | FileShare.Delete);
            var original = GetIdentity(source, directory: false);
            var security = ReadSecurity(source);
            using var input = new FileStream(source, FileAccess.Read);
            VerifyFingerprint(input, fingerprint);

            var originalDescriptor = new RawSecurityDescriptor(security, 0);
            if (originalDescriptor.DiscretionaryAcl is null)
                throw new IOException("A missing or null source DACL is incompatible with project replacement.");
            var protectDacl = originalDescriptor.ControlFlags.HasFlag(ControlFlags.DiscretionaryAclProtected);
            var payloadFingerprint = Convert.ToHexString(SHA256.HashData(bytes));
            using (var stage = CreateSecureFile(staging, security, GenericWrite | ReadControl | (protectDacl ? WriteDac : 0), FileShare.Read))
            {
                stagedIdentity = GetIdentity(stage, directory: false);
                if (stagedIdentity.Value.Volume != original.Volume)
                    throw new IOException("Staging was created on a different volume.");
                VerifyNewStagingSecurity(stage, security, originalDescriptor, protectDacl);
                beforeWrite?.Invoke(staging);
                token.ThrowIfCancellationRequested();
                using var output = new FileStream(stage, FileAccess.Write);
                output.Write(bytes);
                output.Flush(flushToDisk: true);
            }

            beforeCommit?.Invoke();
            using (var current = OpenFile(path, GenericRead, FileShare.Read | FileShare.Delete))
            {
                VerifyObject(current, original, security, "Project before replacement");
                VerifyFingerprint(input, fingerprint);
            }
            using (var stage = OpenFile(staging, GenericRead, FileShare.Read))
            {
                VerifyObject(stage, stagedIdentity.Value, security, "Staging before replacement");
                using var stagedInput = new FileStream(stage, FileAccess.Read);
                VerifyFingerprint(stagedInput, payloadFingerprint);
            }
            token.ThrowIfCancellationRequested();
            if (!ReplaceFile(path, staging, backup, 0, IntPtr.Zero, IntPtr.Zero))
                throw ReplacementError(Marshal.GetLastPInvokeError(), path, backup);

            try
            {
                var publishedFailure = CheckReplacementFile(path, stagedIdentity.Value, security, payloadFingerprint, "Published project");
                var backupFailure = CheckReplacementFile(backup, original, security, fingerprint, "Recovery backup");
                if (publishedFailure is not null || backupFailure is not null)
                    throw new IOException(string.Join(" | ", new[] { publishedFailure, backupFailure }.OfType<string>()));
            }
            catch (IOException ex)
            {
                throw new IOException($"The replacement could not be verified. Original recovery path: '{backup}'. {ex.Message}", ex);
            }
            committed = true;
            input.Dispose(); // Release the old file before removing its backup name.
            try { DeleteIfOwned(backup, original); }
            catch (IOException ex) { throw new IOException($"The project was replaced, but recovery cleanup failed at '{backup}'. Reopen the project.", ex); }
        }
        catch (Exception ex)
        {
            failure = ex;
            throw;
        }
        finally
        {
            try
            {
                if (!committed && stagedIdentity is { } id) DeleteIfOwned(staging, id);
            }
            catch (IOException cleanup) when (failure is not null)
            {
                failure.Data["StagingCleanup"] = cleanup.Message;
            }
            finally
            {
                foreach (var handle in directories) handle.Dispose();
            }
        }
    }

    private void VerifyNewStagingSecurity(SafeFileHandle stage, byte[] expected,
        RawSecurityDescriptor descriptor, bool protectDacl)
    {
        var created = ReadSecurity(stage);
        var initial = DescribeSecurityDifferences(expected, created);
        if (initial is null) return;

        trace?.Invoke($"Empty staging before correction: {initial}");
        var actual = new RawSecurityDescriptor(created, 0);
        var protectionDiffers = !actual.ControlFlags.HasFlag(ControlFlags.DiscretionaryAclProtected);
        var acl = BinaryForm(descriptor.DiscretionaryAcl!);
        var acesDiffer = actual.DiscretionaryAcl is null || !acl.AsSpan().SequenceEqual(BinaryForm(actual.DiscretionaryAcl));
        if (!protectDacl || (!protectionDiffers && !acesDiffer))
            throw new IOException($"Empty staging descriptor differs from the source. {initial}");

        // Apply the source's protected DACL to the empty file before writing any project bytes.
        const uint daclSecurityInformation = 4, protectedDaclSecurityInformation = 0x80000000;
        const int fileObject = 1;
        var error = SetSecurityInfo(stage, fileObject, daclSecurityInformation | protectedDaclSecurityInformation,
            IntPtr.Zero, IntPtr.Zero, acl, IntPtr.Zero);
        if (error != 0)
            throw NativeError($"Could not apply the protected DACL to empty staging. Initial differences: {initial}", (int)error);

        var remaining = DescribeSecurityDifferences(expected, ReadSecurity(stage));
        if (remaining is not null)
            throw new IOException($"Empty staging descriptor still differs after applying the protected DACL. Initial: {initial}. After: {remaining}");
        trace?.Invoke("The protected DACL on empty staging now matches the source.");
    }

    private static void VerifyObject(SafeFileHandle handle, FileIdentity expected, byte[] security, string role)
    {
        var actual = GetIdentity(handle, directory: false);
        var identity = actual == expected ? null : $"File identity expected {expected}, actual {actual}.";
        var descriptor = DescribeSecurityDifferences(security, ReadSecurity(handle));
        if (identity is not null || descriptor is not null)
            throw new IOException($"{role}: {identity} {descriptor}".TrimEnd());
    }

    private static string? CheckReplacementFile(string path, FileIdentity identity, byte[] security,
        string fingerprint, string role)
    {
        try
        {
            using var handle = OpenFile(path, GenericRead, FileShare.Read | FileShare.Delete);
            var actual = GetIdentity(handle, directory: false);
            var descriptor = DescribeSecurityDifferences(security, ReadSecurity(handle));
            if (actual != identity)
                return $"{role}: file identity expected {identity}, actual {actual}. {descriptor}".TrimEnd();

            using var stream = new FileStream(handle, FileAccess.Read);
            try { VerifyFingerprint(stream, fingerprint); }
            catch (IOException error) { return $"{role}: content verification failed. {error.Message} {descriptor}".TrimEnd(); }
            return descriptor is null ? null : $"{role}: SHA-256 matches. {descriptor}";
        }
        catch (IOException error) { return $"{role} verification failed. {error.Message}"; }
    }

    private static void VerifyFingerprint(FileStream stream, string fingerprint)
    {
        stream.Position = 0;
        var length = stream.Length;
        if (length > ProjectStore.MaxMetadataBytes)
            throw new InvalidDataException("Project metadata exceeds 1 MiB.");
        var bytes = new byte[(int)length];
        stream.ReadExactly(bytes);
        if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(fingerprint, StringComparison.Ordinal))
            throw new IOException("Another process changed the metadata. Reopen the project before saving.");
    }

    private static IOException ReplacementError(int error, string original, string backup) => error switch
    {
        1177 => NativeError($"Replacement moved the original. Recover it from '{backup}'", error),
        1175 or 1176 => NativeError($"Replacement refused. Check '{original}' and recovery path '{backup}'", error),
        _ => NativeError("Windows could not replace the project", error)
    };

    [DllImport("kernel32.dll", EntryPoint = "ReplaceFileW", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReplaceFile(string replaced, string replacement, string backup, uint flags, IntPtr exclude, IntPtr reserved);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern uint SetSecurityInfo(SafeFileHandle handle, int objectType, uint securityInformation,
        IntPtr owner, IntPtr group, byte[] dacl, IntPtr sacl);

}
