using System.ComponentModel;
using System.Runtime.InteropServices;
using WolvenKit.Core.Compression;

namespace WolvenKit.Codec;

/// <summary>The original Core resolver and decoder module stay alive for the lifetime of the worker.</summary>
internal sealed class NativeKrakenBackend(string runtimeId, string libraryName) : INativeCodecBackend
{
    private static readonly object Gate = new();
    private static IntPtr module;

    public void EnsureInstalled()
    {
        lock (Gate)
        {
            if (module != IntPtr.Zero)
                return;

            var path = Path.Combine(AppContext.BaseDirectory, "native", runtimeId, libraryName);
            if (!File.Exists(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new DllNotFoundException("The worker's trusted native codec is missing or is a symbolic link.");

            var handle = OperatingSystem.IsWindows() ? LoadWindowsModule(path) : NativeLibrary.Load(path);
            try
            {
                _ = NativeLibrary.GetExport(handle, "Kraken_Decompress");
                _ = NativeLibrary.GetExport(handle, "WK_LiveAllocationBytes");
                _ = NativeLibrary.GetExport(handle, "WK_LastError");
                NativeLibrary.SetDllImportResolver(typeof(KrakenNative).Assembly,
                    (name, _, _) => name == "kraken" ? handle : IntPtr.Zero);
                if (OperatingSystem.IsWindows())
                    CompressionSettings.Get().UseOodle = false;
                // Core caches native function pointers, so the module is never unloaded during the worker's lifetime.
                module = handle;
            }
            catch
            {
                NativeLibrary.Free(handle);
                throw;
            }
        }
    }

    private static IntPtr LoadWindowsModule(string path)
    {
        var runtime = Path.GetDirectoryName(path)!;
        var native = Path.GetDirectoryName(runtime)!;
        if (path.StartsWith(@"\\", StringComparison.Ordinal) ||
            File.GetAttributes(runtime).HasFlag(FileAttributes.ReparsePoint) ||
            File.GetAttributes(native).HasFlag(FileAttributes.ReparsePoint))
            throw new DllNotFoundException("The Windows codec must be in the local trusted runtime directory.");

        // The inspected DLL has only Windows system imports. Exclude the current
        // directory, PATH and application-controlled paths from dependency lookup.
        const uint searchSystem32 = 0x00000800;
        var handle = LoadLibraryEx(path, IntPtr.Zero, searchSystem32);
        if (handle == IntPtr.Zero)
        {
            var error = new Win32Exception(Marshal.GetLastWin32Error());
            throw new DllNotFoundException($"Could not load the worker's trusted Windows codec (Win32 {error.NativeErrorCode}).", error);
        }
        return handle;
    }

    [DllImport("kernel32.dll", EntryPoint = "LoadLibraryExW", ExactSpelling = true,
        CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryEx(string fileName, IntPtr file, uint flags);
}
