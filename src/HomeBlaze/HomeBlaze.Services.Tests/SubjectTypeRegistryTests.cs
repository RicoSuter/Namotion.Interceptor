using HomeBlaze.Services.Tests.Models;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Services.Tests;

public class SubjectTypeRegistryTests
{
    [Fact]
    public void WhenTypeIsAddedAfterFirstLookup_ThenItResolves()
    {
        // Arrange
        var typeProvider = new TypeProvider();
        var registry = new SubjectTypeRegistry(typeProvider);
        Assert.Null(registry.ResolveType(typeof(TestContainer).FullName!));

        // Act
        typeProvider.AddTypes([typeof(TestContainer)]);

        // Assert
        Assert.Equal(typeof(TestContainer), registry.ResolveType(typeof(TestContainer).FullName!));
        Assert.Contains(typeof(TestContainer), registry.RegisteredTypes);
    }

    [Fact]
    public void WhenTypesAreAddedAfterATypeWasResolvedByItsQualifiedName_ThenItStaysRegistered()
    {
        // Arrange
        var typeProvider = new TypeProvider();
        var registry = new SubjectTypeRegistry(typeProvider);
        Assert.Equal(typeof(ConcreteTestSubject), registry.ResolveType(typeof(ConcreteTestSubject).AssemblyQualifiedName!));

        // Act
        typeProvider.AddTypes([typeof(TestContainer)]);

        // Assert
        Assert.Contains(typeof(ConcreteTestSubject), registry.RegisteredTypes);
        Assert.True(registry.IsRegistered(typeof(ConcreteTestSubject)));
    }

    [Fact]
    public void WhenAnAbstractSubjectTypeIsProvided_ThenItIsNotRegistered()
    {
        // Arrange
        var typeProvider = new TypeProvider();
        typeProvider.AddTypes([typeof(AbstractTestSubject), typeof(ConcreteTestSubject)]);
        var registry = new SubjectTypeRegistry(typeProvider);

        // Act
        var types = registry.RegisteredTypes;

        // Assert
        Assert.Contains(typeof(ConcreteTestSubject), types);
        Assert.DoesNotContain(typeof(AbstractTestSubject), types);
        Assert.Null(registry.ResolveType(typeof(AbstractTestSubject).FullName!));
    }
}

[InterceptorSubject]
public abstract partial class AbstractTestSubject
{
    public partial string? Name { get; set; }
}

[InterceptorSubject]
public partial class ConcreteTestSubject : AbstractTestSubject
{
    public partial int Count { get; set; }
}
