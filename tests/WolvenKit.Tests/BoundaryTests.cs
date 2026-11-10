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
    public void KarkSizeMismatchIsRejectedBeforeManagedOutputAllocation()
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
        Assert.Throws<InvalidDataException>(() => ArchivePreflight.Validate(path));
        BitConverter.GetBytes(4U).CopyTo(bytes, 276); File.WriteAllBytes(path, bytes); ArchivePreflight.Validate(path);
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
