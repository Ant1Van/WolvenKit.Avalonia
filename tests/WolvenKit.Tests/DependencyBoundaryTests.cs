using WolvenKit.Application;
using WolvenKit.Contracts;
using WolvenKit.Projects;
using Xunit;
namespace WolvenKit.Tests;

public class DependencyBoundaryTests
{
    [Fact]
    public void IndependentAssembliesReferenceNeitherAvaloniaWpfNorOriginalApp()
    {
        foreach (var assembly in new[] { typeof(ArchiveWorkspace).Assembly, typeof(ResourceDocument).Assembly, typeof(ProjectStore).Assembly })
        {
            var names = assembly.GetReferencedAssemblies().Select(n => n.Name ?? "").ToArray();
            Assert.DoesNotContain(names, n => n.StartsWith("Avalonia", StringComparison.Ordinal) || n.StartsWith("WolvenKit.Sandbox", StringComparison.Ordinal) || n is "PresentationFramework" or "PresentationCore" or "WindowsBase" or "System.Xaml" or "WolvenKit.App" or "WolvenKit.Common");
        }
    }
}
