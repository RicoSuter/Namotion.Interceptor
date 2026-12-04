using HomeBlaze.Services.Metadata;
using HomeBlaze.Storage.Abstractions.Metadata;
using Namotion.Interceptor;
using Namotion.Interceptor.Mcp;
using Namotion.Interceptor.Mcp.Abstractions;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;

namespace HomeBlaze.AI.Mcp;

/// <summary>
/// The order of the children of a folder or of the root of a storage as the tools show it: the order in the metadata of
/// the folder and its ChildOrder name only the children that the tools list.
/// </summary>
internal static class AgentOrderAccess
{
    /// <summary>
    /// Creates the value transformation that leaves out of the order in the metadata of a folder or of the root of a
    /// storage, and out of its ChildOrder, the names of the children that the tools do not list, so that the tools and
    /// page expressions name no hidden child.
    /// </summary>
    public static IMcpValueTransformation CreateOrderTransformation(McpServerConfiguration configuration, Func<IInterceptorSubject> rootSubjectProvider)
        => new OrderTransformation(configuration, rootSubjectProvider);

    private sealed class OrderTransformation(McpServerConfiguration configuration, Func<IInterceptorSubject> rootSubjectProvider) : IMcpValueTransformation
    {
        public object? Transform(RegisteredSubjectProperty member, object? value) =>
            ChildOrdering.FilterOrder(
                member,
                value,
                (Configuration: configuration, RootSubjectProvider: rootSubjectProvider),
                static (state, folder) => GetListedChildNames(folder, state.Configuration, state.RootSubjectProvider()));

        // The names of the children that the tools resolve at their path and list, as browse lists them.
        private static HashSet<string> GetListedChildNames(
            RegisteredSubject folder, McpServerConfiguration configuration, IInterceptorSubject root)
        {
            if (root.TryGetRegisteredSubject() is not { } registeredRoot)
            {
                return new HashSet<string>(StringComparer.Ordinal);
            }

            return ChildOrdering.GetListedNames(
                folder,
                (Configuration: configuration, Root: root, RegisteredRoot: registeredRoot),
                static (state, childrenProperty, child) => IsListed(
                    child.Subject,
                    childrenProperty.TryGetPath(state.Configuration.PathProvider, state.Root, child.Index),
                    childrenProperty.Parent,
                    state.RegisteredRoot,
                    state.Configuration));
        }

        private static bool IsListed(
            IInterceptorSubject child, string? path, RegisteredSubject folder, RegisteredSubject root, McpServerConfiguration configuration)
            => path is not null &&
                configuration.TryGetReadableSubject(root, path) is { } listed &&
                ReferenceEquals(listed.Subject, child) &&
                !McpPageReadAccess.IsOfExcludedType(listed, folder.Subject, configuration.ExcludeTypes);
    }
}
