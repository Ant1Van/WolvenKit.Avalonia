using WolvenKit.Adapters;
using WolvenKit.Application;
using Xunit;
namespace WolvenKit.Tests;

public class BoundaryTests
{
    [Fact]
    public void InvalidArchiveIsRejectedBeforeUpstreamReaderAllocates()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "inputs"); Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "invalid.archive"); File.WriteAllBytes(path, new byte[256]);
        Assert.Throws<InvalidDataException>(() => ArchivePreflight.Validate(path));
    }
    [Fact]
    public void KarkSizeMismatchIsRejectedOnlyWhenReadingPayload()
    {
        var bytes = new byte[280]; using (var stream = new MemoryStream(bytes)) using (var writer = new BinaryWriter(stream))
        {
            writer.Write(0x52414452U); writer.Write(12U); writer.Write(172UL); writer.Write(100U);
            stream.Position = 188; writer.Write(1U); writer.Write(1U); writer.Write(0U);
            stream.Position = 220; writer.Write(0U); writer.Write(1U); writer.Write(0U); writer.Write(0U);
            stream.Position = 256; writer.Write(272UL); writer.Write(8U); writer.Write(4U);
            stream.Position = 272; writer.Write(0x4B52414BU); writer.Write(0x7FFFFFFFU);
        }
        var path = Path.Combine(AppContext.BaseDirectory, "bad-kark.archive"); File.WriteAllBytes(path, bytes);
        ArchivePreflight.Validate(path);
        using var input = File.OpenRead(path);
        Assert.Throws<InvalidDataException>(() => ArchivePreflight.CopySegment(input, Stream.Null, 272, 8, 4, decompress: true));
    }
    [Fact]
    public void LargeStoredSegmentStreamsWithoutAnOutputSizedBuffer()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(0x52414452U); writer.Write(12U); writer.Write(172UL); writer.Write(100U);
        stream.SetLength(272);
        stream.Position = 188; writer.Write(1U); writer.Write(1U); writer.Write(0U);
        stream.Position = 220; writer.Write(0U); writer.Write(1U); writer.Write(0U); writer.Write(0U);
        const uint size = 70 * 1024 * 1024;
        stream.Position = 256; writer.Write(272UL); writer.Write(size); writer.Write(size);
        var path = Path.Combine(AppContext.BaseDirectory, Guid.NewGuid() + ".archive");
        try
        {
            using (var file = File.Create(path)) { stream.Position = 0; stream.CopyTo(file); file.SetLength(272 + size); }
            ArchivePreflight.Validate(path);
            using var source = File.OpenRead(path);
            var before = GC.GetAllocatedBytesForCurrentThread();
            ArchivePreflight.CopySegment(source, Stream.Null, 272, size, size, decompress: true);
            Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 256 * 1024);
            Assert.Equal(272 + size, source.Position);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void StructuralValidationRejectsTableOverflowAndOutOfFileSegments()
    {
        var path = Path.Combine(AppContext.BaseDirectory, Guid.NewGuid() + ".archive");
        try
        {
            var bytes = new byte[280];
            using (var stream = new MemoryStream(bytes))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(0x52414452U); writer.Write(12U); writer.Write(172UL); writer.Write(100U);
                stream.Position = 188; writer.Write(uint.MaxValue); writer.Write(1U); writer.Write(0U);
                stream.Position = 220; writer.Write(0U); writer.Write(1U); writer.Write(0U); writer.Write(0U);
                stream.Position = 256; writer.Write(ulong.MaxValue); writer.Write(8U); writer.Write(8U);
            }
            File.WriteAllBytes(path, bytes);
            Assert.Contains("index", Assert.Throws<InvalidDataException>(() => ArchivePreflight.Validate(path)).Message);
            BitConverter.GetBytes(1U).CopyTo(bytes, 188);
            File.WriteAllBytes(path, bytes);
            Assert.Contains("beyond", Assert.Throws<InvalidDataException>(() => ArchivePreflight.Validate(path)).Message);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void PropertyProjectionBoundsWideAndCyclicObjects()
    {
        var list = new System.Collections.ArrayList(); list.Add(list); for (var i = 0; i < 5000; i++) list.Add(i);
        var node = new PropertyProjection().Project("root", list);
        Assert.InRange(node.Children.Count, 1, 4096); Assert.Contains(node.Children, n => n.Type == "limit");
        Assert.Empty(node.Children[0].Children);
    }
    [Fact]
    public async Task ProtocolRejectsOversizedResponseBeforeAllocatingBody()
    {
        using var stream = new MemoryStream(new byte[] { 255, 255, 255, 127 });
        await Assert.ThrowsAsync<InvalidDataException>(async () => await FrameProtocol.ReadAsync<object>(stream, CancellationToken.None));
    }
    [Fact]
    public async Task ProtocolRejectsTruncatedFrame()
    {
        using var stream = new MemoryStream(new byte[] { 8, 0, 0, 0, 1, 2 });
        await Assert.ThrowsAsync<EndOfStreamException>(async () => await FrameProtocol.ReadAsync<object>(stream, CancellationToken.None));
    }
}
