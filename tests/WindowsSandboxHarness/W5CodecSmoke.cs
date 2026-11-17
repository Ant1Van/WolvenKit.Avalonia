using System.Runtime.InteropServices;
using System.Security.Cryptography;
using WolvenKit.Codec;
using WolvenKit.Core.Compression;

internal static class W5CodecSmoke
{
    private const int DecodedSize = 4096;
    private const byte Canary = 0xCC;
    internal const string ExpectedSha256 = "F600ECA824E84A43F0691B267BD620E462C50DA165C5B80E17AECB7A924F1FA8";

    internal static unsafe W5CodecResult Run()
    {
        NativeCodecBackendFactory.CreateCurrent().EnsureInstalled();
        var path = Path.Combine(AppContext.BaseDirectory, "native", "win-x64", "wkcodec.dll");
        var module = GetModuleHandle(path);
        if (module == IntPtr.Zero)
            throw new InvalidOperationException("The trusted codec module was not loaded by the backend.");
        var live = Marshal.GetDelegateForFunctionPointer<LiveBytes>(NativeLibrary.GetExport(module, "WK_LiveAllocationBytes"));
        var error = Marshal.GetDelegateForFunctionPointer<LastError>(NativeLibrary.GetExport(module, "WK_LastError"));

        byte[] compressed = [0x8C, 0x06, 0x07, 0xFF, 0xFF, 0xA5];
        var decoded = new byte[DecodedSize];
        var size = KrakenNative.Decompress(compressed, decoded);
        var digest = Convert.ToHexString(SHA256.HashData(decoded));
        if (size != DecodedSize || digest != ExpectedSha256 || error() != 0 || live() != 0)
            throw new InvalidDataException("The synthetic Kraken array decode did not match its known answer.");

        var guarded = new byte[262_145 + 32];
        Array.Fill(guarded, Canary);
        fixed (byte* source = compressed, target = guarded)
        {
            size = KrakenNative.Decompress(source, compressed.Length, target, DecodedSize);
            if (size != DecodedSize || !guarded.AsSpan(0, DecodedSize).SequenceEqual(decoded) ||
                guarded.AsSpan(DecodedSize).ContainsAnyExcept(Canary) || error() != 0 || live() != 0)
                throw new InvalidDataException("The pointer decode did not match the known answer or changed the tail.");

            Array.Fill(guarded, Canary);
            CheckRejected(compressed.Length - 1, DecodedSize, 3, source, target);
            CheckRejected(compressed.Length, 262_145, 3, source, target);
            CheckRejected(compressed.Length, -1, 1, source, target);
            CheckRejected(32L * 1024 * 1024 + 1, DecodedSize, 1, source, target);
            CheckRejected(compressed.Length, 256L * 1024 * 1024 + 1, 1, source, target);
        }
        return new(compressed.Length, DecodedSize, digest, InvalidInputsRejected: true, LiveAllocationBytes: live());

        void CheckRejected(long inputSize, long outputSize, int expectedError, byte* source, byte* target)
        {
            if (KrakenNative.Decompress(source, inputSize, target, outputSize) != -1 || error() != expectedError ||
                live() != 0 || guarded.AsSpan().ContainsAnyExcept(Canary))
                throw new InvalidDataException($"The native boundary did not safely reject lengths {inputSize}/{outputSize}.");
        }
    }

    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string path);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate ulong LiveBytes();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int LastError();
}

internal sealed record W5CodecResult(int CompressedBytes, int DecodedBytes, string Sha256,
    bool InvalidInputsRejected, ulong LiveAllocationBytes);
