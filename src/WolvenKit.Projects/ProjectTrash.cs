using System.Runtime.InteropServices;
using System.Text;

namespace WolvenKit.Projects;

/// <summary>Locates the macOS user Trash. Moving into it is handled by the constrained filesystem backend.</summary>
internal static class ProjectTrash
{
    private const string Foundation = "/System/Library/Frameworks/Foundation.framework/Foundation";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string ObjectiveC = "/usr/lib/libobjc.A.dylib";
    private const uint Utf8 = 0x08000100;

    internal static string FindUserTrash()
    {
        var pool = PushPool();
        try
        {
            var paths = SearchPaths(102, 1, 1); // NSTrashDirectory, NSUserDomainMask, expandTilde
            var buffer = new byte[4096];
            if (paths == 0 || ArrayCount(paths) != 1 ||
                !GetUtf8(ArrayValue(paths, 0), buffer, buffer.Length, Utf8))
                throw new PlatformNotSupportedException("macOS did not return an unambiguous user Trash directory.");
            var end = Array.IndexOf(buffer, (byte)0);
            if (end < 1)
                throw new PlatformNotSupportedException("macOS did not return a usable Trash path.");
            var result = Encoding.UTF8.GetString(buffer, 0, end);
            if (!Path.IsPathFullyQualified(result))
                throw new PlatformNotSupportedException("The system Trash path is not absolute.");
            return result;
        }
        finally
        {
            PopPool(pool);
        }
    }

    [DllImport(Foundation, EntryPoint = "NSSearchPathForDirectoriesInDomains")]
    private static extern nint SearchPaths(nuint directory, nuint mask, byte expandTilde);

    [DllImport(CoreFoundation, EntryPoint = "CFArrayGetCount")]
    private static extern nint ArrayCount(nint array);

    [DllImport(CoreFoundation, EntryPoint = "CFArrayGetValueAtIndex")]
    private static extern nint ArrayValue(nint array, nint index);

    [DllImport(CoreFoundation, EntryPoint = "CFStringGetCString")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool GetUtf8(nint text, [Out] byte[] buffer, nint size, uint encoding);

    [DllImport(ObjectiveC, EntryPoint = "objc_autoreleasePoolPush")]
    private static extern nint PushPool();

    [DllImport(ObjectiveC, EntryPoint = "objc_autoreleasePoolPop")]
    private static extern void PopPool(nint pool);
}
