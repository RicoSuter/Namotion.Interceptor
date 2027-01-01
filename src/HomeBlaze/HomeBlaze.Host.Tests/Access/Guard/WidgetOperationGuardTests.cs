using System.Reflection;
using System.Text.RegularExpressions;
using HomeBlaze.Abstractions.Attributes;

namespace HomeBlaze.Host.Tests.Access.Guard;

/// <summary>
/// Scans the sources of the adapter libraries, the component libraries, the host, the application and the
/// samples: a component runs an operation or query through <c>UserPermissionsExtensions</c>, <c>ISubjectOperationService</c> or <c>OperationInvoker</c>, which
/// check the viewer, never by calling or binding the method itself. Edit and setup components are left out, as only the configuration dialog hosts them. The scan goes by
/// the method names of the referenced libraries, so a call of a method of the same name on something other than a subject is listed in
/// <see cref="AllowedCalls"/> by the path of its file below the source directory and the method name.
/// </summary>
public partial class WidgetOperationGuardTests
{
    // The libraries with components, see the names in project-structure.md.
    private static readonly string[] ScannedProjectSuffixes = [".HomeBlaze", ".Components", ".Components.Shared"];

    private static readonly (string RelativePath, string MethodName)[] AllowedCalls =
    [
        // The source editor component, not a subject.
        ("HomeBlaze.Storage.Components/Files/MarkdownTextDialog.razor", "CreateAsync"),

        // The memory editor of an agent and the structure editor of a page, not subjects, which check the viewer themselves.
        ("HomeBlaze.AI.Components/AgentMemoryTab.razor", "DeleteAsync"),
        ("HomeBlaze.Components/SubjectComponent.razor", "DeleteAsync"),
        ("HomeBlaze.Components/SubjectComponent.razor", "MoveAsync"),

        // The scripts of the camera components, not subjects.
        ("HomeBlaze.Cameras.Components/Images/CameraImageView.razor", "StartAsync"),
        ("HomeBlaze.Cameras.Components/LiveVideo/CameraVideoView.razor", "StartAsync"),
        ("HomeBlaze.Cameras.Components/Movement/CameraMovementControls.razor", "StartAsync"),

        // The service that opens the edit dialog, not an operation. The dialog refuses to save what the viewer may not administer.
        ("HomeBlaze.Automation.Components/AutomationPage.razor", "EditAsync"),
        ("HomeBlaze.Components/SubjectComponent.razor", "EditAsync"),
        ("HomeBlaze.Components/Components/CanvasLayoutWidget.razor", "EditAsync"),
        ("HomeBlaze.Components/Components/GridLayoutWidget.razor", "EditAsync"),
        ("HomeBlaze.Host/Components/Browser/SubjectPropertyPanel.razor", "EditAsync"),

        // The metadata store, not an operation, which the component checks with CanWrite on the metadata member as agents are.
        ("HomeBlaze.Host/Components/Browser/SubjectPropertyPanel.razor", "SetOrderAsync"),
        ("HomeBlaze.Components/Metadata/MetadataEditDialog.razor", "SetMetadataAsync"),

        // HostSystemPage shows and refreshes these tabs only while the viewer may run their query, see HostSystemTabsAccessTests.
        // A filter change queries without asking again, so after a loss without Permissions.Changed it can run until the next refresh.
        ("HomeBlaze.Host/Components/Diagnostics/RecentLogsTab.razor", "GetRecentLogs"),
        ("HomeBlaze.Host/Components/Diagnostics/RecentEventsTab.razor", "GetRecentEvents"),
    ];

    // Edit components that run operations of their own besides saving, or that people who are no full administrators open
    // too, so they are scanned like widgets.
    private static readonly HashSet<string> ScannedEditComponents = new(StringComparer.Ordinal)
    {
        "RoleEditComponent.razor",
        "ZWaveDeviceEditComponent.razor"
    };

    [Fact]
    public void WhenTheMethodsAreCollected_ThenTheOperationsOfTheDevicesAreFound()
    {
        // Act
        var methodNames = CollectMethodNames();

        // Assert
        Assert.Contains("TogglePlaybackAsync", methodNames);
        Assert.Contains("SetNightModeAsync", methodNames);
        Assert.Contains("TurnOnAsync", methodNames);
        Assert.Contains("TurnOffAsync", methodNames);
    }

    [Fact]
    public void WhenTheSourcesAreEnumerated_ThenTheListedEditComponentsAreScanned()
    {
        // Act
        var fileNames = EnumerateScannedSources(WidgetReadGuardTests.FindSourceDirectory()).Select(Path.GetFileName).ToHashSet(StringComparer.Ordinal);

        // Assert
        Assert.Superset(ScannedEditComponents, fileNames!);
    }

    [Theory]
    [InlineData("await device.StopAsync(CancellationToken.None);", true)]
    [InlineData("<MudButton OnClick=\"@device.StopAsync\" />", true)]
    [InlineData("Func<CancellationToken, Task> stop = device.StopAsync;", true)]
    [InlineData("Permissions.CanInvoke(device, nameof(Device.StopAsync))", false)]
    [InlineData("// device.StopAsync()", false)]
    [InlineData("/// <see cref=\"Device.StopAsync\"/>", false)]
    [InlineData("device.StopAsync_IsEnabled", false)]
    public void WhenALineIsScanned_ThenACallOrBindingOfTheMethodIsFound(string line, bool expected)
    {
        // Act
        var isFound = FindMethodReferences(line, new HashSet<string>(StringComparer.Ordinal) { "StopAsync" }).Any();

        // Assert
        Assert.Equal(expected, isFound);
    }

    [Fact]
    public void WhenTheComponentsAndTheHostAreScanned_ThenNoneCallsOrBindsAnOperationOrQueryDirectly()
    {
        // Arrange
        var sourceDirectory = WidgetReadGuardTests.FindSourceDirectory();
        var methodNames = CollectMethodNames();

        // Act
        var directCalls = new List<string>();
        foreach (var file in EnumerateScannedSources(sourceDirectory))
        {
            var relativePath = GetRelativePath(sourceDirectory, file);
            var lines = File.ReadAllLines(file);
            for (var index = 0; index < lines.Length; index++)
            {
                if (FindMethodReferences(lines[index], methodNames).Any(methodName => !IsAllowed(relativePath, methodName)))
                {
                    directCalls.Add($"{relativePath}:{index + 1}: {lines[index].Trim()}");
                }
            }
        }

        // Assert
        Assert.True(directCalls.Count == 0, "Direct operation calls:" + Environment.NewLine + string.Join(Environment.NewLine, directCalls));
    }

    [Fact]
    public void WhenTheSourcesAreScanned_ThenEveryAllowedCallStillOccurs()
    {
        // Arrange
        var sourceDirectory = WidgetReadGuardTests.FindSourceDirectory();
        var methodNames = AllowedCalls.Select(allowed => allowed.MethodName).ToHashSet(StringComparer.Ordinal);
        var references = EnumerateScannedSources(sourceDirectory)
            .SelectMany(file => File.ReadLines(file).SelectMany(line => FindMethodReferences(line, methodNames))
                .Select(methodName => (RelativePath: GetRelativePath(sourceDirectory, file), MethodName: methodName)))
            .ToHashSet();

        // Act
        var staleCalls = AllowedCalls
            .Where(allowed => !references.Contains(allowed))
            .Select(allowed => $"{allowed.RelativePath}: {allowed.MethodName}")
            .ToList();

        // Assert
        Assert.True(staleCalls.Count == 0, "Allowed calls that no longer occur:" + Environment.NewLine + string.Join(Environment.NewLine, staleCalls));
    }

    [Theory]
    [InlineData("HomeBlaze.Host/Components/Browser/SubjectPropertyPanel.razor", "SetOrderAsync", true)]
    [InlineData("HomeBlaze.Host/Components/Browser/SubjectPropertyPanel.razor", "SetMetadataAsync", false)]
    [InlineData("HomeBlaze.Host/Components/Other/SubjectPropertyPanel.razor", "SetOrderAsync", false)]
    public void WhenACallIsChecked_ThenItIsAllowedOnlyByItsPathAndMethodName(string relativePath, string methodName, bool expected)
    {
        // Act
        var isAllowed = IsAllowed(relativePath, methodName);

        // Assert
        Assert.Equal(expected, isAllowed);
    }

    private static bool IsAllowed(string relativePath, string methodName) =>
        AllowedCalls.Contains((relativePath, methodName));

    // With forward slashes on every platform, as the allowed calls are written.
    private static string GetRelativePath(string sourceDirectory, string file) =>
        Path.GetRelativePath(sourceDirectory, file).Replace(Path.DirectorySeparatorChar, '/');

    private static HashSet<string> CollectMethodNames() =>
        WidgetReadGuardTests.LoadAssemblies()
            .SelectMany(assembly => assembly.GetTypes())
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => method.IsDefined(typeof(SubjectMethodAttribute), inherit: false))
            .Select(method => method.Name)
            .ToHashSet(StringComparer.Ordinal);

    private static IEnumerable<string> EnumerateScannedSources(string sourceDirectory)
    {
        foreach (var project in Directory.EnumerateDirectories(sourceDirectory))
        {
            var name = Path.GetFileName(project);
            var isScanned = name is "HomeBlaze" or "HomeBlaze.Host" or "HomeBlaze.Samples" ||
                            ScannedProjectSuffixes.Any(suffix => name.EndsWith(suffix, StringComparison.Ordinal));
            if (!isScanned)
            {
                continue;
            }

            foreach (var file in EnumerateFiles(project, "*.razor").Concat(EnumerateFiles(project, "*.cs")))
            {
                var fileName = Path.GetFileName(file);
                if (ScannedEditComponents.Contains(fileName) ||
                    (!fileName.Contains("EditComponent", StringComparison.Ordinal) && !fileName.Contains("SetupComponent", StringComparison.Ordinal)))
                {
                    yield return file;
                }
            }
        }
    }

    private static IEnumerable<string> EnumerateFiles(string directory, string pattern) =>
        Directory.EnumerateFiles(directory, pattern, SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
                           !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
                           !file.Contains($".Tests{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    /// <summary>Finds the calls and method group bindings of the methods on a line, leaving out comments and nameof.</summary>
    private static IEnumerable<string> FindMethodReferences(string line, IReadOnlySet<string> methodNames)
    {
        var trimmed = line.TrimStart();
        if (trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith('*') || trimmed.StartsWith("@*", StringComparison.Ordinal))
        {
            return [];
        }

        return ReferencePattern().Matches(NameofPattern().Replace(line, string.Empty))
            .Select(match => match.Groups["name"].Value)
            .Where(methodNames.Contains);
    }

    [GeneratedRegex(@"\.(?<name>\w+)\b")]
    private static partial Regex ReferencePattern();

    [GeneratedRegex(@"\bnameof\s*\([^()]*\)")]
    private static partial Regex NameofPattern();
}
