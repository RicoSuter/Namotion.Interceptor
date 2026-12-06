using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Automation.Blazor.Editing;
using HomeBlaze.Automation.Tests.Testing;
using HomeBlaze.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;

namespace HomeBlaze.Automation.Blazor.Tests.Testing;

/// <summary>Automations outside a graph, for tests of the editor that need their configuration only.</summary>
internal static class TestAutomations
{
    /// <summary>The built-in roles of HomeBlaze over an empty graph, which every automation of the tests uses.</summary>
    public static AuthorizationService Authorization { get; } = CreateAuthorization();

    /// <summary>Creates an automation with the role <c>everything</c>, which <paramref name="configure"/> may change.</summary>
    public static Automation Create(Action<Automation>? configure = null)
    {
        var automation = new Automation(
            new SubjectPathResolver(InterceptorSubjectContext.Create(), () => null),
            TimeProvider.System,
            Authorization,
            new ServiceCollection().BuildServiceProvider(),
            NullLogger<Automation>.Instance)
        {
            Roles = [BuiltInRoles.EverythingName]
        };
        configure?.Invoke(automation);
        return automation;
    }

    /// <summary>The expressions of a rule with the key <c>rule</c> of a new automation.</summary>
    public static RuleExpressions Expressions(bool allowsEvent = false) => new(Create(), "rule", allowsEvent, FixedPermissions.DenyAll);

    // An Authorization subject without custom roles is the root of the empty graph.
    private static AuthorizationService CreateAuthorization()
    {
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry();
        var root = new global::HomeBlaze.Authorization.Authorization(context);
        return TestAuthorization.CreateService(context, () => root);
    }
}
