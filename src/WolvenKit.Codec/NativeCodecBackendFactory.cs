using System.Runtime.InteropServices;

namespace WolvenKit.Codec;

public static class NativeCodecBackendFactory
{
    public static INativeCodecBackend CreateCurrent()
    {
        var (rid, candidates) = GetCandidates();
        return new NativeKrakenBackend(rid, candidates);
    }

    public static string ResolveLibraryPath()
    {
        var (rid, candidates) = GetCandidates();
        foreach (var candidate in candidates)
        {
            var nested = Path.Combine(AppContext.BaseDirectory, "native", rid, candidate);
            if (File.Exists(nested))
                return nested;
            var root = Path.Combine(AppContext.BaseDirectory, candidate);
            if (File.Exists(root))
                return root;
        }
        return Path.Combine(AppContext.BaseDirectory, "native", rid, candidates[0]);
    }

    private static (string RuntimeId, string[] Candidates) GetCandidates()
    {
        if (RuntimeInformation.ProcessArchitecture == Architecture.X64)
        {
            if (OperatingSystem.IsWindows())
                return ("win-x64", ["wkcodec.dll", "kraken.dll"]);
            if (OperatingSystem.IsLinux())
                return ("linux-x64", ["libwkcodec.so", "libkraken.so"]);
        }

        if (RuntimeInformation.ProcessArchitecture == Architecture.Arm64)
        {
            if (OperatingSystem.IsMacOS())
                return ("osx-arm64", ["libwkcodec.dylib", "libkraken.dylib"]);
            if (OperatingSystem.IsLinux())
                return ("linux-arm64", ["libwkcodec.so", "libkraken.so"]);
        }
        throw new PlatformNotSupportedException("A native Kraken codec is unavailable for this platform.");
    }
}
