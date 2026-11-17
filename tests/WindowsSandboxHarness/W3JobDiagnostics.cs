using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;
using WolvenKit.Sandbox.Windows;
using static WolvenKit.Sandbox.Windows.WindowsSandboxNative;

[SupportedOSPlatform("windows")]
internal static class W3JobDiagnostics
{
    internal static int[] Capture(string checkpoint, WindowsAppContainerSession session) =>
        Capture(checkpoint, session.DiagnosticJob, session.Info.HostWorkerProcessId, session.ReadJobPids);

    internal static int[] Capture(string checkpoint, SafeFileHandle job, int launchedPid) =>
        Capture(checkpoint, job, launchedPid, () => WindowsAppContainerSession.ReadJobPids(job));

    private static int[] Capture(string checkpoint, SafeFileHandle job, int launchedPid, Func<int[]> readPids)
    {
        int[] pids = [];
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                pids = readPids();
                var (flags, limit, active) = WindowsAppContainerSession.ReadJobLimits(job);
                Check(BrokerIsInOwnedJob(GetCurrentProcess(), job, out var brokerInOwned), "Query broker owned Job membership");
                Check(BrokerIsInAnyJob(GetCurrentProcess(), IntPtr.Zero, out var brokerInAny), "Query broker inherited Job membership");
                Console.Error.WriteLine($"Job snapshot: utc={DateTimeOffset.UtcNow:O}; checkpoint={checkpoint}; attempt={attempt}; " +
                    $"broker={Environment.ProcessId}; brokerAnyJob={brokerInAny}; brokerInQueriedJob={brokerInOwned}; " +
                    $"launchPid={launchedPid}; pids=[{string.Join(',', pids)}]; ActiveProcesses={active}; " +
                    $"LimitFlags=0x{flags:X}; ActiveProcessLimit={limit}.");
                var identitiesComplete = DescribeMembers(job, pids, launchedPid);
                if (active == pids.Length && pids.ToHashSet().SetEquals(readPids()))
                {
                    if (identitiesComplete)
                        return pids;
                    Console.Error.WriteLine("Job membership identities are incomplete.");
                    break;
                }
                Console.Error.WriteLine("Job accounting and PID snapshots changed during collection.");
            }
            catch (Exception error) when (error is Win32Exception or InvalidDataException or WolvenKit.Application.WorkerSandboxException)
            {
                Console.Error.WriteLine($"Job snapshot {checkpoint} attempt {attempt}: {error.Message}");
            }
        }
        throw new InvalidDataException($"Could not establish a stable Job membership snapshot at {checkpoint}.");
    }

    private static bool DescribeMembers(SafeFileHandle job, int[] pids, int launchedPid)
    {
        var handles = new List<SafeProcessHandle>();
        try
        {
            var parents = ReadParents();
            var complete = true;
            foreach (var pid in pids)
            {
                var process = OpenProcess(0x1000, false, pid);
                handles.Add(process);
                try
                {
                    Check(!process.IsInvalid, "Open Job member for limited query");
                    Check(IsProcessInJob(process, job, out var member), "Verify exact Job membership");
                    Check(GetProcessTimes(process, out var created, out _, out _, out _), "Query creation time");
                    var image = new StringBuilder(32768);
                    var length = image.Capacity;
                    Check(QueryFullProcessImageNameW(process, 0, image, ref length), "Query process image");
                    var parent = DescribeParent(pid, created, parents);
                    var origin = pid == launchedPid ? "broker CreateProcess result"
                        : pid == Environment.ProcessId ? "diagnostic broker" : "unattributed";
                    Console.Error.WriteLine($"Job member: pid={pid}; image={image}; " +
                        $"createdUtc={DateTime.FromFileTimeUtc(created):O}; {parent}; " +
                        $"exactJobMember={member}; origin={origin}.");
                    complete &= member;
                }
                catch (Win32Exception error)
                {
                    complete = false;
                    Console.Error.WriteLine($"Job member: pid={pid}; identity unavailable; {error.Message}");
                }
            }
            return complete;
        }
        finally
        {
            foreach (var handle in handles)
                handle.Dispose();
        }
    }

    internal static bool IsVerifiedConsoleHost(SafeFileHandle job, int workerPid, int consolePid)
    {
        if (!ReadParents().TryGetValue(consolePid, out var parent) || parent != workerPid)
            return false;
        using var worker = OpenProcess(0x1000, false, workerPid);
        using var console = OpenProcess(0x1000, false, consolePid);
        if (worker.IsInvalid || console.IsInvalid ||
            !IsProcessInJob(worker, job, out var workerMember) || !workerMember ||
            !IsProcessInJob(console, job, out var consoleMember) || !consoleMember ||
            !GetProcessTimes(worker, out var workerCreated, out _, out _, out _) ||
            !GetProcessTimes(console, out var consoleCreated, out _, out _, out _) || consoleCreated < workerCreated)
            return false;
        var image = new StringBuilder(32768);
        var length = image.Capacity;
        return QueryFullProcessImageNameW(console, 0, image, ref length) &&
            image.ToString().Equals(Path.Combine(Environment.SystemDirectory, "conhost.exe"), StringComparison.OrdinalIgnoreCase);
    }

    private static string DescribeParent(int pid, long childCreated, Dictionary<int, int> parents)
    {
        if (!parents.TryGetValue(pid, out var parentPid) || parentPid <= 0)
            return "observedParentPid=unavailable";
        using var parent = OpenProcess(0x1000, false, parentPid);
        if (parent.IsInvalid || !GetProcessTimes(parent, out var parentCreated, out _, out _, out _))
            return $"observedParentPid={parentPid}; parentIdentity=unverified";
        if (parentCreated > childCreated)
            return $"observedParentPid={parentPid}; parentIdentity=PID reused";
        return $"observedParentPid={parentPid}; parentCreatedUtc={DateTime.FromFileTimeUtc(parentCreated):O}";
    }

    private static Dictionary<int, int> ReadParents()
    {
        var result = new Dictionary<int, int>();
        using var snapshot = CreateToolhelp32Snapshot(2, 0);
        var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf<ProcessEntry>(), Image = "" };
        if (snapshot.IsInvalid || !Process32FirstW(snapshot, ref entry))
        {
            Console.Error.WriteLine($"Parent PID snapshot unavailable (Win32 {Marshal.GetLastPInvokeError()}).");
            return result;
        }
        do
        {
            result[(int)entry.ProcessId] = (int)entry.ParentProcessId;
        }
        while (Process32NextW(snapshot, ref entry));
        return result;
    }

    [DllImport("kernel32.dll", EntryPoint = "IsProcessInJob", SetLastError = true)]
    private static extern bool BrokerIsInAnyJob(IntPtr process, IntPtr job, out bool result);

    [DllImport("kernel32.dll", EntryPoint = "IsProcessInJob", SetLastError = true)]
    private static extern bool BrokerIsInOwnedJob(IntPtr process, SafeFileHandle job, out bool result);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessTimes(SafeProcessHandle process, out long creation, out long exit,
        out long kernel, out long user);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(SafeProcessHandle process, uint flags,
        StringBuilder image, ref int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool Process32FirstW(SafeFileHandle snapshot, ref ProcessEntry entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool Process32NextW(SafeFileHandle snapshot, ref ProcessEntry entry);
}
