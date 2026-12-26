using System.Text.Json.Nodes;
using HomeBlaze.Services;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Tests.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace HomeBlaze.Virtual.Tests;

public class HttpSubjectConfigurationTests
{
    private const string CableModem = """
        {
          "$type": "HomeBlaze.Virtual.HttpSubject",
          "title": "Cable modem",
          "sources": {
            "upstream": { "url": "http://192.168.100.1/rest/v1/cablemodem/upstream", "interval": "00:01:00" }
          },
          "properties": {
            "Channels": { "json": "$.upstream.channels[*]", "source": "upstream", "aggregate": "Count", "dataType": "Number", "state": {} },
            "LockedChannels": { "json": "$.upstream.channels[?@.lockStatus == true]", "source": "upstream", "aggregate": "Count", "dataType": "Number", "state": {} },
            "AllLocked": { "expression": "./LockedChannels == ./Channels", "dataType": "Boolean", "state": {} }
          }
        }
        """;

    // Also with the services that only the constructor for tests takes: dependency injection must not choose it.
    private static ConfigurableSubjectSerializer CreateSerializer()
    {
        var graph = new VirtualTestGraph();
        var services = new ServiceCollection()
            .AddSingleton(graph.Resolver)
            .AddSingleton(graph.Authorization)
            .AddSingleton<ILogger<HttpSubject>>(NullLogger<HttpSubject>.Instance)
            .AddSingleton<TimeProvider>(graph.TimeProvider)
            .AddSingleton(new HttpClient(new TestHttpHandler()))
            .BuildServiceProvider();
        var typeProvider = new TypeProvider();
        typeProvider.AddTypes([typeof(HttpSubject)]);
        return new ConfigurableSubjectSerializer(typeProvider, services);
    }

    [Fact]
    public void WhenAnHttpSubjectIsDeserializedAndSerialized_ThenTheConfigurationIsTheSame()
    {
        // Arrange
        var serializer = CreateSerializer();

        // Act
        var modem = Assert.IsType<HttpSubject>(serializer.Deserialize(CableModem));
        var json = serializer.Serialize(modem);

        // Assert
        Assert.Equal("Cable modem", modem.Title);
        Assert.Equal(TimeSpan.FromMinutes(1), modem.Sources!["upstream"].Interval);
        Assert.Equal("$.upstream.channels[*]", modem.Properties!["Channels"].Json);
        Assert.Equal(VirtualAggregate.Count, modem.Properties["Channels"].Aggregate);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(CableModem), JsonNode.Parse(json)), json);
    }

    [Fact]
    public void WhenASourceHasNoInterval_ThenItIsLeftOut()
    {
        // Arrange
        var serializer = CreateSerializer();
        var modem = Assert.IsType<HttpSubject>(serializer.Deserialize(CableModem));
        modem.Sources = new Dictionary<string, HttpSource> { ["upstream"] = new() { Url = "http://modem.local" } };

        // Act
        var json = serializer.Serialize(modem);

        // Assert
        Assert.Equal("""{"url":"http://modem.local"}""", JsonNode.Parse(json)!["sources"]!["upstream"]!.ToJsonString());
    }

    [Theory]
    [InlineData("\"Cable modem\"", "\"Modem\"", true)]
    [InlineData("00:01:00", "00:02:00", false)]
    [InlineData("$.upstream.channels[*]", "$.channels[*]", false)]
    [InlineData("\"Count\"", "\"Sum\"", false)]
    public void WhenTheConfigurationChanges_ThenOnlyTheTitleIsTakenInPlace(string oldText, string newText, bool expected)
    {
        // Act
        var result = ConfigurationUpdatePolicy.CanUpdateInPlace(
            typeof(HttpSubject), CableModem.Replace(oldText, newText), CableModem, null, ConfigurationNaming.JsonProperty);

        // Assert
        Assert.Equal(expected, result);
    }

    [Fact]
    public void WhenTheAssemblyIsRegistered_ThenTheHttpSubjectCanBeCreated()
    {
        // Arrange
        var typeProvider = new TypeProvider().AddAssembly(typeof(HttpSubject).Assembly);

        // Act
        var types = new SubjectTypeCatalog(new SubjectTypeRegistry(typeProvider)).GetCreatableTypes([]);

        // Assert
        var descriptor = Assert.Single(types, type => type.Type == typeof(HttpSubject));
        Assert.Equal(("HTTP subject", "Virtual", "Http"), (descriptor.DisplayName, descriptor.Group, descriptor.IconName));
    }
}
