using System.Text.Json;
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
/// A configuration property whose JSON value does not convert is skipped. A configuration file is read
/// that way without a word. A caller that asks for it is told which properties were skipped.
/// </summary>
public class ConfigurableSubjectSerializerSkippedPropertyTests
{
    private const string TypeName = "HomeBlaze.Services.Tests.Serialization.SubjectWithTypedProperties";

    private const string CamelCaseJson = $$"""
        {
            "$type": "{{TypeName}}",
            "count": "three",
            "name": "after",
            "child": { "$type": "Unknown.Type" },
            "enabled": true
        }
        """;

    // The JSON reader does not skip this like a value that does not convert. It throws another exception.
    private const string SubjectWithoutTypeJson = $$"""
        {
            "$type": "{{TypeName}}",
            "count": 3,
            "child": { "childConfig": "child" },
            "name": "after"
        }
        """;

    private const string PropertyNameJson = $$"""
        {
            "$type": "{{TypeName}}",
            "Count": "three",
            "Name": "after",
            "Child": { "$type": "Unknown.Type" },
            "Enabled": true
        }
        """;

    /// <param name="hasRegistry">
    /// A new subject with a registry gets its properties set in another way than one without. An existing
    /// subject is only updated when it has a registry.
    /// </param>
    /// <param name="typeProvider">Gets the types, and can get more of them later.</param>
    private static ConfigurableSubjectSerializer CreateSerializer(bool hasRegistry = true, TypeProvider? typeProvider = null)
    {
        typeProvider ??= new TypeProvider();
        typeProvider.AddTypes([typeof(SubjectWithTypedProperties), typeof(ChildSubject)]);

        var services = new ServiceCollection();
        if (hasRegistry)
        {
            services.AddSingleton(InterceptorSubjectContext.Create()
                .WithFullPropertyTracking()
                .WithRegistry()
                .WithLifecycle()
                .WithService<IPropertyLifecycleHandler>(
                    () => new PropertyAttributeInitializer(),
                    handler => handler is PropertyAttributeInitializer));
        }

        return new ConfigurableSubjectSerializer(typeProvider, services.BuildServiceProvider());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhenValueOfAConfigurationFileDoesNotConvert_ThenThePropertyIsSkippedAndTheOthersAreRead(bool hasRegistry)
    {
        // Arrange
        var serializer = CreateSerializer(hasRegistry);

        // Act
        var subject = Assert.IsType<SubjectWithTypedProperties>(serializer.Deserialize(CamelCaseJson));

        // Assert
        Assert.Equal(7, subject.Count);
        Assert.Null(subject.Child);
        Assert.Equal("after", subject.Name);
        Assert.True(subject.Enabled);
    }

    [Fact]
    public void WhenConfigurationFileUpdatesASubjectAndAValueDoesNotConvert_ThenThePropertyKeepsItsValueAndTheOthersAreRead()
    {
        // Arrange
        var serializer = CreateSerializer();
        var subject = Assert.IsType<SubjectWithTypedProperties>(
            serializer.Deserialize($$"""{ "$type": "{{TypeName}}", "count": 3, "name": "before" }"""));

        // Act
        serializer.UpdateConfiguration(subject, CamelCaseJson);

        // Assert
        Assert.Equal(3, subject.Count);
        Assert.Null(subject.Child);
        Assert.Equal("after", subject.Name);
        Assert.True(subject.Enabled);
    }

    [Theory]
    [InlineData(true, ConfigurationNaming.JsonProperty, CamelCaseJson)]
    [InlineData(false, ConfigurationNaming.JsonProperty, CamelCaseJson)]
    [InlineData(true, ConfigurationNaming.CSharpProperty, PropertyNameJson)]
    [InlineData(false, ConfigurationNaming.CSharpProperty, PropertyNameJson)]
    public void WhenCallerAsksForSkippedPropertiesAndValuesDoNotConvert_ThenDeserializeReportsEachOneAndReadsTheOthers(
        bool hasRegistry, ConfigurationNaming naming, string json)
    {
        // Arrange
        var serializer = CreateSerializer(hasRegistry);
        var skipped = new List<SkippedConfigurationProperty>();

        // Act
        var subject = Assert.IsType<SubjectWithTypedProperties>(
            serializer.Deserialize(json, created: null, skipped.Add, naming));

        // Assert
        Assert.Equal(7, subject.Count);
        Assert.Equal("after", subject.Name);
        Assert.True(subject.Enabled);

        var byName = skipped.ToDictionary(property => property.PropertyName);
        Assert.Equal(["Child", "Count"], byName.Keys.Order());
        Assert.Equal(typeof(int), byName["Count"].PropertyType);
        Assert.Equal("\"three\"", byName["Count"].Json);
        Assert.NotNull(byName["Count"].Exception);
        Assert.Equal(typeof(IInterceptorSubject), byName["Child"].PropertyType);
        Assert.Contains("Unknown.Type", byName["Child"].Json);
    }

    [Fact]
    public void WhenCallerAsksForSkippedPropertiesAndValuesDoNotConvert_ThenUpdateConfigurationReportsEachOneAndReadsTheOthers()
    {
        // Arrange
        var serializer = CreateSerializer();
        var subject = Assert.IsType<SubjectWithTypedProperties>(
            serializer.Deserialize($$"""{ "$type": "{{TypeName}}", "Count": 3 }""", ConfigurationNaming.CSharpProperty));
        var skipped = new List<SkippedConfigurationProperty>();

        // Act
        serializer.UpdateConfiguration(subject, PropertyNameJson, skipped.Add, ConfigurationNaming.CSharpProperty);

        // Assert
        Assert.Equal(3, subject.Count);
        Assert.Equal("after", subject.Name);
        Assert.True(subject.Enabled);
        Assert.Equal(["Child", "Count"], skipped.Select(property => property.PropertyName).Order());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhenSubjectInAConfigurationFileHasNoType_ThenDeserializeThrows(bool hasRegistry)
    {
        // Arrange
        var serializer = CreateSerializer(hasRegistry);
        IInterceptorSubject? created = null;

        // Act & Assert
        Assert.Throws<NotSupportedException>(() => serializer.Deserialize(SubjectWithoutTypeJson));
        Assert.Throws<NotSupportedException>(() => serializer.Deserialize(SubjectWithoutTypeJson, subject => created = subject));
        Assert.Throws<NotSupportedException>(() => serializer.Deserialize(SubjectWithoutTypeJson, created: null, skipped: null));
        Assert.NotNull(created);
    }

    [Fact]
    public void WhenConfigurationFileUpdatesASubjectAndASubjectInItHasNoType_ThenUpdateConfigurationThrows()
    {
        // Arrange
        var serializer = CreateSerializer();
        var subject = Assert.IsType<SubjectWithTypedProperties>(
            serializer.Deserialize($$"""{ "$type": "{{TypeName}}", "name": "before" }"""));

        // Act & Assert
        Assert.Throws<NotSupportedException>(() => serializer.UpdateConfiguration(subject, SubjectWithoutTypeJson));
        Assert.Throws<NotSupportedException>(() => serializer.UpdateConfiguration(subject, SubjectWithoutTypeJson, skipped: null));
        Assert.Null(subject.Child);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhenCallerAsksForSkippedPropertiesAndASubjectHasNoType_ThenDeserializeReportsThePropertyAndReadsTheOthers(
        bool hasRegistry)
    {
        // Arrange
        var serializer = CreateSerializer(hasRegistry);
        var skipped = new List<SkippedConfigurationProperty>();

        // Act
        var subject = Assert.IsType<SubjectWithTypedProperties>(
            serializer.Deserialize(SubjectWithoutTypeJson, created: null, skipped.Add));

        // Assert
        var property = Assert.Single(skipped);
        Assert.Equal("Child", property.PropertyName);
        Assert.Equal(typeof(IInterceptorSubject), property.PropertyType);
        Assert.Contains("childConfig", property.Json);
        Assert.IsType<NotSupportedException>(property.Exception);
        Assert.Null(subject.Child);
        Assert.Equal(3, subject.Count);
        Assert.Equal("after", subject.Name);
    }

    [Fact]
    public void WhenCallerAsksForSkippedPropertiesAndASubjectHasNoType_ThenUpdateConfigurationReportsThePropertyAndReadsTheOthers()
    {
        // Arrange
        var serializer = CreateSerializer();
        var subject = Assert.IsType<SubjectWithTypedProperties>(
            serializer.Deserialize($$"""{ "$type": "{{TypeName}}", "name": "before" }"""));
        var skipped = new List<SkippedConfigurationProperty>();

        // Act
        serializer.UpdateConfiguration(subject, SubjectWithoutTypeJson, skipped.Add);

        // Assert
        var property = Assert.Single(skipped);
        Assert.Equal("Child", property.PropertyName);
        Assert.IsType<NotSupportedException>(property.Exception);
        Assert.Null(subject.Child);
        Assert.Equal(3, subject.Count);
        Assert.Equal("after", subject.Name);
    }

    [Fact]
    public void WhenCallerAsksForSkippedPropertiesAndASetterThrows_ThenTheOthersAreReadThePropertyIsReportedAndTheExceptionIsThrown()
    {
        // Arrange
        var serializer = CreateSerializer();
        var skipped = new List<SkippedConfigurationProperty>();
        const string json = $$"""{ "$type": "{{TypeName}}", "Name": "{{SubjectWithTypedProperties.UnsupportedName}}", "Count": 3, "Enabled": true }""";
        IInterceptorSubject? created = null;

        // Act & Assert
        var exception = Assert.Throws<NotSupportedException>(
            () => serializer.Deserialize(json, subject => created = subject, skipped.Add, ConfigurationNaming.CSharpProperty));
        Assert.Equal("The name is not supported.", exception.Message);
        Assert.Same(exception, Assert.Single(skipped).Exception);
        var subject = Assert.IsType<SubjectWithTypedProperties>(created);
        Assert.Equal(3, subject.Count);
        Assert.True(subject.Enabled);
    }

    [Fact]
    public void WhenCallerAsksForSkippedPropertiesAndEveryValueConverts_ThenNothingIsReported()
    {
        // Arrange
        var serializer = CreateSerializer();
        var skipped = new List<SkippedConfigurationProperty>();
        const string json = $$"""
            {
                "$type": "{{TypeName}}",
                "Count": 2,
                "Child": { "$type": "HomeBlaze.Services.Tests.Serialization.ChildSubject", "ChildConfig": "child" }
            }
            """;

        // Act
        var subject = Assert.IsType<SubjectWithTypedProperties>(
            serializer.Deserialize(json, created: null, skipped.Add, ConfigurationNaming.CSharpProperty));
        serializer.UpdateConfiguration(subject, json, skipped.Add, ConfigurationNaming.CSharpProperty);

        // Assert
        Assert.Empty(skipped);
        Assert.Equal(2, subject.Count);
        Assert.Equal("child", Assert.IsType<ChildSubject>(subject.Child).ChildConfig);
    }

    [Theory]
    [InlineData(ConfigurationNaming.JsonProperty, "count")]
    [InlineData(ConfigurationNaming.CSharpProperty, "Count")]
    public void WhenAPropertyIsSkipped_ThenItsDescriptionNamesItsKey(ConfigurationNaming naming, string key)
    {
        // Arrange
        var serializer = CreateSerializer();
        var json = $$"""{ "$type": "{{TypeName}}", "{{key}}": "three" }""";
        var skipped = new List<SkippedConfigurationProperty>();
        serializer.Deserialize(json, created: null, skipped.Add, naming);

        // Act
        var description = ConfigurableSubjectSerializer.DescribeSkippedProperties(skipped, naming);

        // Assert
        Assert.StartsWith($"the value of '{key}' could not be applied: ", description);
    }

    [Fact]
    public void WhenValuesAreSkipped_ThenSerializeWritesThemAsTheyWereRead()
    {
        // Arrange
        var serializer = CreateSerializer();
        var skipped = new List<SkippedConfigurationProperty>();
        var subject = Assert.IsType<SubjectWithTypedProperties>(serializer.Deserialize(CamelCaseJson, created: null, skipped.Add));
        subject.Name = "changed";

        // Act
        var json = serializer.Serialize(subject, skipped, out var kept);

        // Assert
        using var document = JsonDocument.Parse(json);
        Assert.Equal("changed", document.RootElement.GetProperty("name").GetString());
        Assert.Equal("Unknown.Type", document.RootElement.GetProperty("child").GetProperty("$type").GetString());
        Assert.Equal("three", document.RootElement.GetProperty("count").GetString());
        Assert.Equal(2, kept.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenAPropertyIsChangedWhileItsSkippedValueIsCreatedAgainAndFails_ThenTheSaveIsRefused(bool isReload)
    {
        // Arrange
        var typeProvider = new TypeProvider();
        var serializer = CreateSerializer(typeProvider: typeProvider);
        var json = $$"""{ "$type": "{{TypeName}}", "child": { "$type": "{{typeof(FailingChildSubject).FullName}}" } }""";
        var skipped = new List<SkippedConfigurationProperty>();
        var subject = Assert.IsType<SubjectWithTypedProperties>(serializer.Deserialize(json, created: null, skipped.Add));
        typeProvider.AddTypes([typeof(FailingChildSubject)]);
        FailingChildSubject.Creating = () => subject.Child = new ChildSubject();

        // Act
        var remaining = new List<SkippedConfigurationProperty>();
        try
        {
            if (isReload)
            {
                serializer.ReplaceConfiguration(subject, json, skipped, remaining.Add);
            }
            else
            {
                remaining.AddRange(serializer.ApplySkipped(subject, json, skipped));
            }
        }
        finally
        {
            FailingChildSubject.Creating = null;
        }

        // Assert
        Assert.IsType<ChildSubject>(subject.Child);
        var exception = Assert.Throws<InvalidOperationException>(() => serializer.Serialize(subject, remaining, out _));
        Assert.StartsWith("Nothing was saved: 'child' was changed", exception.Message);
    }

    [Fact]
    public void WhenASkippedValueIsAppliedAndItsSetterFillsAnotherSkippedProperty_ThenTheSaveKeepsTheValueOfThatOne()
    {
        // Arrange
        var typeProvider = new TypeProvider();
        typeProvider.AddTypes([typeof(SubjectWithFillingSetter)]);
        var serializer = CreateSerializer(typeProvider: typeProvider);
        var json = $$"""
            {
                "$type": "{{typeof(SubjectWithFillingSetter).FullName}}",
                "source": { "$type": "{{typeof(TestSubject).FullName}}" },
                "child": { "$type": "{{typeof(FailingChildSubject).FullName}}" }
            }
            """;
        var skipped = new List<SkippedConfigurationProperty>();
        var subject = Assert.IsType<SubjectWithFillingSetter>(serializer.Deserialize(json, created: null, skipped.Add));
        typeProvider.AddTypes([typeof(TestSubject), typeof(FailingChildSubject)]);

        // Act
        var remaining = serializer.ApplySkipped(subject, json, skipped);
        var saved = serializer.Serialize(subject, remaining, out _);

        // Assert
        Assert.IsType<TestSubject>(subject.Source);
        Assert.IsType<ChildSubject>(subject.Child);
        using var document = JsonDocument.Parse(saved);
        Assert.Equal(typeof(FailingChildSubject).FullName, document.RootElement.GetProperty("child").GetProperty("$type").GetString());
    }

    [Fact]
    public void WhenAnUnreadableValueHasADiscriminatorOfAnotherMeaning_ThenItNamesNoMissingType()
    {
        // Arrange
        var serializer = CreateSerializer();
        var skipped = new List<SkippedConfigurationProperty>();

        // Act
        serializer.Deserialize(
            $$"""{ "$type": "{{TypeName}}", "count": { "$type": "timer" }, "child": { "$type": "Unknown.Type" } }""",
            created: null, skipped.Add);

        // Assert
        Assert.Empty(skipped.Single(property => property.PropertyName == "Count").UnknownTypeNames);
        Assert.Equal(["Unknown.Type"], skipped.Single(property => property.PropertyName == "Child").UnknownTypeNames);
    }
}

[InterceptorSubject]
public partial class SubjectWithTypedProperties : IConfigurable
{
    public SubjectWithTypedProperties()
    {
        Count = 7;
    }

    [Configuration]
    public partial int Count { get; set; }

    /// <summary>A name that the subject rejects when its configuration is applied to its properties.</summary>
    public const string UnsupportedName = "unsupported";

    [Configuration]
    public partial string? Name { get; set; }

    partial void OnNameChanging(ref string? newValue, ref bool cancel)
    {
        if (newValue == UnsupportedName)
        {
            throw new NotSupportedException("The name is not supported.");
        }
    }

    [Configuration]
    public partial IInterceptorSubject? Child { get; set; }

    [Configuration]
    public partial bool Enabled { get; set; }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
