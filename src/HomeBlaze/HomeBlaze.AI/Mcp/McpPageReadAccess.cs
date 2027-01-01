using System.Diagnostics.CodeAnalysis;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services;
using HomeBlaze.Services.Metadata;
using HomeBlaze.Storage.Files;
using Namotion.Interceptor;
using Namotion.Interceptor.Mcp;
using Namotion.Interceptor.Mcp.Abstractions;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;

namespace HomeBlaze.AI.Mcp;

/// <summary>
/// The permissions of the caller of a method under a tool configuration, such as the reader of a page that a query
/// evaluates or the writer of the metadata that an operation sets: the permissions of the principal of the access policy
/// (see <see cref="AuthorizationMcpAccessPolicy.Permissions"/>), narrowed to what the tools list, and with values as the
/// tools return them, after the value transformations of the configuration. A property may be read when its path from the
/// root resolves back to it through the readable resolution of the tools, so every property on the path must be readable
/// and every subject it passes readable as well, as for get_property. Unlike the tools, every member is named on a path, so
/// that an expression may read a member the tools do not list, such as a derived title; a member that holds metadata, of
/// its subject or of a property, only when the tools list it; and no member of a subject that is not readable. A subject is
/// readable when the tools list it. A member of a subject, and a subject, below a subject of an excluded type of the
/// configuration is not readable. For an operation, a member is readable only when the tools list it, and the permissions
/// forward the questions an operation asks about its caller: whether it may write metadata, run the operation itself, and
/// read the <see cref="MarkdownFile.Content"/> of the page the operation runs on; for a query, nothing is writable and
/// nothing runs. They never write a member or administer. With an access policy that is no
/// <see cref="AuthorizationMcpAccessPolicy"/>, they write no metadata, run nothing, read no page text for an operation
/// and read no history.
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
    /// Gets the permissions for one invocation from <paramref name="root"/>, which decide with the permissions of the
    /// principal at this time, cache their answers per member and subject and may be asked concurrently.
    /// </summary>
    /// <param name="root">The root of the tools.</param>
    /// <param name="forOperation">
    /// Whether they are those of the caller of an operation, which reads only the members the tools list and writes the
    /// metadata the principal may write, such as SetMetadata; false for the reader of a query.
    /// </param>
    /// <param name="operation">
    /// The member of the operation that runs, or null. It runs as the principal may run it, such as ReplaceContent, and no
    /// other method runs. For an operation of a <see cref="MarkdownFile"/>, its <see cref="MarkdownFile.Content"/> is
    /// readable as the principal may read it, even though the tools do not list it.
    /// </param>
    public IUserPermissions CreatePermissions(IInterceptorSubject root, bool forOperation, RegisteredSubjectProperty? operation = null)
    {
        var principal = _configuration.AccessPolicy is AuthorizationMcpAccessPolicy authorization
            ? authorization.Permissions
            : FixedPermissions.DenyAll;
        var ownOperation = forOperation ? operation : null;
        var pageText = ownOperation?.Subject is MarkdownFile
            ? ownOperation.Parent.TryGetProperty(nameof(MarkdownFile.Content))
            : null;
        return new Permissions(this, principal, root, ownOperation, pageText, forOperation);
    }

    /// <summary>
    /// Creates the value transformation that leaves out of the order in the metadata of a container, and out of its
    /// ChildOrder, the names of the children that the tools do not list to the principal, so that the tools and page
    /// expressions name no hidden child.
    /// </summary>
    public IMcpValueTransformation CreateOrderTransformation(Func<IInterceptorSubject> rootSubjectProvider) =>
        new OrderTransformation(this, rootSubjectProvider);

    // Whether the path of the property from the root, built with the path provider of the configuration, resolves back to
    // it as get_property resolves.
    private static bool IsReadableByPath(McpServerConfiguration configuration, IInterceptorSubject root, RegisteredSubjectProperty property)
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

    // A subject is readable when the tools build a path for it, which is exactly when search lists it, and browse lists it
    // in the tree, which leaves out what is below a subject of an excluded type.
    private bool CanRead(RegisteredSubject subject, IInterceptorSubject root) =>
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

    private sealed class OrderTransformation(McpPageReadAccess access, Func<IInterceptorSubject> rootSubjectProvider) : IMcpValueTransformation
    {
        // The permissions are created only for a value that has an order. Their listing questions read no value through the
        // value transformations, so this does not recurse.
        public object? Transform(RegisteredSubjectProperty member, object? value) =>
            ChildOrdering.FilterOrder(
                member,
                value,
                (Access: access, RootSubjectProvider: rootSubjectProvider),
                static (state, container) => ChildOrdering.GetReadableNames(
                    container, state.Access.CreatePermissions(state.RootSubjectProvider(), forOperation: false)));
    }

    private sealed class Permissions(
        McpPageReadAccess access,
        IUserPermissions principal,
        IInterceptorSubject root,
        RegisteredSubjectProperty? operation,
        RegisteredSubjectProperty? pageText,
        bool forOperation) : IUserPermissions
    {
        private readonly McpPageReadAccess _access = access;
        private readonly IUserPermissions _principal = principal;
        private readonly IInterceptorSubject _root = root;
        private readonly RegisteredSubjectProperty? _operation = operation;
        private readonly RegisteredSubjectProperty? _pageText = pageText;
        private readonly bool _forOperation = forOperation;
        private readonly Dictionary<RegisteredSubjectProperty, bool> _canRead = [];
        private readonly Dictionary<RegisteredSubject, bool> _canReadSubject = [];
        private readonly Lock _lock = new();

        // An operation refuses what the tools do not list as missing, such as a property their path provider leaves out.
        // The path of a member names every member, so a member of a subject the tools hide may resolve; whether its subject
        // can be read is checked as well.
        public bool CanRead(RegisteredSubjectProperty member)
        {
            // The listing filters what the tools output, not what the caller is authorized to do, so it is left out here.
            if (_pageText is not null && ReferenceEquals(member, _pageText))
            {
                return _principal.CanRead(member);
            }

            return (!_forOperation || _access._configuration.PathProvider.IsPropertyEffectivelyIncluded(member)) &&
                CanRead(member.Parent) &&
                GetCached(_canRead, member, static (access, property, root) => access.CanRead(property, root));
        }

        public bool CanRead(RegisteredSubject subject) =>
            GetCached(_canReadSubject, subject, static (access, readSubject, root) => access.CanRead(readSubject, root));

        // The value the tools return for the member, so that a page shows no more than get_property.
        public object? GetValue(RegisteredSubjectProperty member) =>
            _access._configuration.ApplyValueTransformations(member, _principal.GetValue(member));

        // Pages read for MCP tools never administer, see CanAdminister.
        public bool IsFullAdministrator => false;

        public bool CanWrite(RegisteredSubjectProperty member) => false;

        public bool CanWriteMetadata(RegisteredSubject subject, string? propertyName) =>
            _forOperation && CanRead(subject) && _principal.CanWriteMetadata(subject, propertyName);

        // A query runs nothing; an operation, such as ReplaceText, asks whether its caller may run it, and no other method.
        // As for the page text, the listing is an output filter, not authorization, so it is left out for this member.
        public bool CanInvoke(RegisteredSubjectProperty member) =>
            ReferenceEquals(member, _operation) && _principal.CanInvoke(member);

        public bool CanAdminister(RegisteredSubjectProperty member) => false;

        public bool CanReadHistory(RegisteredSubjectProperty member) => CanRead(member) && _principal.CanReadHistory(member);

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
