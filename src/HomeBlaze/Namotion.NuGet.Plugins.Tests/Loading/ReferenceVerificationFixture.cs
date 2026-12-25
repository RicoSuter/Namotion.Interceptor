using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Namotion.NuGet.Plugins.Tests.Loading;

/// <summary>
/// Compiles two versions of a host assembly and a plugin built against the first one, and runs code
/// against the plugin loaded into a collectible context that binds the host to a chosen version.
/// </summary>
/// <remarks>
/// The assemblies are only compiled to disk, never loaded into the default context, so a test can also
/// pack them into packages without affecting other tests.
/// </remarks>
public sealed class ReferenceVerificationFixture : IDisposable
{
    public const string HostAssemblyName = "VerifierHost";

    public const string PluginAssemblyName = "VerifierPlugin";

    private const string HostVersion1Source = """
        [assembly: System.Reflection.AssemblyVersion("1.0.0.0")]

        namespace VerifierHost
        {
            public static class Api
            {
                public static void Kept() { }

                public static void Removed() { }

                public class Gone { }
            }

            public interface IContract
            {
                void First();
            }
        }
        """;

    private const string HostVersion2Source = """
        [assembly: System.Reflection.AssemblyVersion("2.0.0.0")]

        namespace VerifierHost
        {
            public static class Api
            {
                public static void Kept() { }
            }

            public interface IContract
            {
                void First();

                void Second();
            }
        }
        """;

    private const string PluginSource = """
        using System.Collections.Generic;
        using VerifierHost;

        namespace VerifierPlugin
        {
            public class ContractImplementation : IContract
            {
                public void First() { }
            }

            public static class ApiCaller
            {
                public static void CallKept() => Api.Kept();

                public static void CallRemoved() => Api.Removed();

                public static object CreateGone() => new Api.Gone();
            }

            public class Box<T>
            {
                private readonly List<T> _items = new List<T>();

                public void Add(T item) => _items.Add(item);
            }
        }
        """;

    private readonly string _directory;

    public ReferenceVerificationFixture()
    {
        _directory = Path.Combine(Path.GetTempPath(), "PluginReferenceVerifierTests", Guid.NewGuid().ToString("N"));

        var coreLibrary = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
        var hostVersion1Path = Compile(HostAssemblyName, GetHostDirectory(1), HostVersion1Source, coreLibrary);
        Compile(HostAssemblyName, GetHostDirectory(2), HostVersion2Source, coreLibrary);
        PluginPath = Compile(PluginAssemblyName, Path.Combine(_directory, "plugin"), PluginSource,
            coreLibrary, MetadataReference.CreateFromFile(hostVersion1Path));
    }

    /// <summary>
    /// Gets the path of the plugin assembly, compiled against version 1 of the host.
    /// </summary>
    public string PluginPath { get; }

    /// <summary>
    /// Gets the path of the given version (1 or 2) of the host assembly.
    /// </summary>
    public string GetHostPath(int version) => Path.Combine(GetHostDirectory(version), HostAssemblyName + ".dll");

    /// <summary>
    /// Compiles the source into an assembly in a new directory of the fixture, against the core library
    /// and the given assemblies, and returns its path.
    /// </summary>
    public string CompileAssembly(string assemblyName, string source, params string[] referencePaths)
    {
        var references = referencePaths
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .Prepend(MetadataReference.CreateFromFile(typeof(object).Assembly.Location))
            .ToArray();

        return Compile(assemblyName, Path.Combine(_directory, Guid.NewGuid().ToString("N")), source, references);
    }

    /// <summary>
    /// Loads the plugin into a new collectible context whose host assembly is the given version,
    /// runs the action and unloads the context.
    /// </summary>
    public T RunWithPlugin<T>(int hostVersion, Func<Assembly, T> action)
    {
        var hostPath = GetHostPath(hostVersion);
        var context = new AssemblyLoadContext("ReferenceVerification", isCollectible: true);

        // Resolving fires only after the default context failed to find the host, so it never loads there.
        context.Resolving += (loadContext, assemblyName) =>
            assemblyName.Name == HostAssemblyName ? loadContext.LoadFromAssemblyPath(hostPath) : null;

        try
        {
            return action(context.LoadFromAssemblyPath(PluginPath));
        }
        finally
        {
            context.Unload();
        }
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Best effort: Windows keeps loaded assemblies locked until their context is collected.
        }
    }

    private string GetHostDirectory(int version) => Path.Combine(_directory, "host" + version);

    private static string Compile(string assemblyName, string directory, string source, params MetadataReference[] references)
    {
        var compilation = CSharpCompilation.Create(
            assemblyName,
            [CSharpSyntaxTree.ParseText(source)],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, assemblyName + ".dll");
        using (var stream = File.Create(path))
        {
            var result = compilation.Emit(stream);
            if (!result.Success)
            {
                throw new InvalidOperationException(
                    $"Compiling {assemblyName} failed: " + string.Join(Environment.NewLine, result.Diagnostics));
            }
        }

        return path;
    }
}
