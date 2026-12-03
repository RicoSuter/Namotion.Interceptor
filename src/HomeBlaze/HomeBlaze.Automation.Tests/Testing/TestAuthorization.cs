using HomeBlaze.Authorization;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry.Paths;

namespace HomeBlaze.Automation.Tests.Testing;

/// <summary>The roles of HomeBlaze over a test graph, with custom roles in an <c>Authorization</c> subject at <c>/Authorization</c>.</summary>
internal static class TestAuthorization
{
    /// <summary>The name of the role of <see cref="DenyOpen"/>.</summary>
    public const string StormBlinds = "storm-blinds";

    /// <summary>The roles of the automations of the tests that need no other: <c>everything</c>.</summary>
    public static readonly string[] Everything = [BuiltInRoles.EverythingName];

    /// <summary>The roles of HomeBlaze over an empty graph, for automations outside a graph or with built-in roles only.</summary>
    public static AuthorizationService Shared { get; } = CreateService(new TestGraph());

    /// <summary>
    /// The roles of HomeBlaze over the graph, with paths separated by <c>/</c>, and the custom roles when given; the provider
    /// of the tools of agents is internal to another project.
    /// </summary>
    public static AuthorizationService CreateService(TestGraph graph, params AuthorizationRole[] roles)
    {
        var service = new AuthorizationService(graph.Context, new DefaultPathProvider('/'), () => graph.Root);
        if (roles.Length > 0)
        {
            AddRoles(graph, roles);
        }

        return service;
    }

    /// <summary>Attaches an <c>Authorization</c> subject with the custom roles under <c>/Authorization</c>, replacing an earlier one.</summary>
    public static void AddRoles(TestGraph graph, params AuthorizationRole[] roles)
    {
        var authorization = new global::HomeBlaze.Authorization.Authorization();
        authorization.ReplaceRoles(roles);
        graph.Add("Authorization", authorization);
    }

    /// <summary>The role <see cref="StormBlinds"/>, which includes <c>operator</c> and denies every member under the path of <c>/Blinds</c>.</summary>
    public static AuthorizationRole DenyBlindsPath() => new()
    {
        Name = StormBlinds,
        Includes = [BuiltInRoles.OperatorName],
        Deny = [new PermissionRule { Paths = ["Blinds/**"], Actions = [AuthorizationActions.Execute, PermissionAction.Write] }]
    };

    /// <summary>The role <see cref="StormBlinds"/>, which includes <c>operator</c> and denies calling <c>Open</c> of the test blinds.</summary>
    public static AuthorizationRole DenyOpen() => new()
    {
        Name = StormBlinds,
        Includes = [BuiltInRoles.OperatorName],
        Deny = [new PermissionRule { Types = [typeof(TestBlinds).FullName!], Paths = ["**/" + nameof(TestBlinds.Open)], Actions = [AuthorizationActions.Execute] }]
    };
}
