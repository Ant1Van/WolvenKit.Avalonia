#if WK_MACOS
using System.Buffers.Binary;
using System.Runtime.Versioning;
using WolvenKit.Sandbox.Mac;

namespace WolvenKit.Desktop.MacEncoding;

internal interface IKrakenEncoder
{
    Task<byte[]> EncodeAsync(ReadOnlyMemory<byte> input, int level, CancellationToken token);
}

[SupportedOSPlatform("macos")]
internal sealed class EncoderClient(MacEncoderProcess process, TimeSpan timeout) : IKrakenEncoder
{
    internal const int MaxInput = 4 * 1024 * 1024;

    public async Task<byte[]> EncodeAsync(ReadOnlyMemory<byte> input, int level, CancellationToken token)
    {
        if (input.Length is <= 0 or > MaxInput)
            throw new ArgumentOutOfRangeException(nameof(input), "Encoder IPC v1 accepts 1 byte through 4 MiB per call.");
        if (level is < 1 or > 7) throw new ArgumentOutOfRangeException(nameof(level));
        var header = new byte[] { 1, (byte)level, 0, 0, 0, 0 };
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(2), input.Length);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeout);
        try
        {
            var (status, payload) = await process.ExchangeAsync(header, input, stream => ReadAsync(stream,
                input.Length + 274 * ((input.Length + 262143) / 262144)), deadline.Token).ConfigureAwait(false);
            deadline.Token.ThrowIfCancellationRequested();
            if (status != 0) throw new EncoderRejectedException(status);
            return payload;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            throw new TimeoutException("The Kraken encoder timed out.");
        }
    }

    private static async Task<(byte Status, byte[] Payload)> ReadAsync(Stream stream, int capacity)
    {
        var header = new byte[6];
        await stream.ReadExactlyAsync(header).ConfigureAwait(false);
        var status = header[1];
        var length = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(2));
        if (header[0] != 1 || status > 5 || length > capacity || (status == 0) != (length > 0))
            throw new InvalidDataException("Invalid encoder response header.");
        var payload = new byte[length];
        await stream.ReadExactlyAsync(payload).ConfigureAwait(false);
        if (await stream.ReadAsync(header.AsMemory(0, 1)).ConfigureAwait(false) != 0)
            throw new InvalidDataException("Unexpected trailing encoder response bytes.");
        return (status, payload);
    }
}

internal sealed class EncoderRejectedException(byte status) : IOException($"Kraken encoder status {status}.")
{
    public byte Status { get; } = status;
}
#endif
