using System.ComponentModel;
using System.Runtime.CompilerServices;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Metadata;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Services.Lifecycle;

/// <summary>
/// Lifecycle handler that registers State and Configuration registry attributes
/// from [State] and [Configuration] C# attributes on first attach.
/// </summary>
/// <remarks>
/// The attributes of the properties a subject type declares are added before <see cref="LifecycleInterceptor.SubjectAttached"/>
/// and before any <see cref="ISubjectPropertyInitializer"/> runs, so an initializer that adds one of them itself must check
/// <see cref="RegisteredSubjectProperty.TryGetAttribute"/> first.
/// </remarks>
// After the context is inherited, without which a child finds no registry. Before the method properties are added, so that
// a subject still has the properties of its type, which key the cache.
[RunsAfter(typeof(SubjectRegistry), typeof(ContextInheritanceHandler)), RunsBefore(typeof(MethodPropertyInitializer))]
public class PropertyAttributeInitializer : ILifecycleHandler, IPropertyLifecycleHandler
{
    // Per property dictionary of a subject type, which all its instances share until a property is added. Weak, so that
    // the types of an unloaded plugin are not kept alive.
    private static readonly ConditionalWeakTable<IReadOnlyDictionary<string, SubjectPropertyMetadata>, SubjectPropertyMetadata[]> DefinitionsByProperties = new();

    // All attributes of a subject at once, as each addition copies the properties of the subject.
    public void HandleLifecycleChange(SubjectLifecycleChange change)
    {
        if (change.IsContextAttach && change.Subject.TryGetRegisteredSubject() is { } registeredSubject)
        {
            var properties = change.Subject.Properties;
            if (!DefinitionsByProperties.TryGetValue(properties, out var definitions))
            {
                definitions = CreateDefinitions(registeredSubject, out var isShared);

                // Not when another thread added a property meanwhile: an attribute may have hidden a definition that the other
                // subjects of the type need. This protects only what they share, not the addition to this subject.
                if (isShared && ReferenceEquals(change.Subject.Properties, properties))
                {
                    DefinitionsByProperties.TryAdd(properties, definitions);
                }
            }

            registeredSubject.AddProperties(definitions);
        }
    }

    // A property that is added to an attached subject or that a subject attaches with. The others have their attributes already.
    public void AttachProperty(SubjectPropertyLifecycleChange change)
    {
        if (change.Property.Metadata.IsDynamic &&
            change.Subject.TryGetRegisteredProperty(change.Property.Name) is { } property)
        {
            List<SubjectPropertyMetadata>? definitions = null;
            AddDefinitions(property, ref definitions);
            if (definitions is not null)
            {
                property.Parent.AddProperties(definitions);
            }
        }
    }

    public void DetachProperty(SubjectPropertyLifecycleChange change)
    {
    }

    /// <summary>
    /// Describes a subject that is not in the registry, with the same State and Configuration registry attributes that
    /// it gets on attach. The attributes are added to the subject's own properties, where a later attach keeps them. The
    /// subject is not attached, so a hosted service does not start.
    /// </summary>
    /// <remarks>
    /// The registry does not know the result and creates its own once the subject is attached. Use the registered
    /// subject of the registry when there is one.
    /// </remarks>
    public static RegisteredSubject DescribeDetachedSubject(IInterceptorSubject subject)
    {
        var description = new RegisteredSubject(subject);
        List<SubjectPropertyMetadata>? definitions = null;
        foreach (var property in description.Properties)
        {
            AddDefinitions(property, ref definitions);
        }

        if (definitions is not null)
        {
            description.AddProperties(definitions);
        }

        return description;
    }

    private static SubjectPropertyMetadata[] CreateDefinitions(RegisteredSubject registeredSubject, out bool isShared)
    {
        isShared = true;
        List<SubjectPropertyMetadata>? definitions = null;
        foreach (var property in registeredSubject.Properties)
        {
            if (property.Reference.Metadata.IsDynamic)
            {
                // Gets its attributes when it attaches, which another thread that adds it may be doing right now.
                isShared = false;
                continue;
            }

            isShared &= AddDefinitions(property, ref definitions);
        }

        return definitions?.ToArray() ?? [];
    }

    // Defines the attributes that the property has not got yet. False when it logged a conflict, which each subject reports.
    private static bool AddDefinitions(RegisteredSubjectProperty property, ref List<SubjectPropertyMetadata>? definitions)
    {
        var hasState = false;
        bool? isSecretConfiguration = null;

        // Merge fields: first explicitly-set value wins (class attributes come first)
        string? title = null;
        StateUnit? unit = null;
        int? position = null;
        bool? isCumulative = null;
        bool? isDiscrete = null;
        bool? isEstimated = null;
        bool? isHistorized = null;
        CategoryAttribute? categoryAttribute = null;

        foreach (var reflectionAttribute in property.ReflectionAttributes)
        {
            if (reflectionAttribute is StateAttribute stateAttribute)
            {
                hasState = true;

                title ??= stateAttribute.Title;

                if (unit == null && stateAttribute.IsUnitSet)
                    unit = stateAttribute.Unit;

                if (position == null && stateAttribute.IsPositionSet)
                    position = stateAttribute.Position;

                if (isCumulative == null && stateAttribute.IsCumulativeSet)
                    isCumulative = stateAttribute.IsCumulative;

                if (isDiscrete == null && stateAttribute.IsDiscreteSet)
                    isDiscrete = stateAttribute.IsDiscrete;

                if (isEstimated == null && stateAttribute.IsEstimatedSet)
                    isEstimated = stateAttribute.IsEstimated;

                if (isHistorized == null && stateAttribute.IsHistorizedSet)
                    isHistorized = stateAttribute.IsHistorized;
            }
            else if (reflectionAttribute is CategoryAttribute category)
            {
                // Also when its name is empty, which is how a class property opts out of the category of an interface.
                categoryAttribute ??= category;
            }
            else if (reflectionAttribute is ConfigurationAttribute configAttribute)
            {
                // Secret when any is, as a secret must never be shown.
                isSecretConfiguration = isSecretConfiguration == true || configAttribute.IsSecret;
            }
        }

        if (isSecretConfiguration is { } isSecret && property.TryGetAttribute(KnownAttributes.Configuration) is null)
        {
            var metadata = new ConfigurationMetadata
            {
                IsSecret = isSecret
            };
            (definitions ??= []).Add(ConstantProperty.CreateAttribute(property.Name, KnownAttributes.Configuration, metadata));
        }

        // Fail closed on the [State] + secret [Configuration] conflict: a secret must never be
        // exposed as state, so skip the State registration and leave the property usable as secret
        // configuration. This replaces a throw that aborted attach and, from the hosted root loader,
        // could stop the whole host (see #384 for making lifecycle handler failures recoverable).
        // The warning is best-effort (only if host logging was made available to the context, see
        // RootManager) and wrapped, so a disposed or faulting logging provider cannot re-abort attach.
        if (hasState && isSecretConfiguration == true)
        {
            var subject = property.Parent.Subject;
            try
            {
                subject.Context.GetServices<ILoggerFactory>().FirstOrDefault()?
                    .CreateLogger(typeof(PropertyAttributeInitializer).FullName!)
                    .LogWarning(
                        "Property '{Property}' on '{Subject}' has both [State] and [Configuration(IsSecret = true)]; " +
                        "the [State] attribute is ignored because secret configuration must not be exposed as state.",
                        property.Name, subject.GetType().Name);
            }
            catch
            {
                // Logging is diagnostics only; never let it reintroduce the fatal attach failure.
            }

            return false;
        }

        if (hasState && property.TryGetAttribute(KnownAttributes.State) is null)
        {
            var stateMetadata = new StateMetadata
            {
                Title = title,
                Unit = unit ?? StateUnit.Default,
                Position = position ?? int.MaxValue,
                IsCumulative = isCumulative ?? false,
                IsDiscrete = isDiscrete ?? false,
                IsEstimated = isEstimated ?? false,
                IsHistorized = isHistorized ?? true,
                Category = categoryAttribute.GetNormalizedCategory(),
            };
            (definitions ??= []).Add(ConstantProperty.CreateAttribute(property.Name, KnownAttributes.State, stateMetadata));
        }

        return true;
    }
}
