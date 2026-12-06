using System.Collections.Immutable;
using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services.Metadata;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Services.Tests.Metadata;

public class MetadataValuesTests
{
    private static ImmutableDictionary<string, JsonElement> Parse(string json)
        => JsonElement.Parse(json).EnumerateObject().ToImmutableDictionary(property => property.Name, property => property.Value);

    [Fact]
    public void WhenTheSubjectAttachedAgainAfterItsRegistrationWasRead_ThenTheStaleRegistrationSetsNothingAndTheCurrentOneSets()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry();
        var child = new MetadataTestSubject();
        var store = new MetadataTestStore(context) { Child = child };
        var staleRegistration = child.TryGetRegisteredSubject()!;
        store.Child = null;
        store.Child = child;
        var current = Parse("""{ "navTitle": "Fan" }""");
        var stale = Parse("""{ "navTitle": "Pump" }""");
        var registration = child.TryGetRegisteredSubject()!;

        // Act
        MetadataValues.Set(registration, null, current);
        MetadataValues.Set(registration, nameof(MetadataTestSubject.Name), current);
        MetadataValues.Set(staleRegistration, null, stale);
        MetadataValues.Set(staleRegistration, nameof(MetadataTestSubject.Name), stale);

        // Assert
        Assert.NotSame(staleRegistration, registration);
        Assert.Same(current, child.GetMetadata());
        Assert.Same(current, registration.TryGetProperty(nameof(MetadataTestSubject.Name))!.GetMetadata());
    }

    [Fact]
    public void WhenTheSubjectAttachedAgainBeforeAnyValueWasSet_ThenTheStaleRegistrationAddsNothing()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry();
        var child = new MetadataTestSubject();
        var store = new MetadataTestStore(context) { Child = child };
        var staleRegistration = child.TryGetRegisteredSubject()!;
        store.Child = null;
        store.Child = child;

        // Act
        MetadataValues.Set(staleRegistration, null, Parse("""{ "navTitle": "Pump" }"""));

        // Assert
        Assert.Null(child.GetMetadata());
        Assert.Null(child.TryGetRegisteredSubject()!.TryGetProperty(KnownAttributes.Metadata));
    }

    [Fact]
    public void WhenTheSubjectIsNoLongerRegistered_ThenNothingIsSet()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry();
        var child = new MetadataTestSubject();
        var store = new MetadataTestStore(context) { Child = child };
        var staleRegistration = child.TryGetRegisteredSubject()!;
        store.Child = null;

        // Act
        MetadataValues.Set(staleRegistration, null, Parse("""{ "navTitle": "Pump" }"""));

        // Assert
        Assert.Null(staleRegistration.TryGetProperty(KnownAttributes.Metadata));
    }

    [Fact]
    public void WhenAFirstValueAddsTheMetadata_ThenItIsAddedUnderTheLockOfTheSubject()
    {
        // Arrange
        var handler = new LockRecordingHandler();
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry()
            .WithService<IPropertyLifecycleHandler>(() => handler, existing => ReferenceEquals(existing, handler));
        var child = new MetadataTestSubject();
        _ = new MetadataTestStore(context) { Child = child };
        var registration = child.TryGetRegisteredSubject()!;

        // Act
        MetadataValues.Set(registration, null, Parse("""{ "navTitle": "Pump" }"""));
        MetadataValues.Set(registration, nameof(MetadataTestSubject.Name), Parse("""{ "comment": "outside" }"""));

        // Assert
        Assert.Equal([true, true], handler.AddedUnderLock);
    }

    [Theory]
    [InlineData(null, KnownAttributes.Metadata)]
    [InlineData(nameof(MetadataTestSubject.Name), nameof(MetadataTestSubject.Name) + "@" + KnownAttributes.Metadata)]
    public void WhenTheMetadataIsMissing_ThenAskingAddsNothingAndTheFirstValueAddsTheMember(string? propertyName, string memberName)
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry();
        var child = new MetadataTestSubject();
        _ = new MetadataTestStore(context) { Child = child };
        var registration = child.TryGetRegisteredSubject()!;
        var values = Parse("""{ "navTitle": "Pump" }""");

        // Act
        var canHaveMetadata = MetadataTargets.CanHaveMetadata(registration, propertyName);
        var memberBefore = registration.TryGetProperty(memberName);
        MetadataValues.Set(registration, propertyName, values);
        var member = registration.TryGetProperty(MetadataValues.GetMemberName(propertyName));

        // Assert
        Assert.True(canHaveMetadata);
        Assert.Null(memberBefore);
        Assert.Equal(memberName, MetadataValues.GetMemberName(propertyName));
        Assert.NotNull(member);
        Assert.True(member.IsMetadata());
        Assert.Same(values, member.GetValue());
        Assert.True(MetadataTargets.CanHaveMetadata(registration, propertyName));
    }

    private sealed class LockRecordingHandler : IPropertyLifecycleHandler
    {
        public List<bool> AddedUnderLock { get; } = [];

        public void AttachProperty(SubjectPropertyLifecycleChange change)
        {
            if (change.Property.Name == KnownAttributes.Metadata || change.Property.Name.EndsWith($"@{KnownAttributes.Metadata}", StringComparison.Ordinal))
            {
                AddedUnderLock.Add(Monitor.IsEntered(MetadataValues.GetLock(change.Subject)));
            }
        }

        public void DetachProperty(SubjectPropertyLifecycleChange change)
        {
        }
    }
}
