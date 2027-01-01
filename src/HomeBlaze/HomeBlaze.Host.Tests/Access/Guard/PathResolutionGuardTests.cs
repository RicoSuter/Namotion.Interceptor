using System.Reflection;
using HomeBlaze.Abstractions;
using HomeBlaze.Components.Abstractions.Attributes;
using Namotion.Interceptor;

namespace HomeBlaze.Host.Tests.Access.Guard;

/// <summary>
/// Scans the compiled code of the libraries with components and of those that prepare what components show: they resolve a path with the permissions of the viewer,
/// through <c>HomeBlaze.Services</c>, never through the methods of <c>HomeBlaze.Abstractions</c>, which are for a subject
/// that reads for itself and check no permission.
/// </summary>
public class PathResolutionGuardTests
{
    private const BindingFlags DeclaredMembers =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly string[] AllowedCalls =
    [
        // An agent finds its own provider; no viewer is shown the result.
        "HomeBlaze.AI.Agents.LlmAgent.ResolveSubject calls ISubjectPathResolver.ResolveSubject",

        // The methods that take a path of metadata check the subject for their caller afterwards.
        "HomeBlaze.Services.Metadata.MetadataSearch.ResolvePath calls ISubjectPathResolver.ResolveSubject"
    ];

    [Fact]
    public void WhenTheComponentLibrariesAreScanned_ThenNoneResolvesAPathWithoutAViewer()
    {
        // Arrange
        var componentsName = typeof(SubjectComponentAttribute).Assembly.GetName().Name;
        var assemblies = WidgetReadGuardTests.LoadAssemblies()
            .Where(assembly => assembly.GetReferencedAssemblies().Any(reference => reference.Name == componentsName))
            .ToList();

        // Act
        var calls = assemblies.SelectMany(assembly => assembly.GetTypes()).SelectMany(FindUncheckedResolutions).ToHashSet();

        // Assert
        Assert.Equal(AllowedCalls.Order(StringComparer.Ordinal), calls.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void WhenATypeResolvesPathsWithoutAViewer_ThenEveryCallIsFound()
    {
        // Act
        var calls = FindUncheckedResolutions(typeof(UncheckedSample)).ToList();

        // Assert
        Assert.Equal(3, calls.Count);
    }

    private static IEnumerable<string> FindUncheckedResolutions(Type type) =>
        type.GetMethods(DeclaredMembers).Cast<MethodBase>().Concat(type.GetConstructors(DeclaredMembers))
            .SelectMany(method => MethodInstruction.Decode(method).Values
                .Select(instruction => instruction.Operand)
                .OfType<MethodBase>()
                .Where(IsUncheckedResolution)
                .Select(called => $"{type.FullName}.{method.Name} calls {called.DeclaringType!.Name}.{called.Name}"));

    private static bool IsUncheckedResolution(MethodBase method) =>
        method.DeclaringType == typeof(SubjectPathResolverPropertyExtensions) ||
        method.DeclaringType == typeof(SubjectPathResolverScopeExtensions) ||
        (method.DeclaringType == typeof(ISubjectPathResolver) && method.Name == nameof(ISubjectPathResolver.ResolveSubject));

    private sealed class UncheckedSample(ISubjectPathResolver resolver)
    {
        public IInterceptorSubject? Subject => resolver.ResolveSubject("/", PathStyle.Canonical);

        public object? Value => resolver.ResolveValue("/Title", PathStyle.Canonical);

        public object? GetScopedValue(IInterceptorSubject from) => resolver.ResolveScopedValue("Title", PathStyle.Canonical, from);
    }
}
