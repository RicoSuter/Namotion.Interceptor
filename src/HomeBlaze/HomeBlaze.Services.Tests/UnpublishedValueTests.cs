using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Metadata;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Attributes;
using Namotion.Interceptor.Tracking;

namespace HomeBlaze.Services.Tests;

public class UnpublishedValueTests
{
    [Theory]
    [InlineData(nameof(UnpublishedValueSubject.Published), true)]
    [InlineData(nameof(UnpublishedValueSubject.Unpublished), false)]
    public void WhenAPlainPropertyHasStateMetadata_ThenOnlyAPublishedOneIsExpressionReadableAndBothAreReadable(string name, bool isExpressionReadable)
    {
        // Arrange
        var property = CreateSubject(out _).TryGetRegisteredProperty(name)!;

        // Act & Assert
        Assert.Equal(isExpressionReadable, property.IsExpressionReadable());
        Assert.True(property.IsReadable());
    }

    [Fact]
    public void WhenAPlainPropertyHasNoStateMetadata_ThenItIsNotReadable()
    {
        // Arrange
        var property = CreateSubject(out _).TryGetRegisteredProperty(nameof(UnpublishedValueSubject.Internal))!;

        // Act & Assert
        Assert.False(property.IsReadable());
    }

    [Fact]
    public void WhenAValueIsNotPublished_ThenOnlyTheResolutionForARenderReadsIt()
    {
        // Arrange
        var subject = CreateSubject(out var resolver);
        const string path = "/" + nameof(UnpublishedValueSubject.Unpublished);

        // Act
        var value = resolver.ResolveValue(path, PathStyle.Canonical);
        var scopedValue = resolver.ResolveScopedValue(path, PathStyle.Canonical, subject);
        var rendered = resolver.ResolveScopedReadableProperty(path, PathStyle.Canonical, subject);
        var member = resolver.ResolveReadableProperty(nameof(UnpublishedValueSubject.Unpublished), PathStyle.Canonical, subject);

        // Assert
        Assert.Null(value);
        Assert.Null(scopedValue);
        Assert.Equal(2m, rendered?.GetValue());
        Assert.Equal(2m, member?.GetValue());
    }

    private static UnpublishedValueSubject CreateSubject(out SubjectPathResolver resolver)
    {
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry();
        var subject = new UnpublishedValueSubject(context);
        resolver = new SubjectPathResolver(context, () => subject);
        return subject;
    }
}

[InterceptorSubject]
public partial class UnpublishedValueSubject
{
    public object? Published => 1m;

    [Derived]
    [PropertyAttribute(nameof(Published), KnownAttributes.State)]
    public StateMetadata Published_State => new();

    public object? Unpublished => 2m;

    [Derived]
    [PropertyAttribute(nameof(Unpublished), KnownAttributes.State)]
    public StateMetadata Unpublished_State => new() { PublishesChanges = false };

    public object? Internal => 3m;
}
