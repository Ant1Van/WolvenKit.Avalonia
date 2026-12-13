using System.Text;
using WolvenKit.Adapters;
using WolvenKit.Application;
using WolvenKit.Sandbox;
using WolvenKit.Codec;
using WolvenKit.Common.Services;
using WolvenKit.RED4.Archive;
using WolvenKit.RED4.Archive.CR2W;
using WolvenKit.RED4.Archive.IO;
using WolvenKit.RED4.Types;
using Xunit;

namespace WolvenKit.Tests;

public sealed class DependencyPreparationTests
{
    [Fact]
    public void StoredCr2wImportsResolveLxrsWithoutTweakOrExtensionInitialization()
    {
        const string sourceName = @"base\wk_stage2\dependency_source.mesh";
        const string targetName = @"base\wk_stage2\lxrs_only.mt";
        var sourceHash = ResourcePath.CalculateHash(sourceName);
        var targetHash = ResourcePath.CalculateHash(targetName);
        var root = Directory.CreateTempSubdirectory("wk-stage2-dependencies-");
        try
        {
            var path = Path.Combine(root.FullName, "synthetic.archive");
            var chunk = new CMesh();
            chunk.ExternalMaterials.Add(new((ResourcePath)targetName));
            using var resource = new MemoryStream();
            using (var writer = new CR2WWriter(resource, Encoding.UTF8, leaveOpen: true))
            using (var cr2w = new CR2WFile { RootChunk = chunk })
                writer.WriteFile(cr2w);
            WriteArchive(path, sourceHash, resource.ToArray(), [sourceName, targetName]);

            var nodesLoaded = 0;
            var hashes = new WolvenKit.Adapters.HashService(() => { },
                () => throw new InvalidOperationException("A05 must not load missing extensions"),
                () => nodesLoaded++,
                () => throw new InvalidOperationException("A05 must not load TweakDB"));
            using var session = new ArchiveSession(new StoredOnlyCodec(), hashes);

            var direct = session.ReadDependencies(path, sourceHash);
            Assert.Contains(direct.Entries, item => item.Hash == targetHash && item.Path == targetName);
            var reverse = session.BuildDependencyIndex(path);
            var row = Assert.Single(reverse.Rows);
            Assert.Equal(sourceHash, row.Source);
            Assert.Equal(targetHash, Assert.Single(row.Targets));
            Assert.Equal(1, nodesLoaded);
            Assert.False(hashes.Loaded.IsCompleted);
            Assert.Equal(sourceName, hashes.Get(sourceHash)); // The source label comes from LXRS.
            Assert.Null(hashes.Get(ulong.MaxValue - 1));
        }
        finally { root.Delete(recursive: true); }
    }

    [RealWorker]
    public async Task InspectorAfterA05StillProjectsAndSearchesPackagedNames()
    {
        const string sourceName = @"base\wk_stage2\inspector.archive";
        const string node = "$/03_night_city/#c_heywood/vista_del_rey/hvdr_04/hvdr_04_c_env_prefabOBHGEJQ/hvdr_04_c_decoration_prefab4JO7GAY/building_exhaust_vent_large_a_009_prefabZYIIHUA/ventilation_rooftop_large_01_c_comp_a_002_prefab7DXE7HQ";
        const string tweak = "Items.Preset_Unity_Default";
        const ulong tweakHash = 113697797098;
        var hash = ResourcePath.CalculateHash(sourceName);
        var root = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "wk-stage2-inspector-" + Guid.NewGuid().ToString("N")));
        try
        {
            var path = Path.Combine(root.FullName, "inspector.archive");
            var chunk = new ActivatorControllerPS
            {
                SpiderbotInteractionLocationOverride = (NodeRef)node,
                AlternativeInteractionName = (TweakDBID)tweakHash
            };
            using var resource = new MemoryStream();
            using (var writer = new CR2WWriter(resource, Encoding.UTF8, leaveOpen: true))
            using (var cr2w = new CR2WFile { RootChunk = chunk })
                writer.WriteFile(cr2w);
            WriteArchive(path, hash, resource.ToArray(), [sourceName]);
            var worker = Environment.GetEnvironmentVariable("WK_TEST_WORKER")!;
            await using var client = new WorkerClient(DeploymentValidator.CreateCurrent(worker),
                SandboxPlatformFactory.CreateCurrent());
            await client.ReadDependenciesAsync(path, hash, default);
            var document = await client.OpenDocumentAsync(path, hash, default);
            var later = await client.GetDocumentPageAsync(path, document.Id, "root", 1, 200, default);
            Assert.NotEmpty(later.Nodes);
            var named = document.Root.Nodes.Concat(later.Nodes).DistinctBy(item => item.NodeId).ToArray();
            Assert.Contains(named, item => item.Value == node);
            Assert.Contains(named, item => item.Value.StartsWith(tweak, StringComparison.Ordinal));
            var results = await client.SearchDocumentAsync(path, document.Id, tweak, default);
            Assert.Contains(results.Hits, item => item.Value.StartsWith(tweak, StringComparison.Ordinal));
        }
        finally { root.Delete(recursive: true); }
    }

    private sealed class RealWorkerAttribute : FactAttribute
    {
        public RealWorkerAttribute()
        {
            if (!OperatingSystem.IsMacOS() || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WK_TEST_WORKER")))
                Skip = "Requires the macOS sandbox Worker.";
        }
    }

    private static void WriteArchive(string path, ulong hash, byte[] payload, string[] names)
    {
        var namesBlob = Encoding.Latin1.GetBytes(string.Join('\0', names) + '\0');
        var footerLength = 20u + (uint)namesBlob.Length;
        var payloadOffset = (ulong)Header.EXTENDED_SIZE + footerLength;
        var indexOffset = payloadOffset + (uint)payload.Length;
        const uint indexLength = 28 + 56 + 16;
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write(Header.MAGIC);
        writer.Write(12u);
        writer.Write(indexOffset);
        writer.Write(indexLength);
        writer.Write(0UL); // Debug position
        writer.Write(0u); // Debug size
        writer.Write(indexOffset + indexLength);
        writer.Write(footerLength);
        writer.Write(new byte[Header.EXTENDED_SIZE - checked((int)writer.BaseStream.Position)]);

        Assert.Equal(Header.EXTENDED_SIZE, writer.BaseStream.Position);

        writer.Write(LxrsFooter.s_magic);
        writer.Write(1u);
        writer.Write(namesBlob.Length);
        writer.Write(namesBlob.Length);
        writer.Write(names.Length);
        writer.Write(namesBlob);
        writer.Write(payload);

        writer.Write(8u); // Table offset
        writer.Write(indexLength - 8);
        writer.Write(0UL); // CRC is not consumed by Reader preflight
        writer.Write(1u); // One resource
        writer.Write(1u); // One segment
        writer.Write(0u); // No index-level dependencies. A05 reads them from CR2W.
        writer.Write(hash);
        writer.Write(0L);
        writer.Write(0u);
        writer.Write(0u);
        writer.Write(1u);
        writer.Write(0u);
        writer.Write(0u);
        writer.Write(System.Security.Cryptography.SHA1.HashData(payload));
        writer.Write(payloadOffset);
        writer.Write((uint)payload.Length);
        writer.Write((uint)payload.Length);
    }

    private sealed class StoredOnlyCodec : INativeCodecBackend
    {
        public void EnsureInstalled() { }
    }
}
