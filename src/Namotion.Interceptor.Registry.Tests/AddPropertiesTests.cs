using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Tests.Models;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Change;

namespace Namotion.Interceptor.Registry.Tests;

/// <summary>
/// Tests adding several dynamic properties at once with <see cref="RegisteredSubject.AddProperties"/>.
/// </summary>
public class AddPropertiesTests
{
    [Fact]
    public void WhenPropertiesAreAddedAtOnce_ThenEachIsRegisteredInOrderAndPublishesItsInitialValue()
    {
        // Arrange
        var context = CreateContext();
        var person = new Person(context);
        var registered = person.TryGetRegisteredSubject()!;
        var published = new List<(string Name, object? Value)>();
        using var subscription = context.GetPropertyChangeObservable(System.Reactive.Concurrency.ImmediateScheduler.Instance)
            .Subscribe(change => published.Add((change.Property.Name, change.GetNewValue<object?>())));

        // Act
        var added = registered.AddProperties(
            new SubjectPropertyDefinition("Extra", typeof(string), _ => "a"),
            SubjectPropertyDefinition.CreateAttribute(nameof(Person.FirstName), "Unit", typeof(string), _ => "b"));

        // Assert
        Assert.Equal(["Extra", "FirstName@Unit"], added.Select(property => property.Name));
        Assert.Same(added[0], registered.TryGetProperty("Extra"));
        Assert.Same(added[1], registered.TryGetProperty(nameof(Person.FirstName))!.TryGetAttribute("Unit"));
        Assert.Equal(["a", "b"], added.Select(property => property.GetValue()));
        Assert.Equal([("Extra", "a"), ("FirstName@Unit", "b")], published);
    }

    [Fact]
    public void WhenADefinitionIsAddedToTwoSubjects_ThenEachReadsAndWritesItsOwnValue()
    {
        // Arrange
        var context = CreateContext();
        var first = new Person(context) { FirstName = "First" };
        var second = new Person(context) { FirstName = "Second" };
        var definition = new SubjectPropertyDefinition(
            "Alias", typeof(string),
            subject => subject.Data.GetValueOrDefault((null, "alias")),
            (subject, value) => subject.Data[(null, "alias")] = value);

        // Act
        var firstProperty = first.TryGetRegisteredSubject()!.AddProperties(definition)[0];
        var secondProperty = second.TryGetRegisteredSubject()!.AddProperties(definition)[0];
        firstProperty.SetValue("a");
        secondProperty.SetValue("b");

        // Assert
        Assert.Equal("a", firstProperty.GetValue());
        Assert.Equal("b", secondProperty.GetValue());
        Assert.Same(first, firstProperty.Subject);
        Assert.Same(second, secondProperty.Subject);
    }

    [Theory]
    [InlineData("Extra", "Extra")]
    [InlineData("Extra", nameof(Person.FirstName))]
    public void WhenANameIsUsedAlready_ThenItThrowsAndAddsNoProperty(string firstName, string secondName)
    {
        // Arrange
        var person = new Person(CreateContext());
        var registered = person.TryGetRegisteredSubject()!;
        var count = registered.Properties.Length;

        // Act & Assert
        Assert.Throws<ArgumentException>(() => registered.AddProperties(
            new SubjectPropertyDefinition(firstName, typeof(string), _ => null),
            new SubjectPropertyDefinition(secondName, typeof(string), _ => null)));
        Assert.Equal(count, registered.Properties.Length);
        Assert.Equal(count, ((IInterceptorSubject)person).Properties.Count);
    }

    [Fact]
    public void WhenAnAttributeBelongsToNoProperty_ThenItThrowsAndAddsNoProperty()
    {
        // Arrange
        var person = new Person(CreateContext());
        var registered = person.TryGetRegisteredSubject()!;
        var count = registered.Properties.Length;

        // Act & Assert
        var exception = Assert.Throws<ArgumentException>(() => registered.AddProperties(
            new SubjectPropertyDefinition("Extra", typeof(string), _ => null),
            SubjectPropertyDefinition.CreateAttribute("Missing", "Unit", typeof(string), _ => null)));
        Assert.Contains("Missing", exception.Message);
        Assert.Equal(count, registered.Properties.Length);
        Assert.Equal(count, ((IInterceptorSubject)person).Properties.Count);
    }

    [Fact]
    public void WhenAnAttributeBelongsToALaterPropertyOfTheSameCall_ThenBothAreAdded()
    {
        // Arrange
        var registered = new Person(CreateContext()).TryGetRegisteredSubject()!;

        // Act
        var added = registered.AddProperties(
            SubjectPropertyDefinition.CreateAttribute("Extra", "Unit", typeof(string), _ => "b"),
            new SubjectPropertyDefinition("Extra", typeof(string), _ => "a"));

        // Assert
        Assert.Same(added[1], added[0].GetAttributedProperty());
        Assert.Same(added[0], added[1].TryGetAttribute("Unit"));
    }

    [Fact]
    public void WhenAPropertyThrowsWhileItAttaches_ThenTheOthersAreAttachedAndTheFirstExceptionIsThrown()
    {
        // Arrange
        var person = new Person(CreateContext());
        var registered = person.TryGetRegisteredSubject()!;
        var child = new Person();

        // Act
        var exception = Assert.Throws<InvalidOperationException>(() => registered.AddProperties(
            new SubjectPropertyDefinition("First", typeof(string), _ => throw new InvalidOperationException("First")),
            new SubjectPropertyDefinition("Second", typeof(string), _ => throw new InvalidOperationException("Second")),
            new SubjectPropertyDefinition("Child", typeof(Person), _ => child)));

        // Assert
        Assert.Equal("First", exception.Message);
        Assert.Same(child, Assert.Single(registered.TryGetProperty("Child")!.Children).Subject);
        Assert.NotNull(child.TryGetRegisteredSubject());
    }

    [Fact]
    public void WhenASinglePropertyIsAddedWithAUsedName_ThenTheExceptionNamesItsParameter()
    {
        // Arrange
        var registered = new Person(CreateContext()).TryGetRegisteredSubject()!;

        // Act
        var exception = Assert.Throws<ArgumentException>(() => registered.AddProperty(nameof(Person.FirstName), typeof(string), _ => null, null));

        // Assert
        Assert.Equal("name", exception.ParamName);
    }

    [Fact]
    public void WhenADefinitionIsDerived_ThenItThrows()
    {
        // Act & Assert
        Assert.Throws<ArgumentException>(() => new SubjectPropertyDefinition("Extra", typeof(string), _ => null, null, new DerivedAttribute()));
    }

    [Fact]
    public void WhenAddedPropertiesHoldSubjects_ThenTheSubjectsAreAttached()
    {
        // Arrange
        var context = CreateContext();
        var person = new Person(context);
        var firstChild = new Person();
        var secondChild = new Person();

        // Act
        var added = person.TryGetRegisteredSubject()!.AddProperties(
            new SubjectPropertyDefinition("FirstChild", typeof(Person), _ => firstChild),
            new SubjectPropertyDefinition("SecondChild", typeof(Person), _ => secondChild));

        // Assert
        Assert.Same(firstChild, Assert.Single(added[0].Children).Subject);
        Assert.Same(added[1], Assert.Single(secondChild.TryGetRegisteredSubject()!.Parents).Property);
    }

    private static IInterceptorSubjectContext CreateContext() =>
        InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry();
}
