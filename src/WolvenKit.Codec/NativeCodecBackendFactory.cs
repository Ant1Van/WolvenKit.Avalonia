using System.Runtime.InteropServices;

namespace WolvenKit.Codec;

public static class NativeCodecBackendFactory
{
    public static INativeCodecBackend CreateCurrent()
    {
        if (OperatingSystem.IsWindows() && RuntimeInformation.ProcessArchitecture == Architecture.X64)
            return new NativeKrakenBackend("win-x64", "wkcodec.dll");

        if (RuntimeInformation.ProcessArchitecture == Architecture.Arm64)
        {
            if (OperatingSystem.IsMacOS())
                return new NativeKrakenBackend("osx-arm64", "libwkcodec.dylib");
            if (OperatingSystem.IsLinux())
                return new NativeKrakenBackend("linux-arm64", "libwkcodec.so");
        }
        throw new PlatformNotSupportedException("A verified read-only native codec is unavailable for this platform.");
    }
}
