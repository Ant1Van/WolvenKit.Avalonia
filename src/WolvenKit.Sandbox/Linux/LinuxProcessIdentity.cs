using System.Globalization;
using WolvenKit.Application;

namespace WolvenKit.Sandbox.Linux;

internal readonly record struct LinuxProcessIdentity(int Pid, int ParentPid, ulong StartTicks, long ResidentBytes, char State)
{
    internal bool IsExited => State is 'Z' or 'X' or 'x';
    internal bool IsSameProcess(LinuxProcessIdentity other) => Pid == other.Pid && StartTicks == other.StartTicks && !other.IsExited;
    internal bool IsChildOf(LinuxProcessIdentity parent) => ParentPid == parent.Pid && StartTicks >= parent.StartTicks && !IsExited;

    internal static LinuxProcessIdentity? Read(int pid)
    {
        try
        {
            var result = ParseStat(File.ReadAllText($"/proc/{pid}/stat"), Environment.SystemPageSize);
            if (result.Pid != pid)
                throw new WorkerSandboxException(SandboxFailureReason.IdentityLost, "The procfs process identity changed.");
            return result;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        // Linux can report ESRCH after open if the task exits while stat is being read.
        catch (IOException error) when (error is not WorkerSandboxException && !Directory.Exists($"/proc/{pid}")) { return null; }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException and not WorkerSandboxException)
        {
            throw new WorkerSandboxException(SandboxFailureReason.AccountingUnavailable, "Could not read a procfs process record.", error);
        }
    }

    internal static LinuxProcessIdentity ParseStat(string stat, int pageSize)
    {
        var open = stat.IndexOf('(');
        var close = stat.LastIndexOf(')');
        if (open <= 0 || close <= open || close + 2 >= stat.Length ||
            !int.TryParse(stat.AsSpan(0, open).Trim(), CultureInfo.InvariantCulture, out var pid) || pid <= 0)
            throw InvalidStat();

        var fields = stat[(close + 2)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length <= 21 || fields[0].Length != 1 || pageSize <= 0 ||
            !int.TryParse(fields[1], CultureInfo.InvariantCulture, out var parent) || parent < 0 ||
            !ulong.TryParse(fields[19], CultureInfo.InvariantCulture, out var start) ||
            !long.TryParse(fields[21], CultureInfo.InvariantCulture, out var pages) || pages < 0 ||
            pages > long.MaxValue / pageSize)
            throw InvalidStat();

        return new(pid, parent, start, pages * pageSize, fields[0][0]);
    }

    private static WorkerSandboxException InvalidStat() =>
        new(SandboxFailureReason.AccountingUnavailable, "Invalid or overflowing procfs accounting data.");
}
