using Microsoft.Extensions.DependencyInjection;
using WolvenKit.App.Helpers;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.Desktop;
using WolvenKit.RED4.Archive.CR2W;
using WolvenKit.RED4.CR2W;
using WolvenKit.RED4.Types;
using Xunit;

namespace WolvenKit.Tests;

[Collection(ReaderTestProfile.CollectionName)]
public sealed class Cr2wEditingTests
{
    [Fact]
    public async Task LocalCr2wOpensEditableUpdatesChunkDataMarksDirtyAndSavesRoundTrip()
    {
        using var profile = new ReaderTestProfile();
        var tempDir = Directory.CreateTempSubdirectory("wk-cr2w-edit-");
        try
        {
            using var host = GenericHost.CreateHostBuilder([]).Build();
            var cr2wTools = host.Services.GetRequiredService<Cr2WTools>();
            var shell = host.Services.GetRequiredService<AppViewModel>();
            var parser = host.Services.GetRequiredService<Red4ParserService>();

            var filePath = Path.Combine(tempDir.FullName, "test_edit.mesh");
            var original = new CR2WFile
            {
                RootChunk = new CMesh
                {
                    ForceLoadAllAppearances = false,
                    CookingPlatform = Enums.ECookingPlatform.PLATFORM_PC,
                    ObjectType = Enums.ERenderObjectType.ROT_Static
                }
            };
            Assert.True(cr2wTools.WriteCr2W(original, filePath));
            using (var checkFs = File.OpenRead(filePath))
            {
                Assert.True(parser.TryReadRed4File(checkFs, out var parsedCheck), "Red4ParserService failed to parse newly written CR2W.");
                Assert.NotNull(parsedCheck);
            }

            var doc = await shell.OpenLocalFileAsync(filePath);
            Assert.NotNull(doc);
            Assert.False(doc.IsReadOnly);
            Assert.False(doc.IsDirty);

            var dataTab = Assert.IsType<RDTDataViewModel>(doc.TabItemViewModels.First());
            var root = Assert.Single(dataTab.Chunks);
            root.CalculateProperties();

            var forceLoad = root.Properties.Single(p => string.Equals(p.PropertyName, nameof(CMesh.ForceLoadAllAppearances), StringComparison.OrdinalIgnoreCase));
            var objectType = root.Properties.Single(p => string.Equals(p.PropertyName, nameof(CMesh.ObjectType), StringComparison.OrdinalIgnoreCase));
            Assert.Equal((CBool)false, forceLoad.Data);

            forceLoad.Data = (CBool)true;
            objectType.Data = CEnum.Parse(typeof(Enums.ERenderObjectType), nameof(Enums.ERenderObjectType.ROT_MainPlayer));

            Assert.True(doc.IsDirty);
            await doc.Save(null);
            Assert.False(doc.IsDirty);

            // Re-read from disk to prove changes persisted in valid CR2W format
            using var fs = File.OpenRead(filePath);
            Assert.True(parser.TryReadRed4File(fs, out var reloaded));
            var reloadedMesh = Assert.IsType<CMesh>(reloaded!.RootChunk);
            Assert.True((bool)reloadedMesh.ForceLoadAllAppearances);
            Assert.Equal(Enums.ERenderObjectType.ROT_MainPlayer, (Enums.ERenderObjectType)reloadedMesh.ObjectType);

            shell.CloseFile(doc);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public void RedPropertyEditorParsesAndFormatsCoreRedPrimitives()
    {
        Assert.True(RedPropertyEditor.TryParseEditableValue((CFloat)0f, "3.25", out var f));
        Assert.Equal((CFloat)3.25f, f);
        Assert.Equal("3.25", RedPropertyEditor.FormatEditableText(f));

        Assert.True(RedPropertyEditor.TryParseEditableValue((CName)"", "base_material", out var cn));
        Assert.Equal((CName)"base_material", cn);

        Assert.True(RedPropertyEditor.TryParseEditableValue((CInt32)0, "-42", out var i32));
        Assert.Equal((CInt32)(-42), i32);

        Assert.False(RedPropertyEditor.TryParseEditableValue((CInt32)0, "not-a-number", out _));

        Assert.True(RedPropertyEditor.TryParseEditableValue(new CColor(), "#11223344", out var color));
        Assert.Equal("#11223344", RedPropertyEditor.FormatEditableText(color));

        Assert.True(RedPropertyEditor.TryParseEditableValue((TweakDBID)"", "Items.Preset_Katana_Default", out var tid));
        Assert.Equal((TweakDBID)"Items.Preset_Katana_Default", tid);

        var updatedRef = RedPropertyEditor.CreateRedRef(
            typeof(CResourceAsyncReference<IMaterial>),
            (ResourcePath)"base\\materials\\test.mi",
            InternalEnums.EImportFlags.Soft);
        var typedRef = Assert.IsType<CResourceAsyncReference<IMaterial>>(updatedRef);
        Assert.Equal((ResourcePath)"base\\materials\\test.mi", typedRef.DepotPath);
        Assert.Equal(InternalEnums.EImportFlags.Soft, typedRef.Flags);

        var materialSubtypes = WolvenKit.Desktop.Services.ProjectPackHelper.GetConcreteSubtypes(typeof(IMaterial));
        Assert.Contains(typeof(CMaterialInstance), materialSubtypes);
        Assert.Contains(typeof(meshMeshParamWaterPatchData), WolvenKit.Desktop.Services.ProjectPackHelper.GetConcreteSubtypes(typeof(meshMeshParameter)));

        Assert.True(RedPropertyEditor.TryParseEditableValue(new FixedPoint(), "12.5", out var fp));
        Assert.InRange((float)(FixedPoint)fp, 12.49f, 12.51f);

        var cruid1 = RedPropertyEditor.GenerateRandomCruid();
        var cruid2 = RedPropertyEditor.GenerateRandomCruid();
        Assert.NotEqual((CRUID)0UL, cruid1);
        Assert.NotEqual(cruid1, cruid2);
    }

    [Fact]
    public async Task AbstractArrayItemsHandlesBuffersJsonCopyPasteAndSaveAsRoundTrip()
    {
        using var profile = new ReaderTestProfile();
        var tempDir = Directory.CreateTempSubdirectory("wk-cr2w-full-");
        try
        {
            using var host = GenericHost.CreateHostBuilder([]).Build();
            var cr2wTools = host.Services.GetRequiredService<Cr2WTools>();
            var shell = host.Services.GetRequiredService<AppViewModel>();
            var parser = host.Services.GetRequiredService<Red4ParserService>();

            var filePath = Path.Combine(tempDir.FullName, "full_edit.mesh");
            var saveAsPath = Path.Combine(tempDir.FullName, "full_edit_copy.mesh");
            var mesh = new CMesh();
            mesh.LocalMaterialBuffer.Materials = [];
            Assert.True(cr2wTools.WriteCr2W(new CR2WFile { RootChunk = mesh }, filePath));

            var doc = await shell.OpenLocalFileAsync(filePath);
            Assert.NotNull(doc);
            var rootMesh = Assert.IsType<CMesh>(doc!.Cr2wFile.RootChunk);

            // 1. Add concrete subtype CMaterialInstance to abstract array:IMaterial
            var mat = (CMaterialInstance)RedTypeManager.CreateRedType(typeof(CMaterialInstance));
            mat.BaseMaterial = new CResourceReference<IMaterial>("base\\materials\\glass.mt");
            rootMesh.LocalMaterialBuffer.Materials ??= [];
            rootMesh.LocalMaterialBuffer.Materials.Add(mat);

            // 2. Add handle:meshMeshParameter with concrete subtype
            var paramHandle = (IRedBaseHandle)RedTypeManager.CreateRedType(typeof(CHandle<meshMeshParameter>));
            paramHandle.SetValue((RedBaseClass)RedTypeManager.CreateRedType(typeof(meshMeshParamWaterPatchData)));
            rootMesh.Parameters.Add((CHandle<meshMeshParameter>)paramHandle);

            // 3. Copy & Paste chunk via RedJsonSerializer
            var serialized = WolvenKit.RED4.CR2W.JSON.RedJsonSerializer.Serialize(mat);
            var pasted = Assert.IsType<CMaterialInstance>(WolvenKit.RED4.CR2W.JSON.RedJsonSerializer.Deserialize(typeof(CMaterialInstance), serialized));
            Assert.Equal((ResourcePath)"base\\materials\\glass.mt", pasted.BaseMaterial.DepotPath);

            // 4. DataBuffer SetBytes / GetBytes
            var rawPayload = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
            var buf = new DataBuffer();
            buf.Buffer.SetBytes(rawPayload);
            Assert.Equal(rawPayload, buf.Buffer.GetBytes());

            // 5. Save & Save As
            doc.SetIsDirty(true);
            await doc.Save(null);
            Assert.False(doc.IsDirty);
            Assert.True(doc.SaveSync(null, saveAsPath));
            Assert.True(File.Exists(saveAsPath));

            using var fs = File.OpenRead(saveAsPath);
            Assert.True(parser.TryReadRed4File(fs, out var reloaded));
            var reloadedMesh = Assert.IsType<CMesh>(reloaded!.RootChunk);
            Assert.Single(reloadedMesh.Parameters);
            Assert.IsType<meshMeshParamWaterPatchData>(reloadedMesh.Parameters[0].Chunk);

            shell.CloseFile(doc);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public void JsonConversionAndArchiveWriterRoundTripWorkInProcess()
    {
        using var profile = new ReaderTestProfile();
        WolvenKit.Codec.NativeCodecBackendFactory.CreateCurrent().EnsureInstalled();
        var tempDir = Directory.CreateTempSubdirectory("wk-pack-json-");
        try
        {
            using var host = GenericHost.CreateHostBuilder([]).Build();
            var cr2wTools = host.Services.GetRequiredService<Cr2WTools>();
            var parser = host.Services.GetRequiredService<Red4ParserService>();
            var hashService = host.Services.GetRequiredService<WolvenKit.Common.Services.IHashService>();
            var logger = host.Services.GetRequiredService<WolvenKit.Core.Interfaces.ILoggerService>();

            var modDir = Path.Combine(tempDir.FullName, "source", "archive");
            var meshPath = Path.Combine(modDir, "base", "test_pack.mesh");
            Directory.CreateDirectory(Path.GetDirectoryName(meshPath)!);

            var original = new CR2WFile
            {
                RootChunk = new CMesh
                {
                    ForceLoadAllAppearances = true,
                    ObjectType = Enums.ERenderObjectType.ROT_MainPlayer
                }
            };
            Assert.True(cr2wTools.WriteCr2W(original, meshPath));

            // 1. JSON round-trip via upstream RedJsonSerializer
            var json = WolvenKit.RED4.CR2W.JSON.RedJsonSerializer.Serialize(new WolvenKit.Common.Conversion.RedFileDto(original));
            Assert.Contains("ROT_MainPlayer", json, StringComparison.Ordinal);
            var fromJson = WolvenKit.RED4.CR2W.JSON.RedJsonSerializer.Deserialize<WolvenKit.Common.Conversion.RedFileDto>(json);
            Assert.NotNull(fromJson?.Data);
            var jsonMesh = Assert.IsType<CMesh>(fromJson!.Data!.RootChunk);
            Assert.True((bool)jsonMesh.ForceLoadAllAppearances);
            Assert.Equal(Enums.ERenderObjectType.ROT_MainPlayer, (Enums.ERenderObjectType)jsonMesh.ObjectType);

            // 2. Pack Mod round-trip via upstream ArchiveWriter
            var archivePath = Path.Combine(tempDir.FullName, "packed", "test.archive");
            Directory.CreateDirectory(Path.GetDirectoryName(archivePath)!);
            var writer = new WolvenKit.RED4.Archive.IO.ArchiveWriter(hashService, logger);
            using (var fs = File.Create(archivePath))
            {
                Assert.True(writer.WriteArchive(new DirectoryInfo(modDir), fs));
            }
            Assert.True(new FileInfo(archivePath).Length > 0);

            // Read back packed archive with upstream ArchiveReader
            var reader = new WolvenKit.RED4.Archive.IO.ArchiveReader();
            Assert.Equal(WolvenKit.RED4.Archive.IO.EFileReadErrorCodes.NoError, reader.ReadArchive(archivePath, hashService, out var readArchive));
            Assert.NotNull(readArchive);
            Assert.Single(readArchive!.Files);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task CVariant_DynamicClass_EmbeddedFiles_And_PackInstallResources_WorkEndToEnd()
    {
        // 1. CVariant unwrapping, formatting, and parsing (CMaterialInstance parameters)
        var floatVariant = new CVariant { Value = (CFloat)1.5f };
        Assert.True(RedPropertyEditor.IsEditableType(floatVariant));
        Assert.Equal("1.5", RedPropertyEditor.FormatEditableText(floatVariant));
        Assert.True(RedPropertyEditor.TryParseEditableValue(floatVariant, "2.75", out var parsedFloatVariant));
        var unwrappedFloat = Assert.IsType<CFloat>(Assert.IsType<CVariant>(parsedFloatVariant).Value);
        Assert.Equal(2.75f, (float)unwrappedFloat);

        var colorVariant = new CVariant { Value = new CColor { Red = 10, Green = 20, Blue = 30, Alpha = 255 } };
        Assert.True(RedPropertyEditor.IsEditableType(colorVariant));
        Assert.Equal("#0A141EFF", RedPropertyEditor.FormatEditableText(colorVariant));
        Assert.True(RedPropertyEditor.TryParseEditableValue(colorVariant, "#FF8040CC", out var parsedColorVariant));
        var unwrappedColor = Assert.IsType<CColor>(Assert.IsType<CVariant>(parsedColorVariant).Value);
        Assert.Equal((byte)0xFF, (byte)unwrappedColor.Red);
        Assert.Equal((byte)0x80, (byte)unwrappedColor.Green);
        Assert.Equal((byte)0xCC, (byte)unwrappedColor.Alpha);

        var refVariant = new CVariant
        {
            Value = new CResourceReference<CBitmapTexture>("base\\textures\\test.xbm")
        };
        Assert.True(RedPropertyEditor.IsEditableType(refVariant));
        Assert.IsAssignableFrom<IRedRef>(RedPropertyEditor.UnwrapData(refVariant));

        // 2. IDynamicClass dynamic properties (e.g., DynamicBaseClass)
        var dyn = new DynamicBaseClass();
        dyn.AddDynamicProperty("customScalar", typeof(CFloat));
        dyn.SetProperty("customScalar", (CFloat)42.0f);
        Assert.Equal(42.0f, (float)Assert.IsType<CFloat>(dyn.GetProperty("customScalar")));
        dyn.RemoveDynamicProperty("customScalar");
        Assert.DoesNotContain("customScalar", dyn.GetDynamicPropertyNames());

        // 3. EmbeddedFiles add/delete + save round-trip + Pack/Install with source/resources
        var tempDir = Directory.CreateTempSubdirectory("wk-cr2w-full-");
        try
        {
            using var host = GenericHost.CreateHostBuilder([]).Build();
            var services = host.Services;
            var cr2wTools = services.GetRequiredService<Cr2WTools>();
            var parser = services.GetRequiredService<Red4ParserService>();
            var hashService = services.GetRequiredService<WolvenKit.Common.Services.IHashService>();
            var logger = services.GetRequiredService<WolvenKit.Core.Interfaces.ILoggerService>();
            var shell = services.GetRequiredService<AppViewModel>();

            var projectRoot = Path.Combine(tempDir.FullName, "proj");
            var modDir = Path.Combine(projectRoot, "source", "archive");
            var resourcesDir = Path.Combine(projectRoot, "source", "resources");
            Directory.CreateDirectory(Path.Combine(modDir, "base", "test"));
            Directory.CreateDirectory(Path.Combine(resourcesDir, "r6", "tweaks"));
            Directory.CreateDirectory(Path.Combine(resourcesDir, "archive", "pc", "mod"));

            var meshPath = Path.Combine(modDir, "base", "test", "with_embedded.mesh");
            var original = new CR2WFile { RootChunk = new CMesh() };
            Assert.True(cr2wTools.WriteCr2W(original, meshPath));

            var doc = await shell.OpenLocalFileAsync(meshPath);
            Assert.NotNull(doc);
            doc!.Cr2wFile.EmbeddedFiles.Add(new WolvenKit.RED4.Archive.CR2W.CR2WEmbedded
            {
                FileName = "base\\test\\embedded_mat.mi",
                Content = new CMaterialInstance()
            });
            doc.PopulateItems(true);
            Assert.Equal(2, doc.TabItemViewModels.Count);
            doc.SetIsDirty(true);
            await doc.Save(null);
            Assert.False(doc.IsDirty);

            using (var fs = File.OpenRead(meshPath))
            {
                Assert.True(parser.TryReadRed4File(fs, out var reread));
                Assert.NotNull(reread);
                Assert.Single(reread!.EmbeddedFiles);
                Assert.IsType<CMaterialInstance>(reread.EmbeddedFiles[0].Content);
            }

            // Pack with both source/archive and source/resources
            File.WriteAllText(Path.Combine(resourcesDir, "r6", "tweaks", "my_mod.yaml"), "Items.Test: {}\n");
            File.WriteAllText(Path.Combine(resourcesDir, "archive", "pc", "mod", "my_mod.archive.xl"), "factories: []\n");

            var (archivePath, copiedResources) = WolvenKit.Desktop.Services.ProjectPackHelper.PackProjectToDirectory(projectRoot, "my_mod", hashService, logger);
            Assert.NotNull(archivePath);
            Assert.True(File.Exists(archivePath!));
            Assert.Equal(2, copiedResources);
            Assert.True(File.Exists(Path.Combine(projectRoot, "packed", "r6", "tweaks", "my_mod.yaml")));
            Assert.True(File.Exists(Path.Combine(projectRoot, "packed", "archive", "pc", "mod", "my_mod.archive.xl")));

            // Install into a macOS-layout game root (maps archive/pc/mod -> archive/Mac/mod)
            var macGameRoot = Path.Combine(tempDir.FullName, "mac-game");
            Directory.CreateDirectory(Path.Combine(macGameRoot, "archive", "Mac"));
            var installedCount = WolvenKit.Desktop.Services.ProjectPackHelper.InstallPackedToGame(Path.Combine(projectRoot, "packed"), macGameRoot);
            Assert.Equal(3, installedCount);
            Assert.True(File.Exists(Path.Combine(macGameRoot, "archive", "Mac", "mod", "my_mod.archive")));
            Assert.True(File.Exists(Path.Combine(macGameRoot, "archive", "Mac", "mod", "my_mod.archive.xl")));
            Assert.True(File.Exists(Path.Combine(macGameRoot, "r6", "tweaks", "my_mod.yaml")));
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task NewFileViewModel_LoadsAllUpstreamCategoriesAndCreatesValidCr2wAndScriptFiles()
    {
        var tempDir = Directory.CreateTempSubdirectory("wk-newfile-");
        try
        {
            using var host = GenericHost.CreateHostBuilder([]).Build();
            var parser = host.Services.GetRequiredService<Red4ParserService>();

            var vm = new WolvenKit.App.ViewModels.Dialogs.NewFileViewModel(
                tempDir.FullName,
                "MyAwesomeMod",
                authorName: "Ant1Van",
                targetFolderRelative: "source/archive/base/my_mod");

            Assert.Equal(4, vm.Categories.Count);
            var cr2wCat = Assert.Single(vm.Categories, c => c.Name == "CR2W Files");
            Assert.NotNull(cr2wCat.Files);
            Assert.True(cr2wCat.Files!.Count >= 80, $"Expected 80+ upstream CR2W file types, got {cr2wCat.Files.Count}");

            // 1. Create a CR2W .mi material instance inside target folder and verify with Red4ParserService
            var miDef = Assert.Single(cr2wCat.Files, f => f.Extension == "mi");
            vm.SelectedFile = miDef;
            Assert.True(vm.CanCreate);
            Assert.Contains(Path.Combine("source", "archive", "base", "my_mod"), vm.FullPath!, StringComparison.Ordinal);
            var miPath = await vm.CreateFileAsync();
            Assert.True(File.Exists(miPath));
            using (var fs = File.OpenRead(miPath))
            {
                Assert.True(parser.TryReadRed4File(fs, out var parsed));
                Assert.NotNull(parsed);
                Assert.IsType<CMaterialInstance>(parsed!.RootChunk);
            }

            // Duplicate name detection
            vm.FileName = Path.GetFileName(miPath);
            Assert.False(vm.CanCreate);
            Assert.Equal("Filename already in use", vm.WhyNotCreate);

            // 2. Create a CR2W .mesh file
            var meshDef = Assert.Single(cr2wCat.Files, f => f.Extension == "mesh");
            vm.SelectedFile = meshDef;
            var meshPath = await vm.CreateFileAsync();
            Assert.True(File.Exists(meshPath));
            using (var fs = File.OpenRead(meshPath))
            {
                Assert.True(parser.TryReadRed4File(fs, out var parsed));
                Assert.IsType<CMesh>(parsed!.RootChunk);
            }

            // 3. Create TweakXL, ArchiveXL, Redscript, and CET Lua files
            var tweakDef = Assert.Single(vm.Categories.Single(c => c.Name == "TweakDB").Files!);
            vm.SelectedFile = tweakDef;
            vm.UseAuthorNameAsSubfolder = true;
            var tweakPath = await vm.CreateFileAsync();
            Assert.True(File.Exists(tweakPath));
            Assert.Contains(Path.Combine("r6", "tweaks", "Ant1Van"), tweakPath, StringComparison.Ordinal);

            var xlDef = Assert.Single(vm.Categories.Single(c => c.Name == "ArchiveXL").Files!);
            vm.SelectedFile = xlDef;
            var xlPath = await vm.CreateFileAsync();
            Assert.True(File.Exists(xlPath));
            Assert.EndsWith("MyAwesomeMod.archive.xl", xlPath, StringComparison.OrdinalIgnoreCase);

            var scripts = vm.Categories.Single(c => c.Name == "Scripts").Files!;
            vm.SelectedFile = Assert.Single(scripts, f => f.Extension == "reds");
            var redsPath = await vm.CreateFileAsync();
            Assert.True(File.Exists(redsPath));
            Assert.Contains(Path.Combine("r6", "scripts"), redsPath, StringComparison.Ordinal);

            vm.SelectedFile = Assert.Single(scripts, f => f.Extension == "lua");
            var luaPath = await vm.CreateFileAsync();
            Assert.True(File.Exists(luaPath));
            Assert.Contains(Path.Combine("cyber_engine_tweaks", "mods", "MyAwesomeMod"), luaPath, StringComparison.Ordinal);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }
}
