using System.Buffers.Binary;
using System.Text.Json;
namespace WolvenKit.Application;

public static class FrameProtocol
{
    public const int MaxFrameBytes = 16 * 1024 * 1024;
    public static async Task<T?> ReadAsync<T>(Stream stream, CancellationToken token, Action<int>? measure = null)
    {
        var header = new byte[4];
        var first = await stream.ReadAsync(header.AsMemory(0, 1), token).ConfigureAwait(false);
        if (first == 0) return default;
        await stream.ReadExactlyAsync(header.AsMemory(1), token).ConfigureAwait(false);
        var size = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (size <= 0 || size > MaxFrameBytes) throw new InvalidDataException("The worker message exceeds the size limit.");
        var body = new byte[size]; await stream.ReadExactlyAsync(body, token).ConfigureAwait(false);
        measure?.Invoke(size + header.Length);
        try { return JsonSerializer.Deserialize<T>(body) ?? throw new InvalidDataException("The worker returned an empty response."); }
        catch (JsonException ex) { throw new InvalidDataException("The worker returned an invalid response.", ex); }
    }
    public static async Task WriteAsync<T>(Stream stream, T message, CancellationToken token, Action<int>? measure = null)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(message);
        if (body.Length > MaxFrameBytes) throw new InvalidDataException("The result is too large to display.");
        var header = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(header, body.Length);
        await stream.WriteAsync(header, token); await stream.WriteAsync(body, token); await stream.FlushAsync(token);
        measure?.Invoke(body.Length + header.Length);
    }
}
