using System.Text.Json;
using System.Text.Json.Nodes;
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
public class ConfigurableSubjectSerializerReadHandlerTests
{
    private const string Type = "\"$type\": \"HomeBlaze.Services.Tests.Serialization.SubjectWithReadHandler\"";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhenValuesCannotBeRead_ThenTheSubjectIsToldAfterTheOthersAreSet(bool hasRegistry)
    {
        // Arrange
        var serializer = CreateSerializer(hasRegistry);
        var reported = new List<SkippedConfigurationProperty>();

        // Act
        var subject = (SubjectWithReadHandler)serializer.Deserialize(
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
        var subject = (SubjectWithReadHandler)serializer.Deserialize($$"""{ {{Type}}, "name": "a" }""")!;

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
        var subject = (SubjectWithReadHandler)serializer.Deserialize($$"""{ {{Type}}, "nmae": "a", "Name": "b", "reads": [], "count": "three" }""")!;

        // Assert: a value that could not be read is no unknown key, and neither is the type.
        Assert.Equal(["Name", "nmae", "reads"], subject.UnknownKeys!.Keys.Order(StringComparer.Ordinal));
        Assert.Contains("\"nmae\": \"a\"", serializer.Serialize(subject));
    }

    [Fact]
    public void WhenAPropertyIsExcluded_ThenTheUnknownKeysAreStillWrittenBackAsTheyWere()
    {
        // Arrange
        var serializer = CreateSerializer(hasRegistry: true);
        var subject = (SubjectWithReadHandler)serializer.Deserialize($$"""{ {{Type}}, "nmae": "a", "name": "b" }""")!;

        // Act
        using var json = JsonDocument.Parse(serializer.Serialize(subject, property => property.Name == nameof(SubjectWithReadHandler.Name)));

        // Assert
        Assert.Equal(["$type", "count", "nmae"], json.RootElement.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.Equal("a", json.RootElement.GetProperty("nmae").GetString());
    }

    [Fact]
    public void WhenTheExtensionDataHasAnotherType_ThenItHoldsTheUnknownKeysAsWell()
    {
        // Arrange
        var serializer = CreateSerializer(hasRegistry: true);

        // Act
        var subject = (SubjectWithJsonObject)serializer.Deserialize(
            $$"""{ "$type": "{{typeof(SubjectWithJsonObject).FullName}}", "name": "a", "nmae": "b" }""")!;

        // Assert
        Assert.Equal("""{"nmae":"b"}""", subject.UnknownKeys!.ToJsonString());
        Assert.Contains("\"nmae\": \"b\"", serializer.Serialize(subject));
    }

    [Fact]
    public void WhenTheReaderDoesNotSupportAValue_ThenTheHandlerIsToldAlsoWithoutACallback()
    {
        // Act: nothing says which type the part has.
        var subject = (SubjectWithReadHandler)CreateSerializer(hasRegistry: true).Deserialize($$"""{ {{Type}}, "part": {}, "name": "a" }""")!;

        // Assert
        Assert.Equal(["created a: Part"], subject.Reads);
    }

    [Fact]
    public void WhenAnUnknownKeyIsCorrected_ThenTheExtensionDataIsEmpty()
    {
        // Arrange
        var serializer = CreateSerializer(hasRegistry: true);
        var subject = (SubjectWithReadHandler)serializer.Deserialize($$"""{ {{Type}}, "nmae": "a" }""")!;

        // Act
        serializer.ReplaceConfiguration(subject, $$"""{ {{Type}}, "name": "a" }""", skipped: null);

        // Assert
        Assert.Null(subject.UnknownKeys);
    }

    [Fact]
    public void WhenPropertiesAreNamedAsDeclared_ThenTheirKeysAreKnown()
    {
        // Act
        var subject = (SubjectWithReadHandler)CreateSerializer(hasRegistry: true)
            .Deserialize($$"""{ {{Type}}, "Name": "a", "count": 3 }""", ConfigurationNaming.CSharpProperty)!;

        // Assert
        Assert.Equal(["count"], subject.UnknownKeys!.Keys);
    }

    private static ConfigurableSubjectSerializer CreateSerializer(bool hasRegistry)
    {
        var typeProvider = new TypeProvider();
        typeProvider.AddTypes([typeof(SubjectWithReadHandler), typeof(ChildSubject), typeof(SubjectWithJsonObject)]);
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
public partial class SubjectWithReadHandler : IConfigurable, IConfigurationReadHandler
{
    [Configuration]
    public partial string? Name { get; set; }

    [Configuration]
    public partial int Count { get; set; }

    [Configuration]
    public partial ChildSubject? Child { get; set; }

    [Configuration]
    public partial IConfigurable? Part { get; set; }

    [JsonExtensionData]
    [JsonInclude]
    internal Dictionary<string, JsonElement>? UnknownKeys { get; set; }

    /// <summary>The kind of each read, the name at that time, and the properties that could not be read.</summary>
    public List<string> Reads { get; } = [];

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    void IConfigurationReadHandler.OnConfigurationRead(IReadOnlyList<SkippedConfigurationProperty> skipped, bool isReadAgain) =>
        Reads.Add($"{(isReadAgain ? "read again" : "created")} {Name}: {string.Join(", ", skipped.Select(property => property.PropertyName).Order())}");
}

/// <summary>A subject that holds its unknown keys as a JSON object.</summary>
[InterceptorSubject]
public partial class SubjectWithJsonObject : IConfigurable
{
    [Configuration]
    public partial string? Name { get; set; }

    [JsonExtensionData]
    public JsonObject? UnknownKeys { get; set; }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
