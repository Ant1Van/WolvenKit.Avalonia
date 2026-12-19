using System;
using System.Linq;
using WolvenKit.App.Services;
using WolvenKit.Codec;
using WolvenKit.Common.Services;
using WolvenKit.Core.Interfaces;
using WolvenKit.Desktop;
using WolvenKit.Modkit.RED4;
using WolvenKit.RED4.Types;
using Xunit;

namespace WolvenKit.Tests;

public class DependencyBoundaryTests
{
    [Fact]
    public void PortableApplicationAssembliesHaveNoWpfOrLegacySandboxReferences()
    {
        var assemblies = new[]
        {
            typeof(IHashService).Assembly,
            typeof(RedBaseClass).Assembly,
            typeof(WolvenKit.Common.IArchiveManager).Assembly,
            typeof(ModTools).Assembly,
            typeof(IProjectManager).Assembly,
            typeof(NativeCodecBackendFactory).Assembly,
            typeof(WolvenKit.Desktop.App).Assembly,
        };

        foreach (var assembly in assemblies)
        {
            var names = assembly.GetReferencedAssemblies().Select(n => n.Name ?? "").ToArray();
            Assert.DoesNotContain(names, n =>
                n.StartsWith("WolvenKit.Sandbox", StringComparison.Ordinal) ||
                n.StartsWith("WolvenKit.Worker", StringComparison.Ordinal) ||
                n is "PresentationFramework" or "PresentationCore" or "WindowsBase" or "System.Xaml" or "ReactiveUI.WPF");
        }
    }
}
