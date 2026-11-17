using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;
using WolvenKit.Projects;
using Xunit;

namespace WolvenKit.Tests;

[SupportedOSPlatform("windows")]
public sealed class WindowsWorkspaceTests
{
    [WindowsFact]
    public async Task NewProjectPublishesExactTreeAndReopensThroughProjectStore()
    {
        using var fixture = new Fixture();
        var store = new ProjectStore([]);
        var session = await store.CreateNewAsync(fixture.Root, new("ExampleMod", "Display Name", Version: "1.0.0"));
        Assert.Equal(Path.Combine(fixture.Root, "ExampleMod", "ExampleMod.cpmodproj"), session.FilePath);
        var tree = Directory.EnumerateFileSystemEntries(session.RootPath, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(session.RootPath, path).Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { ".projectFiles", ".projectFiles/fileTreeState.json", "ExampleMod.cpmodproj",
            "source", "source/archive", "source/raw", "source/resources" }, tree);
        Assert.Equal("{}\r\n", File.ReadAllText(Path.Combine(session.RootPath, ".projectFiles", "fileTreeState.json")));
        Assert.Equal("Display Name", (await new ProjectStore([]).OpenAsync(session.FilePath)).Metadata.ModName);
    }

    [WindowsFact]
    public async Task NewProjectLateCollisionLeavesForeignTargetAndPreparedRecovery()
    {
        using var fixture = new Fixture();
        var target = Path.Combine(fixture.Root, "Mod");
        var store = new ProjectStore([]);
        var error = await Assert.ThrowsAsync<NewProjectCreationException>(() =>
            store.CreateNewAsync(fixture.Root, new("Mod", "Display"), default, () => File.WriteAllText(target, "foreign")));
        Assert.Equal("foreign", File.ReadAllText(target));
        Assert.Null(store.Current);
        var recovery = Assert.Single(error.RecoveryPaths);
        Assert.True(File.Exists(Path.Combine(recovery, "Mod.cpmodproj")));
        Assert.True(Directory.Exists(Path.Combine(recovery, "source", "raw")));
    }

    [WindowsFact]
    public async Task ProjectFolderAndUpstreamTemplatesUseOrdinaryApply()
    {
        using var fixture = new Fixture();
        var (store, session) = await fixture.Create();
        using var operations = store.OpenFileOperations();
        var folder = await operations.PreviewAsync([new(ProjectMutationKind.CreateFolder, "source/raw/empty")]);
        Assert.False(Directory.Exists(Path.Combine(session.SourcePath, "raw", "empty")));
        AssertCompleted(await operations.ApplyAsync(folder));
        var plan = await operations.PreviewAsync(Enum.GetValues<ProjectNewFileType>()
            .Select(type => new ProjectMutation(ProjectMutationKind.NewFile, "fixture", NewFile: type)).ToArray());
        var result = await operations.ApplyAsync(plan);
        AssertCompleted(result);
        var files = result.Items.Where(row => row.Kind == ProjectMutationKind.NewFile).ToArray();
        Assert.Equal(4, files.Length);
        Assert.All(files, item => Assert.Equal(0, new FileInfo(Path.Combine(session.RootPath, item.Destination!)).Length));
    }

    [WindowsTheory]
    [InlineData(1)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    public async Task CopyKeepBothAndCancelPreserveOccupiedTargets(int count)
    {
        using var fixture = new Fixture();
        var (store, session) = await fixture.Create();
        using var operations = store.OpenFileOperations();
        fixture.Write(session, "source/raw/source.txt", "source");
        var requests = Enumerable.Range(0, count).Select(i =>
        {
            fixture.Write(session, $"source/raw/at{i}.txt", "occupied");
            return new ProjectMutation(ProjectMutationKind.Copy, "source/raw/source.txt", $"source/raw/at{i}.txt");
        }).ToArray();
        var canceled = await operations.PreviewAsync(requests);
        Assert.All(canceled.Items, row => Assert.Equal(ProjectItemState.Conflict, row.State));
        Assert.Equal(ProjectOperationState.Canceled, (await operations.ApplyAsync(canceled,
            new Dictionary<int, ProjectConflictDecision> { [0] = ProjectConflictDecision.Cancel })).State);
        Assert.Equal(count + 1, Directory.GetFiles(Path.Combine(session.SourcePath, "raw")).Length);

        var plan = await operations.PreviewAsync(requests);
        var applied = await operations.ApplyAsync(plan, plan.Items.ToDictionary(row => row.Id, _ => ProjectConflictDecision.KeepBoth));
        Assert.True(applied.State == ProjectOperationState.Completed,
            string.Join(Environment.NewLine, applied.Items.Select(item => item.ToString())));
        foreach (var item in applied.Items)
            Assert.Equal("source", File.ReadAllText(Path.Combine(session.RootPath, item.Destination!)));
        Assert.All(requests, request => Assert.Equal("occupied", File.ReadAllText(Path.Combine(session.RootPath, request.Destination!))));
    }

    [WindowsFact]
    public async Task RenameCaseOnlyAndInternalMoveKeepFileIdentityAndBytes()
    {
        using var fixture = new Fixture();
        var (store, session) = await fixture.Create();
        using var operations = store.OpenFileOperations();
        var first = fixture.Write(session, "source/raw/Mixed.txt", "data");
        var original = Identity(first);
        var security = Security(first);
        var rename = await operations.PreviewAsync([new(ProjectMutationKind.Rename, "source/raw/Mixed.txt", "source/raw/mixed.txt")]);
        AssertCompleted(await operations.ApplyAsync(rename));
        Assert.Equal("mixed.txt", Path.GetFileName(Assert.Single(Directory.GetFiles(Path.Combine(session.SourcePath, "raw")))));

        var move = await operations.PreviewAsync([new(ProjectMutationKind.Move, "source/raw/mixed.txt", "source/resources/mixed.txt")]);
        AssertCompleted(await operations.ApplyAsync(move));
        var destination = Path.Combine(session.SourcePath, "resources", "mixed.txt");
        Assert.Equal(original, Identity(destination));
        Assert.Null(WindowsProjectFileAccess.DescribeSecurityDifferences(security, Security(destination)));
        Assert.Equal("data", File.ReadAllText(destination));

        Directory.CreateDirectory(Path.Combine(session.SourcePath, "raw", "Folder"));
        fixture.Write(session, "source/raw/Folder/child.txt", "child");
        var folder = await operations.PreviewAsync([new(ProjectMutationKind.Move, "source/raw/Folder", "source/resources/Folder")]);
        AssertCompleted(await operations.ApplyAsync(folder));
        Assert.Equal("child", File.ReadAllText(Path.Combine(session.SourcePath, "resources", "Folder", "child.txt")));
    }

    [WindowsFact]
    public async Task LateCollisionStaleSourceAndSharingViolationCannotOverwriteOrMove()
    {
        using var fixture = new Fixture();
        var (store, session) = await fixture.Create();
        using var operations = store.OpenFileOperations();
        var source = fixture.Write(session, "source/raw/source.txt", "old");
        ProjectMutation move = new(ProjectMutationKind.Move, "source/raw/source.txt", "source/resources/result.txt");
        var late = await operations.PreviewAsync([move]);
        var occupied = fixture.Write(session, "source/resources/result.txt", "occupied");
        Assert.NotEqual(ProjectOperationState.Completed, (await operations.ApplyAsync(late)).State);
        Assert.Equal("occupied", File.ReadAllText(occupied));
        File.Delete(occupied);

        var stale = await operations.PreviewAsync([move]);
        File.WriteAllText(source, "new");
        Assert.NotEqual(ProjectOperationState.Completed, (await operations.ApplyAsync(stale)).State);
        var locked = await operations.PreviewAsync([move]);
        using (File.Open(source, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.NotEqual(ProjectOperationState.Completed, (await operations.ApplyAsync(locked)).State);
        Assert.Equal("new", File.ReadAllText(source));
        Assert.False(File.Exists(occupied));
    }

    [WindowsFact]
    public async Task HardLinkJunctionAndChangedDestinationParentAreRejected()
    {
        using var fixture = new Fixture();
        var (store, session) = await fixture.Create();
        using var operations = store.OpenFileOperations();
        var file = fixture.Write(session, "source/raw/file.txt", "source");
        var hard = Path.Combine(session.SourcePath, "raw", "link.txt");
        Assert.True(CreateHardLink(hard, file, 0), $"CreateHardLink Win32 {Marshal.GetLastPInvokeError()}");
        var plan = await operations.PreviewAsync([new(ProjectMutationKind.Move, "source/raw/link.txt", "source/resources/link.txt")]);
        Assert.NotEqual(ProjectItemState.Ready, Assert.Single(plan.Items).State);
        Assert.Equal("source", File.ReadAllText(hard));
        File.Delete(hard);

        var restored = Path.Combine(session.SourcePath, "resources");
        var orphan = Path.Combine(session.SourcePath, "formerly-resources");
        var planned = await operations.PreviewAsync([new(ProjectMutationKind.Move, "source/raw/file.txt", "source/resources/file.txt")]);
        Directory.Move(restored, orphan);
        var external = Directory.CreateDirectory(Path.Combine(fixture.Root, "outside")).FullName;
        CreateJunction(restored, external);
        try
        {
            Assert.NotEqual(ProjectOperationState.Completed, (await operations.ApplyAsync(planned)).State);
            var junction = await operations.PreviewAsync([new(ProjectMutationKind.CreateFolder, "source/resources/inside")]);
            Assert.NotEqual(ProjectItemState.Ready, Assert.Single(junction.Items).State);
            Assert.Empty(Directory.EnumerateFileSystemEntries(external));
        }
        finally { Directory.Delete(restored); }
        Assert.Equal("source", File.ReadAllText(file));
    }

    [WindowsFact]
    public async Task DifferentCopyAclAndDeleteAccessDenialFailClosed()
    {
        using var fixture = new Fixture();
        var (store, session) = await fixture.Create();
        using var operations = store.OpenFileOperations();
        var file = new FileInfo(fixture.Write(session, "source/raw/source.txt", "data"));
        using var identity = WindowsIdentity.GetCurrent();
        var sid = identity.User!;
        var original = file.GetAccessControl();
        var restricted = file.GetAccessControl();
        var denial = new FileSystemAccessRule(sid, FileSystemRights.Delete, AccessControlType.Deny);
        restricted.AddAccessRule(denial);
        var parent = file.Directory!;
        var parentSecurity = parent.GetAccessControl();
        var parentDeny = new FileSystemAccessRule(sid, FileSystemRights.DeleteSubdirectoriesAndFiles, AccessControlType.Deny);
        parentSecurity.AddAccessRule(parentDeny);
        parent.SetAccessControl(parentSecurity);
        try
        {
            file.SetAccessControl(restricted);
            var copy = await operations.PreviewAsync([new(ProjectMutationKind.Copy, "source/raw/source.txt", "source/raw/copy.txt")]);
            Assert.Equal(ProjectOperationState.Unsupported, (await operations.ApplyAsync(copy)).State);
            Assert.False(File.Exists(Path.Combine(session.SourcePath, "raw", "copy.txt")));
            var move = await operations.PreviewAsync([new(ProjectMutationKind.Move, "source/raw/source.txt", "source/resources/moved.txt")]);
            Assert.NotEqual(ProjectOperationState.Completed, (await operations.ApplyAsync(move)).State);
            Assert.Equal("data", File.ReadAllText(file.FullName));
        }
        finally
        {
            restricted.RemoveAccessRuleSpecific(denial);
            file.SetAccessControl(restricted);
            parentSecurity.RemoveAccessRuleSpecific(parentDeny);
            parent.SetAccessControl(parentSecurity);
        }
        Assert.Equal(original.GetSecurityDescriptorSddlForm(AccessControlSections.Access),
            file.GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access));
    }

    [WindowsFact]
    public async Task ExternalCopyPreservesItsSourceAndExternalMoveReplaceAndDeleteStayUnavailable()
    {
        using var fixture = new Fixture();
        var (store, session) = await fixture.Create();
        using var operations = store.OpenFileOperations();
        var external = Directory.CreateDirectory(Path.Combine(fixture.Root, "Outside", "source", "raw"));
        var input = Path.Combine(external.FullName, "external.txt");
        File.WriteAllText(input, "outside");
        var copy = await operations.PreviewAsync([new(ProjectMutationKind.ExternalCopy, input, "source/raw/copied.txt")]);
        AssertCompleted(await operations.ApplyAsync(copy));
        Assert.Equal("outside", File.ReadAllText(input));
        var move = await operations.PreviewAsync([new(ProjectMutationKind.ExternalMove, input, "source/raw/moved.txt")]);
        Assert.NotEqual(ProjectItemState.Ready, Assert.Single(move.Items).State);
        var replace = await operations.PreviewAsync([new(ProjectMutationKind.ExternalCopy, input, "source/raw/copied.txt")]);
        Assert.Equal(ProjectOperationState.Unsupported, (await operations.ApplyAsync(replace, new Dictionary<int, ProjectConflictDecision>
            { [Assert.Single(replace.Items).Id] = ProjectConflictDecision.Replace })).State);
        var trash = await operations.PreviewAsync([new(ProjectMutationKind.Trash, "source/raw/copied.txt")]);
        Assert.Equal(ProjectOperationState.Unsupported, (await operations.ApplyAsync(trash)).State);
        Assert.True(File.Exists(Path.Combine(session.SourcePath, "raw", "copied.txt")));
    }

    [WindowsFact]
    public async Task SidecarSavesPreserveExistingIdentityAndExternalUpdatesAndLegacyBlocksWrites()
    {
        using var fixture = new Fixture();
        var (store, session) = await fixture.Create();
        using var state = store.OpenWorkspaceState(session);
        var file = Path.Combine(session.RootPath, ".projectFiles", "fileTreeState.json");
        var origin = Identity(file);
        var descriptor = Security(file);
        state.Expansion["raw"] = true;
        state.Save(state.Expansion, new(Folder: "raw", ListMode: true), true, true);
        Assert.Equal(origin, Identity(file));
        Assert.Null(WindowsProjectFileAccess.DescribeSecurityDifferences(descriptor, Security(file)));
        using var reopened = store.OpenWorkspaceState(session);
        Assert.True(reopened.Expansion["raw"]);
        Assert.True(reopened.Selection.ListMode);
        const string external = """{"external":true}""";
        File.WriteAllText(file, external);
        reopened.Expansion["raw"] = false;
        Assert.ThrowsAny<IOException>(() => reopened.Save(reopened.Expansion, new(), true, false));
        Assert.Equal(external, File.ReadAllText(file));

        var old = Path.Combine(session.RootPath, "fileTreeState.json");
        File.WriteAllText(old, "{}");
        Assert.ThrowsAny<IOException>(() => reopened.Save(reopened.Expansion, new(Folder: "archive"), false, true));
        Assert.Equal("{}", File.ReadAllText(old));
    }

    [WindowsFact]
    public async Task LegacyPreviewCancelAndApplyShareTheNtfsBackend()
    {
        using var fixture = new Fixture();
        var legacy = Path.Combine(fixture.Root, "Legacy");
        Directory.CreateDirectory(Path.Combine(legacy, "files", "tweaks"));
        var project = Path.Combine(legacy, "Legacy.cpmodproj");
        var xml = "<CP77Mod><Name>Legacy</Name></CP77Mod>";
        File.WriteAllText(project, xml);
        var source = Path.Combine(legacy, "files", "tweaks", "one.yaml");
        File.WriteAllText(source, "value");
        File.WriteAllText(Path.Combine(legacy, "fileTreeState.json"), "{}");
        var store = new ProjectStore([]);
        await store.OpenAsync(project);
        using var migration = store.OpenLegacyMigration();
        var plan = await migration.PreviewAsync(false);
        Assert.True(File.Exists(source));
        Assert.False(Directory.Exists(Path.Combine(legacy, "files", "resources")));
        Assert.Equal(ProjectOperationState.Canceled, (await migration.ApplyAsync(plan, false)).State);
        Assert.False(Directory.Exists(Path.Combine(legacy, ".projectFiles")));
        var applied = await migration.ApplyAsync(await migration.PreviewAsync(false), true);
        Assert.True(applied.State == ProjectOperationState.Completed,
            string.Join(Environment.NewLine, applied.Items.Select(item => item.ToString())));
        Assert.Equal("value", File.ReadAllText(Path.Combine(legacy, "files", "resources", "r6", "tweaks", "legacy", "one.yaml")));
        Assert.Equal("{}", File.ReadAllText(Path.Combine(legacy, ".projectFiles", "fileTreeState.json")));
        Assert.Equal(xml, File.ReadAllText(project));
    }

    private static void AssertCompleted(ProjectOperationResult result) =>
        Assert.True(result.State == ProjectOperationState.Completed,
            string.Join(Environment.NewLine, result.Items.Select(item => item.ToString())));

    private static WindowsProjectFileAccess.FileIdentity Identity(string path)
    {
        using var handle = WindowsProjectFileAccess.OpenFile(path, WindowsProjectFileAccess.ReadAttributes, FileShare.ReadWrite | FileShare.Delete);
        return WindowsProjectFileAccess.GetIdentity(handle, false);
    }

    private static byte[] Security(string path)
    {
        using var handle = WindowsProjectFileAccess.OpenFile(path, WindowsProjectFileAccess.ReadControl, FileShare.ReadWrite | FileShare.Delete);
        return WindowsProjectFileAccess.ReadSecurity(handle);
    }

    private static void CreateJunction(string path, string target)
    {
        Directory.CreateDirectory(path);
        using var handle = WindowsProjectFileAccess.OpenFile(path, WindowsProjectFileAccess.GenericWrite, FileShare.None, 0x02000000);
        var nt = Encoding.Unicode.GetBytes(@"\??\" + target);
        var display = Encoding.Unicode.GetBytes(target);
        var data = new byte[20 + nt.Length + display.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(data, 0xA0000003); // IO_REPARSE_TAG_MOUNT_POINT.
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(4), (ushort)(data.Length - 8));
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(10), (ushort)nt.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(12), (ushort)(nt.Length + 2));
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(14), (ushort)display.Length);
        nt.CopyTo(data, 16);
        display.CopyTo(data, 18 + nt.Length);
        Assert.True(DeviceIoControl(handle, 0x000900A4, data, (uint)data.Length, 0, 0, out _, 0),
            $"FSCTL_SET_REPARSE_POINT Win32 {Marshal.GetLastPInvokeError()}");
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CreateHardLink(string link, string source, nint reserved);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle file, uint control, byte[] input, uint size, nint output, uint capacity, out uint written, nint overlapped);

    private sealed class Fixture : IDisposable
    {
        private readonly Checkpoint4Fixture directory = new("wk-a07-ntfs-", Environment.GetEnvironmentVariable("WK_A07_NTFS_FIXTURE_ROOT"));
        internal string Root => directory.Path;
        internal async Task<(ProjectStore Store, ProjectSession Session)> Create()
        {
            var store = new ProjectStore([]);
            return (store, await store.CreateNewAsync(Root, new("Project", "Display")));
        }
        internal string Write(ProjectSession project, string relative, string content)
        {
            var full = Path.Combine(project.RootPath, relative);
            File.WriteAllText(full, content);
            return full;
        }
        public void Dispose() => directory.Dispose();
    }

    private sealed class WindowsFactAttribute : FactAttribute
    {
        public WindowsFactAttribute()
        {
            if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
                Skip = "Requires physical Windows x64 with local NTFS.";
        }
    }
    private sealed class WindowsTheoryAttribute : TheoryAttribute
    {
        public WindowsTheoryAttribute()
        {
            if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
                Skip = "Requires physical Windows x64 with local NTFS.";
        }
    }
}
