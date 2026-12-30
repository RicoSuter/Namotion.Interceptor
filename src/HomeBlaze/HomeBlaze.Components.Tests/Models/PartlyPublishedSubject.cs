using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Metadata;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Attributes;

namespace HomeBlaze.Components.Tests.Models;

/// <summary>A subject with a state that publishes its changes and one that does not.</summary>
[InterceptorSubject]
public partial class PartlyPublishedSubject
{
    public partial decimal Power { get; set; }

    [Derived]
    [PropertyAttribute(nameof(Power), KnownAttributes.State)]
    public StateMetadata Power_State => new();

    public object? Unpublished => 2m;

    [Derived]
    [PropertyAttribute(nameof(Unpublished), KnownAttributes.State)]
    public StateMetadata Unpublished_State => new() { PublishesChanges = false };
}
