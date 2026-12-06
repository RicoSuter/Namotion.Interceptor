using System.Diagnostics.CodeAnalysis;
using Namotion.Interceptor;
using Namotion.Interceptor.Mcp;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;

namespace HomeBlaze.AI.Mcp;

/// <summary>
/// The read check of page expressions under the access policy of a tool configuration: a property may be read when
/// its path from the root resolves back to it through the readable resolution of the tools, so every property on the
/// path must be readable and every subject it passes readable as well, as for get_property. Unlike the tools, every member is
/// named on a path, so that an expression may read a member the tools do not list, such as a derived title.
/// </summary>
internal sealed class McpPageReadAccess
{
    private readonly McpServerConfiguration _configuration;

    private McpPageReadAccess(McpServerConfiguration configuration)
    {
        _configuration = configuration;
    }

    /// <summary>
    /// Creates the check of the access policy of <paramref name="configuration"/>; null without a policy, which reads
    /// every property.
    /// </summary>
    public static McpPageReadAccess? TryCreate(McpServerConfiguration configuration)
    {
        if (configuration.AccessPolicy is not { } accessPolicy)
        {
            return null;
        }

        return new McpPageReadAccess(new McpServerConfiguration
        {
            PathProvider = new MemberPathProvider(configuration.PathProvider),
            AccessPolicy = accessPolicy
        });
    }

    /// <summary>
    /// Gets the check for one invocation from <paramref name="root"/>, which caches its answer per property and may
    /// be called concurrently.
    /// </summary>
    public Func<RegisteredSubjectProperty, bool> CreateCheck(IInterceptorSubject root) => new Invocation(this, root).CanRead;

    /// <summary>
    /// Whether the path of <paramref name="property"/> from <paramref name="root"/>, built with the path provider of
    /// <paramref name="configuration"/>, resolves back to it with
    /// <see cref="McpServerConfigurationExtensions.TryGetReadableProperty"/>, as get_property resolves.
    /// </summary>
    internal static bool IsReadableByPath(McpServerConfiguration configuration, IInterceptorSubject root, RegisteredSubjectProperty property)
    {
        // A property for which no path is built cannot be resolved, so it fails closed.
        return root.TryGetRegisteredSubject() is { } registeredRoot &&
            property.TryGetPath(configuration.PathProvider, root) is { } path &&
            configuration.TryGetReadableProperty(registeredRoot, path) is { Index: null } resolved &&
            ReferenceEquals(resolved.Property, property);
    }

    private sealed class Invocation(McpPageReadAccess access, IInterceptorSubject root)
    {
        private readonly Dictionary<RegisteredSubjectProperty, bool> _canRead = [];
        private readonly Lock _lock = new();

        public bool CanRead(RegisteredSubjectProperty property)
        {
            lock (_lock)
            {
                if (_canRead.TryGetValue(property, out var cached))
                {
                    return cached;
                }
            }

            // Outside the lock, as resolving a path reads values, which may evaluate expressions.
            var canRead = IsReadableByPath(access._configuration, root, property);
            lock (_lock)
            {
                _canRead[property] = canRead;
            }

            return canRead;
        }
    }

    // The segments of the tools, and the name of a member the tools do not name; every member is included.
    private sealed class MemberPathProvider(PathProviderBase inner) : PathProviderBase
    {
        public override char PathSeparator => inner.PathSeparator;

        public override char IndexOpen => inner.IndexOpen;

        public override char IndexClose => inner.IndexClose;

        public override bool TryGetPropertySegment(RegisteredSubjectProperty property, [NotNullWhen(true)] out string? segment)
        {
            if (!inner.TryGetPropertySegment(property, out segment))
            {
                segment = property.Name;
            }

            return true;
        }
    }
}
