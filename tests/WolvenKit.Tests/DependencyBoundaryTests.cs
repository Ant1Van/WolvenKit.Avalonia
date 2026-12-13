using WolvenKit.Application;
using WolvenKit.App.Services;
using WolvenKit.Contracts;
using WolvenKit.Projects;
using Xunit;
namespace WolvenKit.Tests;

public class DependencyBoundaryTests
{
    [Fact]
    public void PortableApplicationAssembliesHaveNoWpfOrReaderSandboxReferences()
    {
        foreach (var assembly in new[] { typeof(ArchiveWorkspace).Assembly, typeof(ResourceDocument).Assembly, typeof(ProjectStore).Assembly, typeof(IProjectManager).Assembly })
        {
            var names = assembly.GetReferencedAssemblies().Select(n => n.Name ?? "").ToArray();
            Assert.DoesNotContain(names, n => n.StartsWith("WolvenKit.Sandbox", StringComparison.Ordinal) || n is "PresentationFramework" or "PresentationCore" or "WindowsBase" or "System.Xaml" or "ReactiveUI.WPF");
        }
    }
}
