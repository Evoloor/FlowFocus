using System.Text.RegularExpressions;
using System.Xml.Linq;
using FlowFocus.Presentation;
using FluentAssertions;

namespace FlowFocus.Tests.Presentation;

public partial class PresentationArchitectureLinterTests
{
    private static readonly string[] ForbiddenUiFragments =
    [
        "MudBlazor",
        "Microsoft.AspNetCore.Components",
        "Microsoft.JSInterop",
        "Microsoft.EntityFrameworkCore",
        "Microsoft.Maui",
        "FlowFocus.Data",
        "FlowFocus.Blazor",
        "FlowFocus.UI"
    ];

    [GeneratedRegex(@"//.*$|/\*[\s\S]*?\*/", RegexOptions.Multiline)]
    private static partial Regex CommentsRegex();

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "FlowFocus.Presentation")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Не удалось найти корень репозитория с FlowFocus.Presentation");
    }

    [Fact]
    public void PresentationCsproj_ShouldOnlyReferenceCoreAndCleanSdk()
    {
        var presentationDir = Path.Combine(FindRepoRoot(), "FlowFocus.Presentation");
        var csprojPath = Path.Combine(presentationDir, "FlowFocus.Presentation.csproj");
        File.Exists(csprojPath).Should().BeTrue();

        var rawXml = File.ReadAllText(csprojPath);
        var doc = XDocument.Parse(rawXml);

        var sdk = doc.Root?.Attribute("Sdk")?.Value ?? string.Empty;
        sdk.Should().Be("Microsoft.NET.Sdk");

        var frameworkRefs = doc.Descendants("FrameworkReference")
            .Select(e => e.Attribute("Include")?.Value ?? string.Empty)
            .ToList();
        frameworkRefs.Should().BeEmpty();

        var packageRefs = doc.Descendants("PackageReference")
            .Select(e => e.Attribute("Include")?.Value ?? string.Empty)
            .ToList();

        packageRefs.Should().NotContain(p =>
            p.Contains("MudBlazor", StringComparison.OrdinalIgnoreCase) ||
            p.Contains("Microsoft.AspNetCore", StringComparison.OrdinalIgnoreCase) ||
            p.Contains("Microsoft.EntityFrameworkCore", StringComparison.OrdinalIgnoreCase) ||
            p.Contains("Microsoft.JSInterop", StringComparison.OrdinalIgnoreCase) ||
            p.Contains("Microsoft.Maui", StringComparison.OrdinalIgnoreCase));

        var projectRefs = doc.Descendants("ProjectReference")
            .Select(e => e.Attribute("Include")?.Value ?? string.Empty)
            .ToList();

        projectRefs.Should().ContainSingle()
            .Which.Should().EndWithEquivalentOf("FlowFocus.Core.csproj");
    }

    [Fact]
    public void PresentationSources_ShouldNotMentionForbiddenFrameworksOrLayersInCode()
    {
        var presentationDir = Path.Combine(FindRepoRoot(), "FlowFocus.Presentation");
        var sourceFiles = Directory.EnumerateFiles(presentationDir, "*.*", SearchOption.AllDirectories)
            .Where(path =>
            {
                var relative = Path.GetRelativePath(presentationDir, path);
                var segments = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                return !segments.Any(s =>
                    s.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
                    s.Equals("obj", StringComparison.OrdinalIgnoreCase));
            })
            .ToList();

        sourceFiles.Where(f => f.EndsWith(".razor", StringComparison.OrdinalIgnoreCase))
            .Should().BeEmpty("FlowFocus.Presentation не должен содержать Razor-компоненты");

        foreach (var file in sourceFiles.Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)))
        {
            var contentWithoutComments = CommentsRegex().Replace(File.ReadAllText(file), string.Empty);
            foreach (var forbidden in ForbiddenUiFragments)
            {
                contentWithoutComments.Contains(forbidden, StringComparison.OrdinalIgnoreCase).Should().BeFalse(
                    $"файл '{Path.GetRelativePath(presentationDir, file)}' не должен ссылаться на '{forbidden}'");
            }
        }
    }

    [Fact]
    public void PresentationAssembly_ShouldNotReferenceUiOrDataAssemblies()
    {
        var referencedAssemblies = typeof(ServiceCollectionExtensions).Assembly
            .GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .ToList();

        referencedAssemblies.Should().NotContain(name =>
            name.Contains("MudBlazor", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Microsoft.AspNetCore", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Microsoft.JSInterop", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Microsoft.EntityFrameworkCore", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Microsoft.Maui", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("FlowFocus.Data", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("FlowFocus.Blazor", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("FlowFocus.UI", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void UiCsproj_ShouldNotReferenceDataLayerOrMudBlazor()
    {
        var uiCsproj = Path.Combine(FindRepoRoot(), "FlowFocus.UI", "FlowFocus.UI.csproj");
        var doc = XDocument.Parse(File.ReadAllText(uiCsproj));
        var projectRefs = doc.Descendants("ProjectReference")
            .Select(e => e.Attribute("Include")?.Value ?? string.Empty)
            .ToList();

        projectRefs.Should().NotContain(p => p.Contains("FlowFocus.Data", StringComparison.OrdinalIgnoreCase));

        var packageRefs = doc.Descendants("PackageReference")
            .Select(e => e.Attribute("Include")?.Value ?? string.Empty)
            .ToList();

        packageRefs.Should().NotContain(p => p.Contains("MudBlazor", StringComparison.OrdinalIgnoreCase));
    }
}
