using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Automation.Components.Editing;
using HomeBlaze.Services;
using HomeBlaze.Services.Lifecycle;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Automation.Components.Tests.Testing;

/// <summary>Automations outside a graph, for tests of the editor that need their configuration only.</summary>
internal static class TestAutomations
{
    /// <summary>The built-in roles of HomeBlaze over an empty graph, which every automation of the tests uses.</summary>
    public static AuthorizationService Authorization { get; } = CreateAuthorizationService();

    /// <summary>Creates an automation with the role <c>operator</c>, which <paramref name="configure"/> may change.</summary>
    public static Automation Create(Action<Automation>? configure = null)
    {
        var automation = Create(new SubjectPathResolver(InterceptorSubjectContext.Create(), () => null), Authorization);
        configure?.Invoke(automation);
        return automation;
    }

    /// <summary>
    /// An automation that is the root of a graph of its own, with the built-in roles over that graph, so that absolute
    /// paths resolve from it and the automation reads its values.
    /// </summary>
    public static Automation CreateRoot(Action<Automation>? configure = null)
    {
        var context = InterceptorSubjectContext
            .Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithParents()
            .WithService<ILifecycleHandler>(() => new MethodPropertyInitializer(), handler => handler is MethodPropertyInitializer);
        Automation? root = null;
        var automation = Create(new SubjectPathResolver(context, () => root), new AuthorizationService(context, () => root));
        ((IInterceptorSubject)automation).Context.AddFallbackContext(context);
        root = automation;
        configure?.Invoke(automation);
        return automation;
    }

    private static Automation Create(SubjectPathResolver resolver, AuthorizationService authorization) => new(
        resolver,
        TimeProvider.System,
        authorization,
        new ServiceCollection().BuildServiceProvider(),
        NullLogger<Automation>.Instance)
    {
        Roles = [BuiltInRoles.OperatorName]
    };

    /// <summary>The expressions of a rule with the key <c>rule</c> of a new automation.</summary>
    public static RuleExpressions Expressions(bool allowsEvent = false) => new(Create(), "rule", allowsEvent, FixedPermissions.DenyAll);

    // An Authorization subject without custom roles is the root of the empty graph.
    private static AuthorizationService CreateAuthorizationService()
    {
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry();
        var root = new global::HomeBlaze.Authorization.Authorization(context);
        return new AuthorizationService(context, () => root);
    }
}
