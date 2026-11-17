using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace WolvenKit.Sandbox.Windows;

internal static class WindowsSandboxNative
{
    private const string Kernel = "kernel32.dll";
    private const string Security = "advapi32.dll";

    internal static void Check(bool success, string operation)
    {
        if (!success)
        {
            var error = Marshal.GetLastPInvokeError();
            throw new Win32Exception(error, $"{operation} failed (Win32 {error}).");
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SecurityAttributes
    {
        internal int Length;
        internal IntPtr Descriptor;
        internal int Inherit;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SecurityCapabilities
    {
        internal IntPtr Sid;
        internal IntPtr Capabilities;
        internal int Count;
        internal int Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct StartupInfo
    {
        internal int Size;
        internal IntPtr Reserved, Desktop, Title;
        internal int X, Y, XSize, YSize, XCountChars, YCountChars, Fill, Flags;
        internal short ShowWindow, ReservedCount;
        internal IntPtr ReservedBytes, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct StartupInfoEx
    {
        internal StartupInfo Startup;
        internal IntPtr Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ProcessInformation
    {
        internal IntPtr Process, Thread;
        internal int ProcessId, ThreadId;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct JobLimits
    {
        internal long ProcessTime, JobTime;
        internal uint Flags;
        internal UIntPtr MinWorkingSet, MaxWorkingSet;
        internal uint ActiveProcessLimit;
        internal UIntPtr Affinity;
        internal uint PriorityClass, SchedulingClass;
        internal ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes;
        internal UIntPtr ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct JobAccounting
    {
        internal long UserTime, KernelTime, PeriodUserTime, PeriodKernelTime;
        internal uint PageFaults, TotalProcesses, ActiveProcesses, TerminatedProcesses;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct ProcessEntry
    {
        internal uint Size, Usage, ProcessId;
        internal UIntPtr DefaultHeapId;
        internal uint ModuleId, Threads, ParentProcessId;
        internal int Priority;
        internal uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        internal string Image;
    }

    [DllImport("userenv.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern int CreateAppContainerProfile(string name, string displayName, string description,
        IntPtr capabilities, int count, out IntPtr sid);

    [DllImport("userenv.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern int DeleteAppContainerProfile(string name);

    [DllImport(Security, ExactSpelling = true)]
    internal static extern IntPtr FreeSid(IntPtr sid);

    [DllImport(Kernel, SetLastError = true, ExactSpelling = true)]
    internal static extern bool CreatePipe(out SafeFileHandle read, out SafeFileHandle write,
        ref SecurityAttributes attributes, int size);

    [DllImport(Kernel, SetLastError = true, ExactSpelling = true)]
    internal static extern bool SetHandleInformation(SafeFileHandle handle, uint mask, uint flags);

    [DllImport(Kernel, ExactSpelling = true)]
    internal static extern IntPtr GetCurrentProcess();

    [DllImport(Kernel, SetLastError = true, ExactSpelling = true)]
    internal static extern bool DuplicateHandle(SafeProcessHandle source, IntPtr sourceHandle, IntPtr target,
        out SafeFileHandle duplicate, uint access, bool inherit, uint options);

    [DllImport("kernelbase.dll", ExactSpelling = true)]
    internal static extern bool CompareObjectHandles(SafeFileHandle first, SafeFileHandle second);

    [DllImport(Kernel, SetLastError = true, ExactSpelling = true)]
    internal static extern bool GetHandleInformation(IntPtr handle, out uint flags);

    [DllImport(Kernel, SetLastError = true, ExactSpelling = true)]
    internal static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);

    [DllImport(Kernel, SetLastError = true, ExactSpelling = true)]
    internal static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, UIntPtr attribute, IntPtr value,
        UIntPtr size, IntPtr previousValue, IntPtr returnSize);

    [DllImport(Kernel, ExactSpelling = true)]
    internal static extern void DeleteProcThreadAttributeList(IntPtr list);

    [DllImport(Kernel, CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    internal static extern bool CreateProcessW(string image, StringBuilder command, IntPtr processAttributes,
        IntPtr threadAttributes, bool inherit, uint flags, IntPtr environment, string directory,
        ref StartupInfoEx startup, out ProcessInformation result);

    [DllImport(Kernel, CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    internal static extern SafeFileHandle CreateJobObjectW(IntPtr attributes, string? name);

    [DllImport(Kernel, SetLastError = true, ExactSpelling = true)]
    internal static extern bool SetInformationJobObject(SafeFileHandle job, int type, ref JobLimits limits, uint size);

    [DllImport(Kernel, SetLastError = true, ExactSpelling = true)]
    internal static extern bool QueryInformationJobObject(SafeFileHandle job, int type, IntPtr buffer, uint size,
        out uint returned);

    [DllImport(Kernel, EntryPoint = "QueryInformationJobObject", SetLastError = true, ExactSpelling = true)]
    internal static extern bool QueryJobLimits(SafeFileHandle job, int type, out JobLimits limits, uint size, out uint returned);

    [DllImport(Kernel, EntryPoint = "QueryInformationJobObject", SetLastError = true, ExactSpelling = true)]
    internal static extern bool QueryJobAccounting(SafeFileHandle job, int type, out JobAccounting accounting, uint size,
        out uint returned);

    [DllImport(Kernel, SetLastError = true, ExactSpelling = true)]
    internal static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);

    [DllImport(Kernel, SetLastError = true, ExactSpelling = true)]
    internal static extern bool IsProcessInJob(SafeProcessHandle process, SafeFileHandle job, out bool result);

    [DllImport(Kernel, SetLastError = true, ExactSpelling = true)]
    internal static extern uint ResumeThread(SafeFileHandle thread);

    [DllImport(Kernel, SetLastError = true, ExactSpelling = true)]
    internal static extern bool TerminateJobObject(SafeFileHandle job, uint code);

    [DllImport(Kernel, SetLastError = true, ExactSpelling = true)]
    internal static extern uint WaitForSingleObject(SafeProcessHandle handle, uint milliseconds);

    [DllImport(Kernel, SetLastError = true, ExactSpelling = true)]
    internal static extern bool GetExitCodeProcess(SafeProcessHandle process, out uint code);

    [StructLayout(LayoutKind.Sequential)]
    internal struct GenericMapping
    {
        internal uint Read, Write, Execute, All;
    }

    [DllImport(Security, SetLastError = true, ExactSpelling = true)]
    internal static extern bool DuplicateToken(SafeFileHandle token, int level, out SafeFileHandle duplicate);

    [DllImport(Security, CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    internal static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string descriptor, uint revision,
        out IntPtr securityDescriptor, out uint size);

    [DllImport(Security, SetLastError = true, ExactSpelling = true)]
    internal static extern bool AccessCheck(IntPtr descriptor, SafeFileHandle token, uint desiredAccess,
        ref GenericMapping mapping, IntPtr privileges, ref uint privilegeSize, out uint grantedAccess, out bool allowed);

    [DllImport(Kernel, ExactSpelling = true)]
    internal static extern IntPtr LocalFree(IntPtr memory);

    [DllImport(Security, SetLastError = true, ExactSpelling = true)]
    internal static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeFileHandle token);

    [DllImport(Security, SetLastError = true, ExactSpelling = true)]
    internal static extern bool GetTokenInformation(SafeFileHandle token, int type, IntPtr information, int size,
        out int returned);
}
