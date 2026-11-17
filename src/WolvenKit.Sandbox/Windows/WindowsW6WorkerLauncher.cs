using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using WolvenKit.Application;
using static WolvenKit.Sandbox.Windows.WindowsArchiveStaging;
using static WolvenKit.Sandbox.Windows.WindowsSandboxNative;

namespace WolvenKit.Sandbox.Windows;

[SupportedOSPlatform("windows")]
internal sealed class WindowsW6WorkerLauncher(byte[] workerManifest) : IWorkerSandboxLauncher
{
    public ValueTask<IWorkerSandboxSession> StartAsync(WorkerSandboxRequest request, CancellationToken token) =>
        new(Task.Run(() => StartCoreAsync(request, token), token));

    private async Task<IWorkerSandboxSession> StartCoreAsync(WorkerSandboxRequest request, CancellationToken token)
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64)
            throw new WorkerSandboxException(SandboxFailureReason.UnsupportedPlatform, "W6 requires Windows x64.");
        DeploymentValidator.Validate(request, selfContainedWindows: true);
        var selection = ValidateW4SourcePath(request.Archive.CanonicalPath);
        await using var source = OpenW4Source(selection);
        var before = ReadW4FileStamp(source, selection);

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!Path.IsPathFullyQualified(local) || local.StartsWith(@"\\", StringComparison.Ordinal) ||
            new DriveInfo(Path.GetPathRoot(local)!).DriveType != DriveType.Fixed)
            throw DeploymentValidator.Invalid("W6 requires a private staging directory on a local fixed drive.");
        WindowsVerifiedPayload.RequirePlainPath(local);
        var profile = $"WolvenKit.W6.{Guid.NewGuid():N}";
        var result = CreateAppContainerProfile(profile, profile, "WolvenKit W6 diagnostic Worker", IntPtr.Zero, 0, out var sid);
        if (result < 0)
            throw new WorkerSandboxException(SandboxFailureReason.SetupFailed,
                $"CreateAppContainerProfile failed (HRESULT 0x{result:X8}).");

        DirectoryInfo? root = null;
        try
        {
            var identity = new SecurityIdentifier(sid);
            var acl = new DirectorySecurity();
            acl.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            using var owner = WindowsIdentity.GetCurrent();
            var ownerSid = owner.User ?? throw DeploymentValidator.Invalid("Could not identify the current Windows user.");
            var inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            acl.AddAccessRule(new FileSystemAccessRule(ownerSid, FileSystemRights.FullControl, inherit,
                PropagationFlags.None, AccessControlType.Allow));
            acl.AddAccessRule(new FileSystemAccessRule(identity, FileSystemRights.Traverse, AccessControlType.Allow));
            root = new DirectoryInfo(Path.Combine(local, $"wk-w6-{Guid.NewGuid():N}"));
            root.Create(acl);
            var runtime = root.CreateSubdirectory("runtime");
            using var manifest = new MemoryStream(workerManifest, writable: false);
            WindowsVerifiedPayload.Copy(manifest, request.Deployment.WorkerRoot, runtime.FullName, token);
            Grant(runtime, identity, FileSystemRights.ReadAndExecute, inherit);

            var data = root.CreateSubdirectory("input");
            Grant(data, identity, FileSystemRights.Traverse, InheritanceFlags.None);
            var archiveName = Path.GetFileName(selection);
            var staged = Path.Combine(data.FullName, archiveName);
            var digest = await StageW4ArchiveAsync(source, staged, identity, token).ConfigureAwait(false);
            var image = Path.Combine(runtime.FullName, "WolvenKit.Worker.exe");
            Console.Error.WriteLine($"W6_INPUT file={archiveName} bytes={before.Bytes} sha256={digest}");
            return WindowsAppContainerLauncher.StartStandardDiagnostic(image, sid, $"\"{staged}\"", request.Policy,
                token, detachedDiagnostic: true, activeProcessLimit: 1, observeSuspended: (job, pid) =>
                {
                    var members = WindowsAppContainerSession.ReadJobPids(job);
                    if (members is not [var member] || member != pid)
                        throw new WorkerSandboxException(SandboxFailureReason.AccountingUnavailable,
                            "The suspended W6 Worker is not the sole owned Job member.");
                    Console.Error.WriteLine($"W6_WORKER pid={pid} backend=windows-appcontainer sid={identity.Value} capabilities=0 handles=stdio job=owned");
                }, cleanup: async () =>
                {
                    try
                    {
                        using var deadline = new CancellationTokenSource(request.Policy.OperationTimeout);
                        await using var reopened = OpenW4Source(ValidateW4SourcePath(selection));
                        var after = ReadW4FileStamp(reopened, selection);
                        var hash = Convert.ToHexString(await SHA256.HashDataAsync(reopened, deadline.Token).ConfigureAwait(false));
                        if (before != after || digest != hash)
                            throw new IOException("The selected archive changed during the W6 Worker session.");
                        Console.Error.WriteLine($"W6_SOURCE_UNCHANGED file={archiveName} sha256={hash}");
                    }
                    finally
                    {
                        DeleteStaging(root, profile);
                    }
                });
        }
        catch
        {
            DeleteStaging(root, profile);
            throw;
        }
        finally
        {
            FreeSid(sid);
        }
    }

    private static void Grant(DirectoryInfo directory, SecurityIdentifier sid, FileSystemRights rights, InheritanceFlags inherit)
    {
        var acl = directory.GetAccessControl();
        acl.AddAccessRule(new FileSystemAccessRule(sid, rights, inherit, PropagationFlags.None, AccessControlType.Allow));
        directory.SetAccessControl(acl);
    }

    private static void DeleteStaging(DirectoryInfo? root, string profile)
    {
        try
        {
            if (root is not null && Directory.Exists(root.FullName))
                root.Delete(recursive: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new WorkerSandboxException(SandboxFailureReason.CleanupFailed, "Could not remove W6 staging.", error);
        }
        finally
        {
            var result = DeleteAppContainerProfile(profile);
            if (result < 0)
                throw new WorkerSandboxException(SandboxFailureReason.CleanupFailed,
                    $"DeleteAppContainerProfile failed (HRESULT 0x{result:X8}).");
        }
        Console.Error.WriteLine("W6_STAGING_CLEAN");
    }
}
