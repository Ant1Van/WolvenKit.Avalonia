internal static class W3CrashVerdict
{
    internal const uint IllegalInstruction = 0xC000001D;
    internal enum Result { Pass, Fail, Blocked }

    internal readonly record struct Observation(bool Armed, bool Watchdog, uint ExitCode, bool Eof, bool JobEmpty,
        bool DesktopClear);

    internal static Result Evaluate(Observation observed)
    {
        if (!observed.Eof || !observed.JobEmpty)
            return Result.Fail;
        if (!observed.Armed || observed.Watchdog)
            return Result.Blocked;
        if (observed.ExitCode != IllegalInstruction)
            return Result.Fail;
        return observed.DesktopClear ? Result.Pass : Result.Blocked;
    }
}
