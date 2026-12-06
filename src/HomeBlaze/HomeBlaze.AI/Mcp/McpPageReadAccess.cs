using System.Diagnostics.CodeAnalysis;
using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services;
using HomeBlaze.Services.Metadata;
using Namotion.Interceptor;
using Namotion.Interceptor.Mcp;
using Namotion.Interceptor.Mcp.Abstractions;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;

namespace HomeBlaze.AI.Mcp;

/// <summary>
/// The permissions of the caller of a method under the access policy of a tool configuration, such as the reader of a
/// page that a query evaluates or the writer of the metadata that an operation sets: a property
/// may be read when its path from the root resolves back to it through the readable resolution of the tools, so every
/// property on the path must be readable and every subject it passes visible as well, as for get_property. Unlike the
/// tools, every member is named on a path, so that an expression may read a member the tools do not list, such as a
/// derived title; a member that holds metadata, of its subject or of a property, only when the tools list it; and no
/// member of a subject that is not visible. A subject is visible when the tools list it. A member of a subject, and a
/// subject, below a subject of an excluded type of the configuration is neither readable nor visible. A readable value is shown as the tools return it, after the value
/// transformations of the configuration. For an operation, a member is readable only when the tools list it, and metadata
/// is writable and a page editable as the policy allows; for a query, nothing is writable.
/// </summary>
internal sealed class McpPageReadAccess
{
    private readonly McpServerConfiguration _configuration;
    private readonly McpServerConfiguration _memberConfiguration;

    private McpPageReadAccess(McpServerConfiguration configuration, McpServerConfiguration memberConfiguration)
    {
        _configuration = configuration;
        _memberConfiguration = memberConfiguration;
    }

    /// <summary>
    /// Creates the permissions of the access policy of <paramref name="configuration"/>.
    /// </summary>
    public static McpPageReadAccess Create(McpServerConfiguration configuration)
    {
        return new McpPageReadAccess(
            configuration,
            new McpServerConfiguration { PathProvider = new MemberPathProvider(configuration.PathProvider), AccessPolicy = configuration.AccessPolicy });
    }

    /// <summary>
    /// Gets the permissions for one invocation from <paramref name="root"/>, which cache their answers per member and
    /// subject and may be asked concurrently. They never write a member, run or administer, and hold no role.
    /// </summary>
    /// <param name="root">The root of the tools.</param>
    /// <param name="forOperation">
    /// Whether they are those of the caller of an operation, which reads only the members the tools list, writes the
    /// metadata the policy allows, such as SetMetadata, and edits the pages it allows, such as ReplaceContent; false for
    /// the reader of a query.
    /// </param>
    public IUserPermissions CreatePermissions(IInterceptorSubject root, bool forOperation) => new Permissions(this, root, forOperation);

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

    private bool CanRead(RegisteredSubjectProperty property, IInterceptorSubject root) =>
        (!property.IsMetadata() || _configuration.PathProvider.IsPropertyEffectivelyIncluded(property)) &&
        !IsOfExcludedType(property.Parent, root, _configuration.ExcludeTypes) &&
        IsReadableByPath(_memberConfiguration, root, property);

    // A subject is visible when the tools build a path for it, which is exactly when search lists it, and browse lists it
    // in the tree, which leaves out what is below a subject of an excluded type.
    private bool IsVisible(RegisteredSubject subject, IInterceptorSubject root) =>
        ReferenceEquals(subject.Subject, root) ||
        (root.TryGetRegisteredSubject() is { } registeredRoot &&
            !IsOfExcludedType(subject, root, _configuration.ExcludeTypes) &&
            _configuration.TryGetSubjectPath(registeredRoot, subject) is not null);

    /// <summary>
    /// Gets whether the subject or one of the subjects that hold it below <paramref name="top"/>, through the first parent
    /// of each, is of one of <paramref name="excludeTypes"/>.
    /// </summary>
    public static bool IsOfExcludedType(RegisteredSubject subject, IInterceptorSubject top, Type[] excludeTypes)
    {
        if (excludeTypes.Length == 0)
        {
            return false;
        }

        foreach (var current in new FirstParentChain(subject))
        {
            if (ReferenceEquals(current.Subject, top))
            {
                return false;
            }

            var type = current.Subject.GetType();
            foreach (var excludedType in excludeTypes)
            {
                if (excludedType.IsAssignableFrom(type))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // The value the tools return for the member, so that a page shows no more than get_property.
    private object? GetValue(RegisteredSubjectProperty member) => _configuration.ApplyValueTransformations(member, member.GetValue());

    private sealed class Permissions(McpPageReadAccess access, IInterceptorSubject root, bool forOperation) : IUserPermissions
    {
        private readonly McpPageReadAccess _access = access;
        private readonly IInterceptorSubject _root = root;
        private readonly bool _forOperation = forOperation;
        private readonly Dictionary<RegisteredSubjectProperty, bool> _canRead = [];
        private readonly Dictionary<RegisteredSubject, bool> _isVisible = [];
        private readonly Lock _lock = new();

        // An operation refuses what the tools do not list as missing, such as a property their path provider leaves out.
        // The path of a member names every member, so a member of a subject the tools hide may resolve; the visibility of
        // its subject is checked as well.
        public bool CanRead(RegisteredSubjectProperty member) =>
            (!_forOperation || _access._configuration.PathProvider.IsPropertyEffectivelyIncluded(member)) &&
            IsVisible(member.Parent) &&
            GetCached(_canRead, member, static (access, property, root) => access.CanRead(property, root));

        public object? GetValue(RegisteredSubjectProperty member) => _access.GetValue(member);

        public bool CanWrite(RegisteredSubjectProperty member) => false;

        public bool CanWriteMetadata(RegisteredSubject subject, string? propertyName)
        {
            if (!_forOperation || !IsVisible(subject) || !MetadataTargets.CanHaveMetadata(subject, propertyName))
            {
                return false;
            }

            return _access._configuration.AccessPolicy is IMcpMetadataAccessPolicy policy &&
                policy.CanWriteMetadata(subject, propertyName);
        }

        public bool CanInvoke(RegisteredSubjectProperty member) => false;

        public bool CanEdit(RegisteredSubjectProperty member) =>
            _forOperation && IsVisible(member.Parent) && _access._configuration.IsAllowed(member, AuthorizationActions.Edit.Name);

        public bool CanAdminister(RegisteredSubjectProperty member) => false;

        public bool CanReadHistory(RegisteredSubjectProperty member) =>
            CanRead(member) && _access._configuration.IsAllowed(member, AuthorizationActions.History.Name);

        public bool IsVisible(RegisteredSubject subject) =>
            GetCached(_isVisible, subject, static (access, visibleSubject, root) => access.IsVisible(visibleSubject, root));

        public ActThroughResult GetActThrough(IReadOnlyCollection<string> roles) => ActThroughResult.Refuse(roles);

        private bool GetCached<TKey>(
            Dictionary<TKey, bool> cache, TKey key, Func<McpPageReadAccess, TKey, IInterceptorSubject, bool> decide)
            where TKey : notnull
        {
            lock (_lock)
            {
                if (cache.TryGetValue(key, out var cached))
                {
                    return cached;
                }
            }

            // Outside the lock, as resolving a path reads values, which may evaluate expressions.
            var allowed = decide(_access, key, _root);
            lock (_lock)
            {
                cache[key] = allowed;
            }

            return allowed;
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
