using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;
using WolvenKit.Application;
using static WolvenKit.Sandbox.Windows.WindowsSandboxNative;

namespace WolvenKit.Sandbox.Windows;

internal static class WindowsAppContainerLauncher
{
    internal const string DiagnosticProbeEnvironmentVariable = "WK_WINDOWS_SANDBOX_PROBE";

    [SupportedOSPlatform("windows")]
    internal static WindowsAppContainerSession StartLegacyLpacDiagnostic(string image, IntPtr sid, string childArguments,
        WorkerPolicy policy, CancellationToken token, SafeFileHandle? handleCanary = null,
        Action<SafeFileHandle, int>? observeSuspended = null, bool detachedDiagnostic = false) =>
        StartCore(image, sid, childArguments, policy, token, handleCanary, observeSuspended, standard: false, detachedDiagnostic, 8);

    [SupportedOSPlatform("windows")]
    internal static WindowsAppContainerSession StartStandardDiagnostic(string image, IntPtr sid, string childArguments,
        WorkerPolicy policy, CancellationToken token, SafeFileHandle? handleCanary = null,
        Action<SafeFileHandle, int>? observeSuspended = null, bool detachedDiagnostic = false, uint activeProcessLimit = 8,
        Func<ValueTask>? cleanup = null) =>
        StartCore(image, sid, childArguments, policy, token, handleCanary, observeSuspended, standard: true,
            detachedDiagnostic, activeProcessLimit, cleanup);

    [SupportedOSPlatform("windows")]
    private static WindowsAppContainerSession StartCore(string image, IntPtr sid, string childArguments,
        WorkerPolicy policy, CancellationToken token, SafeFileHandle? handleCanary,
        Action<SafeFileHandle, int>? observeSuspended, bool standard, bool detachedDiagnostic, uint activeProcessLimit,
        Func<ValueTask>? cleanup = null)
    {
        var model = standard ? "standard AppContainer" : "LPAC";
        token.ThrowIfCancellationRequested();
        if (activeProcessLimit is 0 or > 8)
            throw new ArgumentOutOfRangeException(nameof(activeProcessLimit));
        if (policy.ResidentLimitBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(policy));
        var job = CreateJobObjectW(IntPtr.Zero, null);
        SafeProcessHandle? process = null;
        FileStream? stdin = null, stdout = null, stderr = null;
        try
        {
            Check(!job.IsInvalid, "CreateJobObjectW");
            var limits = new JobLimits
            {
                Flags = 0x2000 | 0x200 | 0x8, // Kill on close, job commit limit, active process limit.
                JobMemory = checked((UIntPtr)(ulong)policy.ResidentLimitBytes),
                ActiveProcessLimit = activeProcessLimit
            };
            Check(SetInformationJobObject(job, 9, ref limits, (uint)Marshal.SizeOf<JobLimits>()), "SetInformationJobObject");
            using var input = new LaunchPipe(childReads: true);
            using var output = new LaunchPipe(childReads: false);
            using var error = new LaunchPipe(childReads: false);
            using var attributes = new Attributes(standard ? 3 : 4);
            attributes.Add(0x20002, new[] { input.Child.DangerousGetHandle(), output.Child.DangerousGetHandle(), error.Child.DangerousGetHandle() });
            attributes.Add(0x20009, new SecurityCapabilities { Sid = sid });
            attributes.Add(0x2000D, new[] { job.DangerousGetHandle() });
            if (!standard)
                attributes.Add(0x2000F, 1u); // Opt out of ALL APPLICATION PACKAGES.
            var startup = new StartupInfoEx
            {
                Startup = new StartupInfo
                {
                    Size = Marshal.SizeOf<StartupInfoEx>(),
                    Flags = 0x100, // STARTF_USESTDHANDLES.
                    Input = input.Child.DangerousGetHandle(),
                    Output = output.Child.DangerousGetHandle(),
                    Error = error.Child.DangerousGetHandle()
                },
                Attributes = attributes.List
            };
            var command = new StringBuilder($"\"{image}\" {childArguments}");
            var systemRoot = Path.GetDirectoryName(Environment.SystemDirectory);
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var environment = Marshal.StringToHGlobalUni(BuildEnvironment(systemRoot!, localAppData));
            try
            {
                token.ThrowIfCancellationRequested();
                const uint startupFlags = 0x00080404; // Extended startup, Unicode environment, suspended.
                const uint createNoWindow = 0x08000000;
                const uint detachedProcess = 0x00000008;
                var creationFlags = startupFlags | (detachedDiagnostic ? detachedProcess : createNoWindow);
                Check(CreateProcessW(image, command, IntPtr.Zero, IntPtr.Zero, true,
                    creationFlags, environment, Path.GetDirectoryName(image)!, ref startup, out var started),
                    $"CreateProcessW ({model} and atomic Job assignment)");
                process = new SafeProcessHandle(started.Process, ownsHandle: true);
                using var thread = new SafeFileHandle(started.Thread, ownsHandle: true);
                if (handleCanary is not null || cleanup is not null)
                {
                    if (!ChildHasHandle(process, input.Child) || !ChildHasHandle(process, output.Child) ||
                        !ChildHasHandle(process, error.Child))
                        throw new InvalidDataException("The suspended worker is missing an allowlisted IPC handle.");
                    if (handleCanary is not null && ChildHasHandle(process, handleCanary))
                        throw new InvalidDataException("The suspended worker inherited the host decoy handle.");
                    Check(GetHandleInformation(job.DangerousGetHandle(), out var jobFlags), "Query Job handle flags");
                    if ((jobFlags & 1) != 0 || ChildHasHandle(process, job, allowDifferentObject: true))
                        throw new InvalidDataException("The worker received an inheritable or inherited Job handle.");
                }
                input.Child.Dispose();
                output.Child.Dispose();
                error.Child.Dispose();
                Check(IsProcessInJob(process, job, out var member), "IsProcessInJob");
                if (!member)
                    throw new InvalidDataException("The suspended worker is outside the expected Job.");
                VerifyToken(process, sid, standard);
                observeSuspended?.Invoke(job, started.ProcessId);
                stdin = input.TakeParent(FileAccess.Write);
                stdout = output.TakeParent(FileAccess.Read);
                stderr = error.TakeParent(FileAccess.Read);
                token.ThrowIfCancellationRequested();
                var previousSuspendCount = ResumeThread(thread);
                Check(previousSuspendCount != uint.MaxValue, "ResumeThread");
                if (previousSuspendCount != 1)
                    throw new InvalidOperationException("Unexpected suspend count for the verified AppContainer worker.");
                return new WindowsAppContainerSession(job, process, started.ProcessId, stdin, stdout, stderr,
                    standard ? "windows-appcontainer" : "windows-lpac", cleanup);
            }
            finally { Marshal.FreeHGlobal(environment); }
        }
        catch (Exception error)
        {
            job.Dispose();
            using (process)
            {
                stdin?.Dispose();
                stdout?.Dispose();
                stderr?.Dispose();
                if (process is not null && WaitForSingleObject(process, 5000) != 0)
                    throw new WorkerSandboxException(SandboxFailureReason.CleanupFailed,
                        "Could not verify cleanup after a failed AppContainer launch.", error);
            }
            throw;
        }
    }

    private static bool ChildHasHandle(SafeProcessHandle process, SafeFileHandle original, bool allowDifferentObject = false)
    {
        var success = DuplicateHandle(process, original.DangerousGetHandle(), GetCurrentProcess(), out var copy,
            0, false, 2); // DUPLICATE_SAME_ACCESS.
        var error = Marshal.GetLastPInvokeError();
        using (copy)
        {
            if (!success && error == 6)
                return false;
            Check(success, "Inspect suspended worker handle with DuplicateHandle");
            var sameObject = CompareObjectHandles(original, copy);
            if (!sameObject && !allowDifferentObject)
                throw new InvalidDataException("The suspended worker handle slot contains an unexpected object.");
            return sameObject;
        }
    }

    internal static string BuildEnvironment(string systemRoot, string localAppData)
    {
        if (!Path.IsPathFullyQualified(systemRoot) && !systemRoot.Contains(':'))
            throw new ArgumentException("A system directory is required.", nameof(systemRoot));
        if (string.IsNullOrEmpty(localAppData) || systemRoot.Contains('\0') || localAppData.Contains('\0'))
            throw new ArgumentException("The AppContainer profile environment is incomplete.");
        return $"DOTNET_EnableDiagnostics=0\0LOCALAPPDATA={localAppData}\0SystemRoot={systemRoot}\0{DiagnosticProbeEnvironmentVariable}=1\0\0";
    }

    [SupportedOSPlatform("windows")]
    private static void VerifyToken(SafeProcessHandle process, IntPtr sid, bool standard)
    {
        Check(OpenProcessToken(process, 8 | 2, out var token), "OpenProcessToken");
        using (token)
        {
            if (ReadTokenInformation(token, 29, 4, Marshal.ReadInt32) != 1)
                throw new InvalidDataException("The worker token is not an AppContainer token.");
            var actual = ReadTokenInformation(token, 31, IntPtr.Size, buffer =>
            {
                var value = Marshal.ReadIntPtr(buffer);
                return value == IntPtr.Zero ? null : new SecurityIdentifier(value);
            });
            if (actual is null || !new SecurityIdentifier(sid).Equals(actual))
                throw new InvalidDataException("The worker token has the wrong AppContainer SID.");
            if (ReadTokenInformation(token, 30, 4, Marshal.ReadInt32) != 0)
                throw new InvalidDataException("The worker token has unexpected capabilities.");
            Check(DuplicateToken(token, 2, out var impersonation), "DuplicateToken");
            using (impersonation)
            {
                var ownSid = new SecurityIdentifier(sid).Value;
                if (!CheckReadAccess(impersonation, ownSid) ||
                    CheckReadAccess(impersonation, "S-1-15-2-1") != standard)
                    throw new InvalidDataException("The AppContainer token did not satisfy the expected package access controls.");
            }
        }
    }

    private static T ReadTokenInformation<T>(SafeFileHandle token, int type, int minimumSize, Func<IntPtr, T> read)
    {
        var success = GetTokenInformation(token, type, IntPtr.Zero, 0, out var size);
        Check(!success && Marshal.GetLastPInvokeError() == 122, $"Size token information class {type}");
        ValidateTokenBufferSize(size, minimumSize);
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            Check(GetTokenInformation(token, type, buffer, size, out var returned), $"Read token information class {type}");
            ValidateTokenBufferSize(returned, minimumSize);
            if (returned > size)
                throw new InvalidDataException("Token information exceeded the allocated buffer.");
            return read(buffer);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    internal static void ValidateTokenBufferSize(int size, int minimumSize)
    {
        if (size < minimumSize || size > 65536)
            throw new InvalidDataException("Token information has an invalid or excessive size.");
    }

    private static bool CheckReadAccess(SafeFileHandle token, string packageSid)
    {
        // Everyone satisfies the user-side check. The package ACE controls the restricted check.
        // The owner is SYSTEM so this probe cannot pass through the caller's implicit owner rights.
        var sddl = $"O:SYG:SYD:(A;;0x1;;;WD)(A;;0x1;;;{packageSid})";
        Check(ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl, 1, out var descriptor, out _),
            "Build AppContainer access control descriptor");
        var privileges = Marshal.AllocHGlobal(4096);
        try
        {
            var mapping = new GenericMapping { Read = 1, Write = 2, Execute = 4, All = 7 };
            uint size = 4096;
            Check(AccessCheck(descriptor, token, 1, ref mapping, privileges, ref size, out var granted, out var allowed),
                "AccessCheck (AppContainer verification)");
            return allowed && (granted & 1) == 1;
        }
        finally
        {
            Marshal.FreeHGlobal(privileges);
            LocalFree(descriptor);
        }
    }

    private sealed class Attributes : IDisposable
    {
        private readonly List<IntPtr> values = [];
        internal IntPtr List { get; }

        internal Attributes(int count)
        {
            var size = IntPtr.Zero;
            InitializeProcThreadAttributeList(IntPtr.Zero, count, 0, ref size);
            Check(size != IntPtr.Zero, "Size process attributes");
            List = Marshal.AllocHGlobal(size);
            if (!InitializeProcThreadAttributeList(List, count, 0, ref size))
            {
                var code = Marshal.GetLastPInvokeError();
                Marshal.FreeHGlobal(List);
                throw new System.ComponentModel.Win32Exception(code, $"InitializeProcThreadAttributeList failed (Win32 {code}).");
            }
        }

        internal void Add<T>(uint id, T value) where T : struct
        {
            var size = Marshal.SizeOf<T>();
            var buffer = Allocate(size);
            Marshal.StructureToPtr(value, buffer, false);
            Update(id, buffer, size);
        }

        internal void Add(uint id, IntPtr[] handles)
        {
            var size = handles.Length * IntPtr.Size;
            var buffer = Allocate(size);
            Marshal.Copy(handles, 0, buffer, handles.Length);
            Update(id, buffer, size);
        }

        private IntPtr Allocate(int size)
        {
            var buffer = Marshal.AllocHGlobal(size);
            values.Add(buffer);
            return buffer;
        }

        private void Update(uint id, IntPtr buffer, int size) =>
            Check(UpdateProcThreadAttribute(List, 0, (UIntPtr)id, buffer, (UIntPtr)size, IntPtr.Zero, IntPtr.Zero),
                $"UpdateProcThreadAttribute(0x{id:X})");

        public void Dispose()
        {
            DeleteProcThreadAttributeList(List);
            foreach (var value in values)
                Marshal.FreeHGlobal(value);
            Marshal.FreeHGlobal(List);
        }
    }

    private sealed class LaunchPipe : IDisposable
    {
        private SafeFileHandle? parent;
        internal SafeFileHandle Child { get; }

        internal LaunchPipe(bool childReads)
        {
            var attributes = new SecurityAttributes { Length = Marshal.SizeOf<SecurityAttributes>(), Inherit = 1 };
            Check(CreatePipe(out var read, out var write, ref attributes, 0), "CreatePipe");
            Child = childReads ? read : write;
            parent = childReads ? write : read;
            try { Check(SetHandleInformation(parent, 1, 0), "Clear parent pipe inheritance"); }
            catch { Dispose(); throw; }
        }

        internal FileStream TakeParent(FileAccess access)
        {
            var stream = new FileStream(parent!, access);
            parent = null;
            return stream;
        }

        public void Dispose()
        {
            parent?.Dispose();
            Child.Dispose();
        }
    }
}
