using System.Text.Json;
using System.Text.Json.Serialization;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Services.Lifecycle;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Services.Tests.Serialization;

/// <summary>
/// The root subject of a configuration gets the keys it does not know, like a nested one, and is told which values could not be read.
/// </summary>
public class ConfigurableSubjectSerializerReadObserverTests
{
    private const string Type = "\"$type\": \"HomeBlaze.Services.Tests.Serialization.ObservingSubject\"";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhenValuesCannotBeRead_ThenTheSubjectIsToldAfterTheOthersAreSet(bool hasRegistry)
    {
        // Arrange
        var serializer = CreateSerializer(hasRegistry);
        var reported = new List<SkippedConfigurationProperty>();

        // Act
        var subject = (ObservingSubject)serializer.Deserialize(
            $$"""{ {{Type}}, "count": "three", "child": { "childConfig": 5 }, "name": "a" }""", created: null, reported.Add)!;

        // Assert
        Assert.Equal(["created a: Child, Count"], subject.Reads);
        Assert.Equal(["Child", "Count"], reported.Select(property => property.PropertyName).Order());
    }

    [Fact]
    public void WhenTheConfigurationIsReadAgain_ThenTheSubjectIsToldEachTimeThatItIsNotNew()
    {
        // Arrange
        var serializer = CreateSerializer(hasRegistry: true);
        var subject = (ObservingSubject)serializer.Deserialize($$"""{ {{Type}}, "name": "a" }""")!;

        // Act
        serializer.UpdateConfiguration(subject, """{ "count": "three" }""");
        serializer.ReplaceConfiguration(subject, """{ "name": "b" }""", skipped: null);

        // Assert
        Assert.Equal(["created a: ", "read again a: Count", "read again b: "], subject.Reads);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhenAKeyAtTheTopLevelIsUnknown_ThenTheExtensionDataHoldsItAndItIsWrittenBack(bool hasRegistry)
    {
        // Arrange
        var serializer = CreateSerializer(hasRegistry);

        // Act
        var subject = (ObservingSubject)serializer.Deserialize($$"""{ {{Type}}, "nmae": "a", "Name": "b", "reads": [], "count": "three" }""")!;

        // Assert: a value that could not be read is no unknown key, and neither is the type.
        Assert.Equal(["Name", "nmae", "reads"], subject.UnknownKeys!.Keys.Order(StringComparer.Ordinal));
        Assert.Contains("\"nmae\": \"a\"", serializer.Serialize(subject));
    }

    [Fact]
    public void WhenAnUnknownKeyIsCorrected_ThenTheExtensionDataIsEmpty()
    {
        // Arrange
        var serializer = CreateSerializer(hasRegistry: true);
        var subject = (ObservingSubject)serializer.Deserialize($$"""{ {{Type}}, "nmae": "a" }""")!;

        // Act
        serializer.ReplaceConfiguration(subject, $$"""{ {{Type}}, "name": "a" }""", skipped: null);

        // Assert
        Assert.Null(subject.UnknownKeys);
    }

    [Fact]
    public void WhenPropertiesAreNamedAsDeclared_ThenTheirKeysAreKnown()
    {
        // Act
        var subject = (ObservingSubject)CreateSerializer(hasRegistry: true)
            .Deserialize($$"""{ {{Type}}, "Name": "a", "count": 3 }""", ConfigurationNaming.CSharpProperty)!;

        // Assert
        Assert.Equal(["count"], subject.UnknownKeys!.Keys);
    }

    private static ConfigurableSubjectSerializer CreateSerializer(bool hasRegistry)
    {
        var typeProvider = new TypeProvider();
        typeProvider.AddTypes([typeof(ObservingSubject), typeof(ChildSubject)]);
        var services = new ServiceCollection();
        if (hasRegistry)
        {
            services.AddSingleton(InterceptorSubjectContext.Create()
                .WithFullPropertyTracking()
                .WithRegistry()
                .WithLifecycle()
                .WithService<IPropertyLifecycleHandler>(
                    () => new PropertyAttributeInitializer(), handler => handler is PropertyAttributeInitializer));
        }

        return new ConfigurableSubjectSerializer(typeProvider, services.BuildServiceProvider());
    }
}

/// <summary>A subject that remembers what it is told about reading its configuration.</summary>
[InterceptorSubject]
public partial class ObservingSubject : IConfigurable, IConfigurationReadObserver
{
    [Configuration]
    public partial string? Name { get; set; }

    [Configuration]
    public partial int Count { get; set; }

    [Configuration]
    public partial ChildSubject? Child { get; set; }

    [JsonExtensionData]
    [JsonInclude]
    internal Dictionary<string, JsonElement>? UnknownKeys { get; set; }

    /// <summary>The kind of each read, the name at that time, and the properties that could not be read.</summary>
    internal List<string> Reads { get; } = [];

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    void IConfigurationReadObserver.OnConfigurationRead(IReadOnlyList<SkippedConfigurationProperty> skipped, bool isReadAgain) =>
        Reads.Add($"{(isReadAgain ? "read again" : "created")} {Name}: {string.Join(", ", skipped.Select(property => property.PropertyName).Order())}");
}
