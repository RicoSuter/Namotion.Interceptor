using HomeBlaze.Authorization;
using HomeBlaze.Services;
using HomeBlaze.Services.Lifecycle;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Runtime;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Virtual.Tests.Testing;

/// <summary>A subject graph with a root of named children, the registry, parents, lifecycle, property attributes and path resolution.</summary>
internal sealed class VirtualTestGraph
{
    public VirtualTestGraph(bool isRootLoaded = true)
    {
        IsRootLoaded = isRootLoaded;
        Context = InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithParents()
            .WithLifecycle()
            .WithService<IPropertyLifecycleHandler>(() => new PropertyAttributeInitializer(), handler => handler is PropertyAttributeInitializer);
        Root = new TestRoot(Context);
        Resolver = new SubjectPathResolver(Context, () => IsRootLoaded ? Root : null);
        Context.AddService(Resolver);
        Authorization = new AuthorizationService(Context, () => IsRootLoaded ? Root : null);
        Permissions = UnattendedReadPermissions.For(Authorization);
    }

    public IInterceptorSubjectContext Context { get; }

    public TestRoot Root { get; }

    /// <summary>Whether path resolution and authorization have the root; without it every policy denies everything.</summary>
    public bool IsRootLoaded { get; set; }

    public SubjectPathResolver Resolver { get; }

    public AuthorizationService Authorization { get; }

    /// <summary>The permissions the virtual subjects of the graph read with.</summary>
    public UnattendedReadPermissions Permissions { get; }

    public RecordingTimeProvider TimeProvider { get; } = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

    public VirtualSubject CreateVirtualSubject(IReadOnlyDictionary<string, VirtualProperty> properties) =>
        new(Resolver, Authorization, NullLogger<VirtualSubject>.Instance) { Properties = properties };

    public HttpSubject CreateHttpSubject(
        TestHttpHandler handler,
        IReadOnlyDictionary<string, HttpSource>? sources,
        IReadOnlyDictionary<string, VirtualProperty>? properties,
        ILogger<HttpSubject>? logger = null)
    {
        var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        return new HttpSubject(client, Resolver, Authorization, logger ?? NullLogger<HttpSubject>.Instance, TimeProvider) { Sources = sources, Properties = properties };
    }

    /// <summary>Reads the value of the property at the path, which has to resolve.</summary>
    public object? Read(string path) => VirtualExpression.ResolveProperty(Resolver, path, Root, Permissions)!.GetValue();

    /// <summary>Reads the value of the property at the path; null also while the path does not resolve.</summary>
    public object? TryRead(string path) => VirtualExpression.ResolveProperty(Resolver, path, Root, Permissions)?.GetValue();

    /// <summary>Attaches the subject under <c>/name</c>, replacing the subject that had the name.</summary>
    public void Add(string name, IInterceptorSubject subject) =>
        Root.Children = new Dictionary<string, IInterceptorSubject>(Root.Children) { [name] = subject };

    /// <summary>Moves the subject to <c>/newName</c> without detaching it, as a storage does when its folder is renamed.</summary>
    public void Rename(string name, string newName) =>
        Root.Children = Root.Children.ToDictionary(child => child.Key == name ? newName : child.Key, child => child.Value);

    public void Remove(string name)
    {
        var children = new Dictionary<string, IInterceptorSubject>(Root.Children);
        children.Remove(name);
        Root.Children = children;
    }
}
