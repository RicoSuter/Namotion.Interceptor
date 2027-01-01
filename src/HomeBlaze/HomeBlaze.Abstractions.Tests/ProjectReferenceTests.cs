using System.Xml.Linq;

namespace HomeBlaze.Abstractions.Tests;

/// <summary>
/// Checks the references between projects that keep internal types away from plugins, which a build does not report.
/// It reads the project files, because PrivateAssets leaves no trace in a compiled assembly.
/// </summary>
public class ProjectReferenceTests
{
    private const string AbstractionsSuffix = ".Abstractions";
    private const string SharedComponentsSuffix = ".Components.Shared";

    private static readonly string[] PluginPrefixes = ["Namotion.Devices.", "Namotion.Services.", "MyCompany."];

    [Fact]
    public void WhenProjectIsAnAbstractionsLibrary_ThenItReferencesNoInternalProject()
    {
        // Act
        var references = GetHomeBlazeReferences(project => project.StartsWith("HomeBlaze.") && project.EndsWith(AbstractionsSuffix));

        // Assert
        Assert.NotEmpty(references);
        Assert.All(references, reference => Assert.EndsWith(AbstractionsSuffix, reference.Target));
    }

    [Fact]
    public void WhenProjectIsASharedComponentLibrary_ThenItHidesTheTypesOfInternalProjects()
    {
        // Act
        var references = GetHomeBlazeReferences(project => project.EndsWith(SharedComponentsSuffix));

        // Assert
        Assert.NotEmpty(references);
        Assert.All(references, reference => Assert.True(!IsInternal(reference.Target) || reference.PrivateAssets == "compile"));
    }

    [Fact]
    public void WhenProjectIsAPluginOrDeviceLibrary_ThenItReferencesNoInternalProject()
    {
        // Act
        var references = GetHomeBlazeReferences(IsPlugin);

        // Assert
        Assert.NotEmpty(references);
        Assert.All(references, reference => Assert.False(IsInternal(reference.Target)));
    }

    [Fact]
    public void WhenDeviceLibraryHasNoUserInterface_ThenItReferencesNoComponentLibrary()
    {
        // Act
        var references = GetHomeBlazeReferences(project => IsPlugin(project) && !project.EndsWith(".HomeBlaze"));

        // Assert
        Assert.NotEmpty(references);
        Assert.All(references, reference => Assert.DoesNotContain(".Components", reference.Target));
    }

    private static bool IsPlugin(string project) => PluginPrefixes.Any(project.StartsWith);

    private static bool IsInternal(string project) =>
        !project.EndsWith(AbstractionsSuffix) && !project.EndsWith(SharedComponentsSuffix);

    private static ProjectReference[] GetHomeBlazeReferences(Func<string, bool> isIncluded) =>
    [
        .. from file in Directory.EnumerateFiles(FindProjectsFolder(), "*.csproj", SearchOption.AllDirectories)
           let project = Path.GetFileNameWithoutExtension(file)
           where !project.EndsWith(".Tests") && isIncluded(project)
           from element in XDocument.Load(file).Descendants("ProjectReference")
           let target = Path.GetFileNameWithoutExtension(((string?)element.Attribute("Include") ?? "").Replace('\\', '/'))
           where target.StartsWith("HomeBlaze.")
           select new ProjectReference(project, target, (string?)element.Attribute("PrivateAssets"))
    ];

    private static string FindProjectsFolder()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "src", "Namotion.Interceptor.slnx")))
        {
            directory = directory.Parent;
        }

        return Path.Combine(directory?.FullName ?? throw new InvalidOperationException("The repository was not found."), "src", "HomeBlaze");
    }

    private sealed record ProjectReference(string Project, string Target, string? PrivateAssets);
}
