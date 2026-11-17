using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using WolvenKit.Projects;
using Xunit;
using Xunit.Abstractions;

namespace WolvenKit.Tests;

[SupportedOSPlatform("windows")]
public class WindowsProjectAclTests(ITestOutputHelper output)
{
    [WindowsTheory]
    [InlineData("inherited")]
    [InlineData("unprotected")]
    [InlineData("protected")]
    [InlineData("no-aap")]
    public async Task A06PreservesProjectAclAndXmlAcrossRepeatedSaves(string scenario)
    {
        using var fixture = new Fixture();
        var inheritedSid = new SecurityIdentifier(scenario == "no-aap" ? "S-1-15-2-1" : "S-1-5-7");
        if (scenario is "inherited" or "no-aap")
        {
            var directory = new DirectoryInfo(fixture.Root);
            var access = directory.GetAccessControl();
            access.AddAccessRule(new FileSystemAccessRule(inheritedSid, FileSystemRights.ReadAndExecute,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            directory.SetAccessControl(access);
        }
        var project = await fixture.CreateAsync();
        if (scenario is "inherited" or "no-aap")
        {
            var inherited = new RawSecurityDescriptor(Fixture.Security(fixture.File), 0);
            Assert.Contains(inherited.DiscretionaryAcl!.OfType<KnownAce>(), ace =>
                ace.SecurityIdentifier == inheritedSid && ace.AceFlags.HasFlag(AceFlags.Inherited));
        }
        if (scenario is "protected" or "no-aap")
        {
            var file = new FileInfo(fixture.File);
            var access = file.GetAccessControl();
            access.SetAccessRuleProtection(true, false);
            using var identity = WindowsIdentity.GetCurrent();
            access.AddAccessRule(new FileSystemAccessRule(identity.User!, FileSystemRights.FullControl, AccessControlType.Allow));
            access.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier("S-1-5-7"),
                FileSystemRights.ReadData, AccessControlType.Deny));
            file.SetAccessControl(access);
        }
        var descriptor = Fixture.Security(fixture.File);
        var sd = new RawSecurityDescriptor(descriptor, 0);
        Assert.Equal(scenario is "protected" or "no-aap", sd.ControlFlags.HasFlag(ControlFlags.DiscretionaryAclProtected));
        var identityBefore = Fixture.Identity(fixture.File);
        Assert.Equal(identityBefore, project.WindowsIdentity);
        if (scenario == "no-aap")
            Assert.DoesNotContain(sd.DiscretionaryAcl!.OfType<KnownAce>(), ace => ace.SecurityIdentifier.Value == "S-1-15-2-1");

        for (var version = 1; version <= 2; version++)
        {
            var changed = project.Metadata with { Version = version.ToString() };
            project = await fixture.Store.SaveAsync(project, changed);
            Assert.Null(WindowsProjectFileAccess.DescribeSecurityDifferences(descriptor, Fixture.Security(fixture.File)));
            Assert.Equal(identityBefore, Fixture.Identity(fixture.File));
            Assert.Equal(identityBefore, project.WindowsIdentity);
            Assert.Equal(changed.Version, (await fixture.Store.OpenAsync(fixture.File)).Metadata.Version);
            fixture.AssertNoStaging();
        }
    }

    [WindowsFact]
    public async Task A06MidWriteFaultLeavesVerifiedPrivateBackup()
    {
        using var fixture = new Fixture();
        var project = await fixture.CreateAsync();
        var original = File.ReadAllBytes(fixture.File);
        var originalSecurity = Fixture.Security(fixture.File);
        var originalIdentity = Fixture.Identity(fixture.File);
        var fault = new IOException("Injected after the first XML write.");
        var error = await Assert.ThrowsAsync<WindowsProjectRecoveryException>(() =>
            fixture.Store.SaveWindowsDiagnosticAsync(project, project.Metadata with { Version = "2" },
                afterFirstWrite: () => throw fault));

        Assert.Same(fault, error.InnerException);
        Assert.Equal(original, File.ReadAllBytes(error.BackupPath));
        Assert.False(original.AsSpan().SequenceEqual(File.ReadAllBytes(fixture.File)));
        Assert.Equal(originalIdentity, Fixture.Identity(fixture.File));
        Assert.Null(WindowsProjectFileAccess.DescribeSecurityDifferences(originalSecurity, Fixture.Security(fixture.File)));
        var descriptor = new RawSecurityDescriptor(Fixture.Security(error.BackupPath), 0);
        using var user = WindowsIdentity.GetCurrent();
        Assert.True(descriptor.ControlFlags.HasFlag(ControlFlags.DiscretionaryAclProtected));
        var ace = Assert.IsType<CommonAce>(Assert.Single(descriptor.DiscretionaryAcl!.Cast<GenericAce>()));
        Assert.Equal(user.User, ace.SecurityIdentifier);
        Assert.Equal(AceFlags.None, ace.AceFlags);
        Assert.Equal(AceQualifier.AccessAllowed, ace.AceQualifier);
        Assert.Equal((int)FileSystemRights.FullControl, ace.AccessMask);
        Assert.Equal(user.User, descriptor.Owner);
        output.WriteLine($"Verified recovery of {original.Length} bytes after interrupted XML write.");
        File.WriteAllBytes(fixture.File, File.ReadAllBytes(error.BackupPath));
        Assert.Equal(project.Fingerprint, (await fixture.Store.OpenAsync(fixture.File)).Fingerprint);
        File.Delete(error.BackupPath);
    }

    [WindowsFact]
    public async Task A06AccessDenialPreservesOriginal()
    {
        using var fixture = new Fixture();
        var project = await fixture.CreateAsync();
        var original = File.ReadAllBytes(fixture.File);
        var descriptor = Fixture.Security(fixture.File);
        var file = new FileInfo(fixture.File);
        var denied = file.GetAccessControl(AccessControlSections.Access);
        using var current = WindowsIdentity.GetCurrent();
        denied.AddAccessRule(new FileSystemAccessRule(current.User!, FileSystemRights.ReadData, AccessControlType.Deny));
        file.SetAccessControl(denied);
        try
        {
            Assert.Throws<UnauthorizedAccessException>(() => File.ReadAllBytes(fixture.File));
            var deniedError = await Assert.ThrowsAsync<IOException>(() =>
                fixture.Store.SaveAsync(project, project.Metadata with { Version = "2" }));
            Assert.Equal(5, Assert.IsType<Win32Exception>(deniedError.InnerException).NativeErrorCode);
        }
        finally
        {
            // Loading the descriptor into a new FileSecurity marks the Access section for persistence.
            var restore = new FileSecurity();
            restore.SetSecurityDescriptorBinaryForm(descriptor, AccessControlSections.Access);
            file.SetAccessControl(restore);
        }
        Assert.Equal(original, File.ReadAllBytes(fixture.File));
        fixture.AssertNoStaging();
    }

    [WindowsFact]
    public async Task A06SharingViolationPreservesOriginal()
    {
        using var fixture = new Fixture();
        var project = await fixture.CreateAsync();
        var original = File.ReadAllBytes(fixture.File);
        var changed = project.Metadata with { Version = "2" };
        using (var locked = File.Open(fixture.File, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var blocked = await Assert.ThrowsAsync<IOException>(() =>
                fixture.Store.SaveAsync(project, changed));
            Assert.Equal(32, Assert.IsType<Win32Exception>(blocked.InnerException).NativeErrorCode);
        }
        Assert.Equal(original, File.ReadAllBytes(fixture.File));
        fixture.AssertNoStaging();
    }

    [WindowsFact]
    public void A06DistinguishesDescriptorMetadataFromAccessChanges()
    {
        var original = Bytes("O:SYG:SYD:AI(A;ID;FR;;;SY)");
        Assert.Null(WindowsProjectFileAccess.DescribeSecurityDifferences(original, original));
        var flagsOnly = WindowsProjectFileAccess.DescribeSecurityDifferences(
            original, Bytes("O:SYG:SYD:PAI(A;ID;FR;;;SY)"));
        Assert.Contains("DiscretionaryAclProtected", flagsOnly);
        Assert.DoesNotContain("ACE[", flagsOnly);
        var accessChanges = WindowsProjectFileAccess.DescribeSecurityDifferences(
            original, Bytes("O:BAG:BAD:AI(A;;FA;;;SY)(A;;FR;;;AC)"));
        Assert.Contains("owner", accessChanges);
        Assert.Contains("group", accessChanges);
        Assert.Contains("ACE count", accessChanges);
        Assert.Contains("Inherited", accessChanges);
        Assert.Contains("S-1-15-2-1", accessChanges);

        static byte[] Bytes(string sddl)
        {
            var sd = new RawSecurityDescriptor(sddl);
            var buffer = new byte[sd.BinaryLength];
            sd.GetBinaryForm(buffer, 0);
            return buffer;
        }
    }

    [WindowsFact]
    public async Task A06PreWriteCancellationFaultAndExternalEditPreserveRecoverableBytes()
    {
        using var fixture = new Fixture();
        var project = await fixture.CreateAsync();
        var original = File.ReadAllBytes(fixture.File);
        var changed = project.Metadata with { Version = "2" };
        using (var cancellation = new CancellationTokenSource())
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Store.SaveWindowsDiagnosticAsync(
                project, changed, _ => cancellation.Cancel(), cancellation.Token));
        Assert.Equal(original, File.ReadAllBytes(fixture.File));
        fixture.AssertNoStaging();

        var failure = new IOException("Injected before truncating the original.");
        Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() =>
            fixture.Store.SaveWindowsDiagnosticAsync(project, changed, _ => throw failure)));
        Assert.Equal(original, File.ReadAllBytes(fixture.File));
        fixture.AssertNoStaging();

        File.AppendAllText(fixture.File, "\n");
        var edited = File.ReadAllBytes(fixture.File);
        await Assert.ThrowsAsync<IOException>(() => fixture.Store.SaveAsync(project, changed));
        Assert.Equal(edited, File.ReadAllBytes(fixture.File));
        fixture.AssertNoStaging();
    }

    [WindowsFact]
    public async Task A06RejectsHardLinksAndTargetIdentitySubstitution()
    {
        using var fixture = new Fixture();
        var project = await fixture.CreateAsync();
        var changed = project.Metadata with { Version = "2" };
        var original = File.ReadAllBytes(fixture.File);
        var alias = Path.Combine(fixture.Root, "alias.cpmodproj");
        Assert.True(CreateHardLink(alias, fixture.File, IntPtr.Zero), $"Win32 {Marshal.GetLastPInvokeError()}");
        await Assert.ThrowsAsync<IOException>(() => fixture.Store.SaveAsync(project, changed));
        Assert.Equal(original, File.ReadAllBytes(alias));
        File.Delete(alias);
        File.Move(fixture.File, alias);
        File.WriteAllBytes(fixture.File, original);
        var changedIdentity = await Assert.ThrowsAsync<IOException>(() =>
            fixture.Store.SaveAsync(project, changed));
        Assert.Contains("identity changed", changedIdentity.Message);
        Assert.Equal(original, File.ReadAllBytes(alias));
        Assert.Equal(original, File.ReadAllBytes(fixture.File));

        var replacement = await fixture.Store.OpenAsync(fixture.File);
        var blockedName = Path.Combine(fixture.Root, "blocked.cpmodproj");
        await fixture.Store.SaveWindowsDiagnosticAsync(replacement, changed, _ =>
            Assert.ThrowsAny<IOException>(() => File.Move(fixture.File, blockedName)));
        Assert.False(File.Exists(blockedName));
        fixture.AssertNoStaging();
    }

    [WindowsFact]
    public async Task A06CancellationAfterFirstWriteCompletesInsteadOfReportingRollback()
    {
        using var fixture = new Fixture();
        using var cancellation = new CancellationTokenSource();
        var project = await fixture.CreateAsync();
        var saved = await fixture.Store.SaveWindowsDiagnosticAsync(project, project.Metadata with { Version = "2" },
            token: cancellation.Token, afterFirstWrite: cancellation.Cancel);
        Assert.Equal("2", saved.Metadata.Version);
        Assert.Equal("2", (await fixture.Store.OpenAsync(fixture.File)).Metadata.Version);
        fixture.AssertNoStaging();
    }

    [WindowsFact]
    public async Task A06IncompatibleAttributesAndUnexpectedPathsAreRefused()
    {
        using var fixture = new Fixture();
        var project = await fixture.CreateAsync();
        var bytes = File.ReadAllBytes(fixture.File);
        var changed = project.Metadata with { Version = "2" };
        var attributes = File.GetAttributes(fixture.File);
        File.SetAttributes(fixture.File, attributes | FileAttributes.ReadOnly);
        try
        {
            await Assert.ThrowsAsync<IOException>(() =>
                fixture.Store.SaveAsync(project, changed));
        }
        finally { File.SetAttributes(fixture.File, attributes); }
        Assert.Throws<UnauthorizedAccessException>(() => WindowsProjectFileAccess.ValidateLocalNtfsPath(
            fixture.File + ":hidden.cpmodproj"));
        Assert.Equal(bytes, File.ReadAllBytes(fixture.File));
        fixture.AssertNoStaging();
    }

    [WindowsFact]
    public async Task A06RejectsJunctionParents()
    {
        using var fixture = new Fixture();
        var project = await fixture.CreateAsync();
        var original = File.ReadAllBytes(fixture.File);
        var junction = Path.Combine(fixture.Root, "junction");
        using var process = Process.Start(new ProcessStartInfo("cmd.exe")
        {
            ArgumentList = { "/d", "/c", "mklink", "/j", junction, fixture.Root },
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
        })!;
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, await process.StandardError.ReadToEndAsync());
        try
        {
            var alias = project with { FilePath = Path.Combine(junction, Path.GetFileName(fixture.File)) };
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                fixture.Store.SaveAsync(alias, project.Metadata with { Version = "2" }));
            Assert.Equal(original, File.ReadAllBytes(fixture.File));
            fixture.AssertNoStaging();
        }
        finally { Directory.Delete(junction); }
    }

    private sealed class WindowsFactAttribute : FactAttribute
    {
        public WindowsFactAttribute()
        {
            if (!OperatingSystem.IsWindows()) Skip = "Requires a Windows NTFS runtime.";
        }
    }

    private sealed class WindowsTheoryAttribute : TheoryAttribute
    {
        public WindowsTheoryAttribute()
        {
            if (!OperatingSystem.IsWindows()) Skip = "Requires a Windows NTFS runtime.";
        }
    }

    [SupportedOSPlatform("windows")]
    private sealed class Fixture : IDisposable
    {
        private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("wk-a06-");
        public string Root => folder.FullName;
        public string File => Path.Combine(Root, "Example.cpmodproj");
        public ProjectStore Store { get; } = new([]);
        public Task<ProjectSession> CreateAsync() => ProjectFixture.CreateAsync(Store, File, new("Example", "Example"));

        public static byte[] Security(string path)
        {
            using var handle = System.IO.File.OpenHandle(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            return WindowsProjectFileAccess.ReadSecurity(handle);
        }

        public static WindowsProjectFileAccess.FileIdentity Identity(string path)
        {
            using var handle = System.IO.File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return WindowsProjectFileAccess.GetIdentity(handle, directory: false);
        }

        public void AssertNoStaging() => Assert.Empty(Directory.GetFiles(Root, ".wk-*"));

        public void Dispose()
        {
            if (!Directory.EnumerateFiles(Root, ".wk-*.bak").Any())
                folder.Delete(recursive: true);
        }
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string link, string source, IntPtr reserved);
}
