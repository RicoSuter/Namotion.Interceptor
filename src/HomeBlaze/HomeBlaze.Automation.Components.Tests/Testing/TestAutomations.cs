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
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Automation.Components.Tests.Testing;

/// <summary>Automations outside a graph, for tests of the editor that need their configuration only.</summary>
internal static class TestAutomations
{
    public static Automation Create(Action<Automation>? configure = null)
    {
        var automation = Create(new SubjectPathResolver(InterceptorSubjectContext.Create(), () => null));
        configure?.Invoke(automation);
        return automation;
    }

    /// <summary>An automation that is the root of a graph of its own, so that absolute paths resolve from it.</summary>
    public static Automation CreateRoot(Action<Automation>? configure = null)
    {
        var context = InterceptorSubjectContext
            .Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithParents()
            .WithService<ILifecycleHandler>(() => new MethodPropertyInitializer(), handler => handler is MethodPropertyInitializer);
        Automation? root = null;
        var automation = Create(new SubjectPathResolver(context, () => root));
        ((IInterceptorSubject)automation).Context.AddFallbackContext(context);
        root = automation;
        configure?.Invoke(automation);
        return automation;
    }

    private static Automation Create(SubjectPathResolver resolver) => new(
        resolver,
        TimeProvider.System,
        new AllowAll(),
        new ServiceCollection().BuildServiceProvider(),
        NullLogger<Automation>.Instance);

    /// <summary>The expressions of a rule with the key <c>rule</c> of a new automation.</summary>
    public static RuleExpressions Expressions(bool allowsEvent = false) => new(Create(), "rule", allowsEvent, FixedPermissions.DenyAll);

    private sealed class AllowAll : IAutomationAuthorizer
    {
        public string? GetOperationDenial(IInterceptorSubject automation, RegisteredSubjectProperty operation) => null;

        public string? GetPropertyWriteDenial(IInterceptorSubject automation, RegisteredSubjectProperty property) => null;
    }
}
