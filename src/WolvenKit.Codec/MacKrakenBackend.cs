using System.Runtime.InteropServices;
using WolvenKit.Core.Compression;
namespace WolvenKit.Codec;

/// <summary>Process-scoped native module. Used only inside the disposable reader worker.</summary>
public sealed class MacKrakenBackend : INativeCodecBackend
{
    private static readonly object Gate = new();
    private static IntPtr module;
    public void EnsureInstalled()
    {
        lock (Gate)
        {
            if (module != IntPtr.Zero) return;
            if (!OperatingSystem.IsMacOS() || RuntimeInformation.ProcessArchitecture != Architecture.Arm64)
                throw new PlatformNotSupportedException("This build provides the decoder on macOS ARM64 only.");
            var path = Path.Combine(AppContext.BaseDirectory, "native", "osx-arm64", "libwkcodec.dylib");
            var handle = NativeLibrary.Load(path);
            try
            {
                NativeLibrary.GetExport(handle, "Kraken_Decompress"); NativeLibrary.GetExport(handle, "WK_LiveAllocationBytes");
                NativeLibrary.SetDllImportResolver(typeof(KrakenNative).Assembly, (name, _, _) => name == "kraken" ? handle : IntPtr.Zero);
                // DllImport caches function pointers: never unload this module while the process is alive.
                module = handle;
            }
            catch { NativeLibrary.Free(handle); throw; }
        }
    }
}
