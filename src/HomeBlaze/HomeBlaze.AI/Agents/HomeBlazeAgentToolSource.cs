using HomeBlaze.AI.Mcp;
using Namotion.Interceptor;
using Namotion.Interceptor.Mcp;
using Namotion.Interceptor.Mcp.Abstractions;
using Namotion.Interceptor.Mcp.Tools;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.AI.Agents;

/// <summary>
/// Creates the HomeBlaze MCP tools for agents with <see cref="HomeBlazeMcpConfigurationFactory.Create"/>.
/// </summary>
internal sealed class HomeBlazeAgentToolSource : IAgentToolSource
{
    private readonly IServiceProvider _serviceProvider;

    public HomeBlazeAgentToolSource(IServiceProvider serviceProvider)
    {
        _serviceProvider = serviceProvider;
    }

    public IReadOnlyList<McpToolInfo> CreateTools(bool isReadOnly, IMcpAccessPolicy accessPolicy)
    {
        var rootSubjectProvider = () => HomeBlazeMcpConfigurationFactory.GetLoadedRoot(_serviceProvider);
        var configuration = HomeBlazeMcpConfigurationFactory.Create(_serviceProvider, rootSubjectProvider, isReadOnly, accessPolicy);
        return new McpToolFactory(rootSubjectProvider, configuration).CreateTools();
    }

    public Func<RegisteredSubjectProperty, bool> CreateReadCheck(IMcpAccessPolicy accessPolicy) =>
        CreateReadCheck(accessPolicy, HomeBlazeMcpConfigurationFactory.GetLoadedRoot(_serviceProvider));

    /// <summary>
    /// Creates the check of <see cref="IAgentToolSource.CreateReadCheck"/> for the tools over <paramref name="root"/>.
    /// </summary>
    internal static Func<RegisteredSubjectProperty, bool> CreateReadCheck(IMcpAccessPolicy accessPolicy, IInterceptorSubject root)
    {
        var configuration = HomeBlazeMcpConfigurationFactory.CreateReadConfiguration(accessPolicy);
        return property => McpPageReadAccess.IsReadableByPath(configuration, root, property);
    }
}
