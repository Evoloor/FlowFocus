using System.Xml.Linq;
using FlowFocus.Presentation;
using FluentAssertions;

namespace FlowFocus.Tests.Presentation;

public class PresentationArchitectureLinterTests
{
    private static readonly string[] ForbiddenUiFragments =
    [
        "MudBlazor",
        "Microsoft.AspNetCore.Components"
    ];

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
    public void PresentationCsproj_ShouldNotReferenceMudBlazorOrAspNetCoreComponents()
    {
        var presentationDir = Path.Combine(FindRepoRoot(), "FlowFocus.Presentation");
        var csprojPath = Path.Combine(presentationDir, "FlowFocus.Presentation.csproj");
        File.Exists(csprojPath).Should().BeTrue();

        var rawXml = File.ReadAllText(csprojPath);
        foreach (var forbidden in ForbiddenUiFragments)
        {
            rawXml.Contains(forbidden, StringComparison.OrdinalIgnoreCase)
                .Should().BeFalse($"FlowFocus.Presentation.csproj не должен содержать '{forbidden}'");
        }

        var doc = XDocument.Parse(rawXml);
        var packageRefs = doc.Descendants("PackageReference")
            .Select(e => e.Attribute("Include")?.Value ?? string.Empty)
            .ToList();

        packageRefs.Should().NotContain(p =>
            p.Contains("MudBlazor", StringComparison.OrdinalIgnoreCase) ||
            p.Contains("Microsoft.AspNetCore", StringComparison.OrdinalIgnoreCase));

        var projectRefs = doc.Descendants("ProjectReference")
            .Select(e => e.Attribute("Include")?.Value ?? string.Empty)
            .ToList();

        projectRefs.Should().ContainSingle(p => p.EndsWith("FlowFocus.Core.csproj", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void PresentationSources_ShouldNotMentionMudBlazorOrAspNetCoreComponents()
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
            var content = File.ReadAllText(file);
            foreach (var forbidden in ForbiddenUiFragments)
            {
                content.Contains(forbidden, StringComparison.OrdinalIgnoreCase).Should().BeFalse(
                    $"файл '{Path.GetRelativePath(presentationDir, file)}' не должен ссылаться на '{forbidden}'");
            }
        }
    }

    [Fact]
    public void PresentationAssembly_ShouldNotReferenceMudBlazorOrAspNetCoreComponents()
    {
        var referencedAssemblies = typeof(ServiceCollectionExtensions).Assembly
            .GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .ToList();

        referencedAssemblies.Should().NotContain(name =>
            name.Contains("MudBlazor", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Microsoft.AspNetCore.Components", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("FlowFocus.Blazor", StringComparison.OrdinalIgnoreCase));
    }
}
