using HomeBlaze.Services;
using HomeBlaze.Services.Lifecycle;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Runtime;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Virtual.Tests.Testing;

/// <summary>A subject graph with a root of named children, the registry, parents, lifecycle, property attributes and path resolution.</summary>
internal sealed class VirtualTestGraph
{
    public VirtualTestGraph()
    {
        Context = InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithParents()
            .WithLifecycle()
            .WithService<IPropertyLifecycleHandler>(() => new PropertyAttributeInitializer(), handler => handler is PropertyAttributeInitializer);
        Root = new TestRoot(Context);
        Resolver = new SubjectPathResolver(Context, () => Root);
        Context.AddService(Resolver);
    }

    public IInterceptorSubjectContext Context { get; }

    public TestRoot Root { get; }

    public SubjectPathResolver Resolver { get; }

    // Later than the samples a real history store records during the test, which get the time of the system.
    public RecordingTimeProvider TimeProvider { get; } = new(DateTimeOffset.UtcNow.AddMinutes(1));

    public VirtualSubject CreateVirtualSubject(IReadOnlyDictionary<string, VirtualProperty> properties) =>
        new(Resolver, NullLogger<VirtualSubject>.Instance, TimeProvider) { Properties = properties };

    public HttpSubject CreateHttpSubject(
        TestHttpHandler handler,
        IReadOnlyDictionary<string, HttpSource>? sources,
        IReadOnlyDictionary<string, VirtualProperty>? properties,
        ILogger<HttpSubject>? logger = null)
    {
        var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        return new HttpSubject(client, Resolver, logger ?? NullLogger<HttpSubject>.Instance, TimeProvider) { Sources = sources, Properties = properties };
    }

    /// <summary>Reads the value of the property at the path, which has to resolve.</summary>
    public object? Read(string path) => VirtualExpression.ResolveProperty(Resolver, path, Root)!.GetValue();

    /// <summary>Reads the value of the property at the path; null also while the path does not resolve.</summary>
    public object? TryRead(string path) => VirtualExpression.ResolveProperty(Resolver, path, Root)?.GetValue();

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
