using WolvenKit.Application;

namespace WolvenKit.Sandbox.Linux;

internal static class ProcfsResourceAccountant
{
    internal static LinuxProcessIdentity[] Snapshot(CancellationToken token)
    {
        var result = new List<LinuxProcessIdentity>();
        foreach (var path in Directory.EnumerateDirectories("/proc"))
        {
            token.ThrowIfCancellationRequested();
            if (!int.TryParse(Path.GetFileName(path), out var pid))
                continue;
            if (result.Count >= 8192)
                throw Unavailable("The procfs process scan exceeded its bound.");
            if (LinuxProcessIdentity.Read(pid) is { } process)
                result.Add(process);
        }
        return result.ToArray();
    }

    internal static WorkerResourceUsage Measure(LinuxProcessIdentity init, LinuxProcessIdentity worker, CancellationToken token)
    {
        var snapshot = Snapshot(token);
        var measured = Measure(snapshot, init, worker);
        var confirmed = Snapshot(token);
        var after = Measure(confirmed, init, worker);
        if (!Tree(snapshot, init).Select(p => (p.Pid, p.StartTicks)).ToHashSet()
            .SetEquals(Tree(confirmed, init).Select(p => (p.Pid, p.StartTicks))))
            throw Unavailable("The Linux process tree changed during RSS sampling.");
        return new(Math.Max(measured.WorkerResidentBytes, after.WorkerResidentBytes),
            Math.Max(measured.TreeResidentBytes, after.TreeResidentBytes), true);
    }

    internal static WorkerResourceUsage Measure(
        IReadOnlyList<LinuxProcessIdentity> snapshot, LinuxProcessIdentity init, LinuxProcessIdentity worker)
    {
        if (!snapshot.Any(init.IsSameProcess) || !snapshot.Any(worker.IsSameProcess))
            throw new WorkerSandboxException(SandboxFailureReason.IdentityLost, "The Linux worker or namespace init changed identity.");
        var tree = Tree(snapshot, init).ToArray();
        var actualWorker = tree.SingleOrDefault(worker.IsSameProcess);
        if (actualWorker.Pid == 0)
            throw new WorkerSandboxException(SandboxFailureReason.IdentityLost, "The Linux worker left the expected process tree.");
        if (actualWorker.ResidentBytes <= 0)
            throw Unavailable("The Linux worker's resident size is unavailable.");
        try
        {
            return new(actualWorker.ResidentBytes, tree.Aggregate(0L, (total, process) => checked(total + process.ResidentBytes)), true);
        }
        catch (OverflowException)
        {
            throw Unavailable("The Linux process tree exceeded the accounting range.");
        }
    }

    private static IEnumerable<LinuxProcessIdentity> Tree(IEnumerable<LinuxProcessIdentity> snapshot, LinuxProcessIdentity init)
    {
        var processes = snapshot.Where(p => !p.IsExited).ToArray();
        var children = processes.ToLookup(p => p.ParentPid);
        var pending = new Queue<LinuxProcessIdentity>();
        pending.Enqueue(processes.Single(init.IsSameProcess));
        var seen = new HashSet<int>();
        while (pending.TryDequeue(out var parent))
        {
            if (!seen.Add(parent.Pid) || seen.Count > 4096)
                throw Unavailable("The Linux sandbox tree exceeded its accounting bound.");
            yield return parent;
            foreach (var child in children[parent.Pid])
            {
                if (!child.IsChildOf(parent))
                    throw Unavailable("The Linux sandbox tree contained an inconsistent parent relationship.");
                pending.Enqueue(child);
            }
        }
    }

    private static WorkerSandboxException Unavailable(string message) =>
        new(SandboxFailureReason.AccountingUnavailable, message);
}
