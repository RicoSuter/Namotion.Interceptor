using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Metadata;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Attributes;

namespace HomeBlaze.Authorization.Tests.Subjects;

/// <summary>A subject with a state that publishes its changes and one that does not.</summary>
[InterceptorSubject]
public partial class PartlyPublishedThing
{
    /// <summary>The unit of both states, so that their metadata depends on a tracked value.</summary>
    public partial StateUnit Unit { get; set; }

    public decimal Published => 1m;

    [Derived]
    [PropertyAttribute(nameof(Published), KnownAttributes.State)]
    public StateMetadata Published_State => new() { Unit = Unit };

    public object? Unpublished => 2m;

    [Derived]
    [PropertyAttribute(nameof(Unpublished), KnownAttributes.State)]
    public StateMetadata Unpublished_State => new() { Unit = Unit, PublishesChanges = false };
}
