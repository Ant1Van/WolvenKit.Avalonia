using System.ComponentModel;
using System.Runtime.InteropServices;
using WolvenKit.Core.Compression;

namespace WolvenKit.Codec;

/// <summary>Loads the native Kraken/Oodle codec and binds WolvenKit.Core's P/Invoke resolver for the process lifetime.</summary>
internal sealed class NativeKrakenBackend(string runtimeId, string[] libraryNames) : INativeCodecBackend
{
    private static readonly object Gate = new();
    private static IntPtr module;

    public void EnsureInstalled()
    {
        lock (Gate)
        {
            if (module != IntPtr.Zero)
                return;

            var path = ResolvePath();
            if (path is null || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new DllNotFoundException($"Native codec for {runtimeId} is missing or is a symbolic link.");

            var handle = OperatingSystem.IsWindows() ? LoadWindowsModule(path) : NativeLibrary.Load(path);
            try
            {
                _ = NativeLibrary.GetExport(handle, "Kraken_Compress");
                _ = NativeLibrary.GetExport(handle, "Kraken_Decompress");
                NativeLibrary.SetDllImportResolver(typeof(KrakenNative).Assembly,
                    (name, _, _) => name == "kraken" ? handle : IntPtr.Zero);
                // Core caches native function pointers, so the module is never unloaded during the process lifetime.
                module = handle;
            }
            catch
            {
                NativeLibrary.Free(handle);
                throw;
            }
        }
    }

    private string? ResolvePath()
    {
        foreach (var libraryName in libraryNames)
        {
            var nested = Path.Combine(AppContext.BaseDirectory, "native", runtimeId, libraryName);
            if (File.Exists(nested))
                return nested;
            var root = Path.Combine(AppContext.BaseDirectory, libraryName);
            if (File.Exists(root))
                return root;
        }
        return null;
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
