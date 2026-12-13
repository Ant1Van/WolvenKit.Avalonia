using System.Buffers.Binary;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace WolvenKit.Relationships;

/// <summary>File-backed decoding of the pinned, verified upstream relationship payload.</summary>
public sealed class ResourcesKarkDecoder(string nativeLibrary, Func<byte[], byte[], long>? oodleDecompress = null)
{
    internal const long KarkBytes = 90_147_833;
    internal const long RawBytes = 437_616_640;
    internal const string KarkSha = "B5BB324B738D6EEF4D6E7482F9271AD549FA8D71947314655D74C84023B9FA5D";
    private static readonly SemaphoreSlim Admission = new(1, 1);

    public async Task DecodeAsync(string source, string destination, CancellationToken token)
    {
        await Admission.WaitAsync(token);
        try
        {
            await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, FileOptions.Asynchronous);
            if (input.Length != KarkBytes ||
                Convert.ToHexString(await SHA256.HashDataAsync(input, token)) != KarkSha)
                throw new InvalidDataException("The Resources KARK is not the verified 2.3.0 payload.");
            input.Position = 0;
            var header = new byte[8];
            await input.ReadExactlyAsync(header, token);
            if (!header.AsSpan(0, 4).SequenceEqual("KARK"u8) ||
                BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4)) != RawBytes)
                throw new InvalidDataException("The Resources KARK header is invalid.");

            if (oodleDecompress is not null && !HasGuardedResourcesExport())
            {
                // Match upstream PluginService.InstallResources -> Oodle.OodleTask (uses OodleLib on Windows when loaded).
                var compressed = new byte[KarkBytes - 8];
                await input.ReadExactlyAsync(compressed, token);
                var unpacked = new byte[RawBytes];
                var result = await Task.Run(() => oodleDecompress(compressed, unpacked), token);
                if (result != RawBytes)
                    throw new InvalidDataException("The Oodle Resources decoder rejected the payload.");
                token.ThrowIfCancellationRequested();
                await using var managedOut = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, FileOptions.Asynchronous);
                await managedOut.WriteAsync(unpacked, token);
                managedOut.Flush(flushToDisk: true);
                return;
            }

            const long outputPadding = 4096;
            await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            output.SetLength(RawBytes + outputPadding);
            await Task.Run(() => DecodeMapped(input, output, RawBytes + outputPadding, token), token);
            output.SetLength(RawBytes);
            output.Flush(flushToDisk: true);
        }
        finally { Admission.Release(); }
    }

    private bool HasGuardedResourcesExport()
    {
        try
        {
            var path = Path.GetFullPath(nativeLibrary);
            if (!File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                return false;
            var module = NativeLibrary.Load(path);
            try { return NativeLibrary.TryGetExport(module, "WK_ResourcesDecompress", out _); }
            finally { NativeLibrary.Free(module); }
        }
        catch { return false; }
    }

    private unsafe void DecodeMapped(FileStream input, FileStream output, long mappedOutputLength, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var path = Path.GetFullPath(nativeLibrary);
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Resources codec cannot be a symbolic link.");
        var module = NativeLibrary.Load(path);
        try
        {
            if (!NativeLibrary.TryGetExport(module, "WK_ResourcesDecompress", out var export))
                export = NativeLibrary.GetExport(module, "Kraken_Decompress");
            var decode = (delegate* unmanaged[Cdecl]<byte*, nint, byte*, nint, int>)export;
            using var mappedInput = MemoryMappedFile.CreateFromFile(input, null, 0, MemoryMappedFileAccess.Read, HandleInheritability.None, leaveOpen: true);
            using var mappedOutput = MemoryMappedFile.CreateFromFile(output, null, mappedOutputLength, MemoryMappedFileAccess.ReadWrite, HandleInheritability.None, leaveOpen: true);
            using var source = mappedInput.CreateViewAccessor(0, KarkBytes, MemoryMappedFileAccess.Read);
            using var target = mappedOutput.CreateViewAccessor(0, mappedOutputLength, MemoryMappedFileAccess.ReadWrite);
            byte* sourceAddress = null;
            byte* targetAddress = null;
            try
            {
                source.SafeMemoryMappedViewHandle.AcquirePointer(ref sourceAddress);
                target.SafeMemoryMappedViewHandle.AcquirePointer(ref targetAddress);
                var result = decode(sourceAddress + source.PointerOffset + 8, (nint)(KarkBytes - 8),
                    targetAddress + target.PointerOffset, (nint)RawBytes);
                if (result != RawBytes) throw new InvalidDataException("The native Resources decoder rejected the payload.");
                token.ThrowIfCancellationRequested();
                target.Flush();
            }
            finally
            {
                if (targetAddress != null) target.SafeMemoryMappedViewHandle.ReleasePointer();
                if (sourceAddress != null) source.SafeMemoryMappedViewHandle.ReleasePointer();
            }
        }
        finally { NativeLibrary.Free(module); }
    }
}
