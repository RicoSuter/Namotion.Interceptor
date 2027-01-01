using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Namotion.Interceptor.Generator;
using Namotion.NuGet.Plugins.Tests.Loading;

namespace HomeBlaze.Plugins.Tests.SharedPackages;

/// <summary>
/// Writes a package with a subject, its edit component and a style bundle into a folder feed, and three plugins that
/// depend on it: one that only uses the subject type, a UI plugin with the subject's page and a style bundle of its
/// own, and one that fails the reference verification because it uses an assembly no package provides. Every instance
/// uses names of its own, because an assembly shared between plugins stays loaded in the default context for the rest
/// of the test process.
/// </summary>
internal sealed class SharedPluginPackages
{
    public const string Version = "1.0.0";

    private static readonly MetadataReference[] References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
        .ToArray();

    public SharedPluginPackages(string feedDirectory, string assemblyDirectory)
    {
        var suffix = Guid.NewGuid().ToString("N");
        SharedPackageName = "SharedSubjects" + suffix;
        PluginName = "SharedSubjectsPlugin" + suffix;
        UiPluginName = "SharedSubjectsUiPlugin" + suffix;
        FailingPluginName = "SharedSubjectsFailingPlugin" + suffix;

        var sharedPath = Compile(SharedPackageName, $$"""
            using System.Threading;
            using System.Threading.Tasks;
            using HomeBlaze.Abstractions;
            using HomeBlaze.Abstractions.Attributes;
            using HomeBlaze.Components.Abstractions.Attributes;
            using Microsoft.AspNetCore.Components;
            using Namotion.Interceptor.Attributes;

            namespace {{SharedPackageName}}
            {
                [InterceptorSubject]
                public partial class SharedDevice : IConfigurable
                {
                    public SharedDevice()
                    {
                        Name = "";
                    }

                    [Configuration]
                    public partial string Name { get; set; }

                    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;
                }

                [SubjectComponent(SubjectComponentType.Edit, typeof(SharedDevice))]
                public class SharedDeviceEdit : ComponentBase
                {
                }
            }
            """, assemblyDirectory);
        TestPackageWriter.Write(feedDirectory, SharedPackageName, Version, sharedPath);
        TestPackageWriter.AddFile(feedDirectory, SharedPackageName, Version,
            $"staticwebassets/{SharedPackageName}.bundle.scp.css", ".shared-device { }");

        var pluginPath = Compile(PluginName, $$"""
            namespace {{PluginName}}
            {
                public static class SharedDeviceUser
                {
                    public static System.Type DeviceType => typeof({{SharedPackageName}}.SharedDevice);
                }
            }
            """, assemblyDirectory, sharedPath);
        TestPackageWriter.Write(feedDirectory, PluginName, Version, pluginPath, (SharedPackageName, Version));

        var uiPluginPath = Compile(UiPluginName, $$"""
            using HomeBlaze.Components.Abstractions.Attributes;
            using Microsoft.AspNetCore.Components;

            namespace {{UiPluginName}}
            {
                [SubjectComponent(SubjectComponentType.Page, typeof({{SharedPackageName}}.SharedDevice))]
                public class SharedDevicePage : ComponentBase
                {
                }
            }
            """, assemblyDirectory, sharedPath);
        TestPackageWriter.Write(feedDirectory, UiPluginName, Version, uiPluginPath, (SharedPackageName, Version));
        TestPackageWriter.AddFile(feedDirectory, UiPluginName, Version,
            $"staticwebassets/{UiPluginName}.bundle.scp.css", ".shared-device-page { }");

        var missingName = "SharedSubjectsMissing" + suffix;
        var missingPath = Compile(missingName, $"namespace {missingName} {{ public class Thing {{ }} }}", assemblyDirectory);
        var failingPluginPath = Compile(FailingPluginName, $$"""
            namespace {{FailingPluginName}}
            {
                public static class MissingDependencyUser
                {
                    public static System.Type DeviceType => typeof({{SharedPackageName}}.SharedDevice);

                    public static object Create() => new {{missingName}}.Thing();
                }
            }
            """, assemblyDirectory, sharedPath, missingPath);
        TestPackageWriter.Write(feedDirectory, FailingPluginName, Version, failingPluginPath, (SharedPackageName, Version));
    }

    public string SharedPackageName { get; }

    public string PluginName { get; }

    public string UiPluginName { get; }

    public string FailingPluginName { get; }

    public string FailingPluginTypeName => $"{FailingPluginName}.MissingDependencyUser";

    public string SubjectTypeName => $"{SharedPackageName}.SharedDevice";

    public string StyleSheet => $"_content/{SharedPackageName}/{SharedPackageName}.bundle.scp.css";

    public string UiPluginStyleSheet => $"_content/{UiPluginName}/{UiPluginName}.bundle.scp.css";

    private static string Compile(string assemblyName, string source, string directory, params string[] referencePaths)
    {
        var compilation = CSharpCompilation.Create(
            assemblyName,
            [CSharpSyntaxTree.ParseText(source)],
            References.Concat(referencePaths.Select(path => MetadataReference.CreateFromFile(path))),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        CSharpGeneratorDriver.Create(new InterceptorSubjectGenerator())
            .RunGeneratorsAndUpdateCompilation(compilation, out var generatedCompilation, out _);

        var path = Path.Combine(directory, assemblyName + ".dll");
        using var stream = File.Create(path);
        var result = generatedCompilation.Emit(stream);
        if (!result.Success)
        {
            throw new InvalidOperationException(
                $"Compiling {assemblyName} failed: " + string.Join(Environment.NewLine, result.Diagnostics));
        }

        return path;
    }
}
