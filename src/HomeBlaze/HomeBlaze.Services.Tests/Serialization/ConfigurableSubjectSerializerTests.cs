using HomeBlaze.Services.Lifecycle;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor;
using Namotion.Interceptor.Hosting;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Services.Tests.Serialization;

public class ConfigurableSubjectSerializerTests
{
    private readonly ConfigurableSubjectSerializer _serializer;
    private readonly TypeProvider _typeProvider;
    private readonly TestConstructorDependency _constructorDependency = new();

    public ConfigurableSubjectSerializerTests()
    {
        _typeProvider = new TypeProvider();
        _typeProvider.AddTypes(
        [
            typeof(TestSubject),
            typeof(ParentSubject),
            typeof(ParentWithChildSubject),
            typeof(ChildSubject),
            typeof(SubjectWithList),
            typeof(SubjectWithDictionary),
            typeof(SubjectWithValueObjectList),
            typeof(SubjectWithIntKeyDictionary),
            typeof(Level1Subject),
            typeof(Level2Subject),
            typeof(Level3Subject),
            typeof(SubjectWithMixedProperties),
            typeof(SubjectWithConstructorDependency),
            typeof(SubjectWithAnyChild),
            typeof(SubjectWithDefaults),
            typeof(ActivatableTestSubject),
            typeof(ActivatableTestParent)
        ]);

        var services = new ServiceCollection();
        services.AddSingleton(_constructorDependency);
        var serviceProvider = services.BuildServiceProvider();

        _serializer = new ConfigurableSubjectSerializer(_typeProvider, serviceProvider);
    }

    // The serializer finds the configuration properties of a registered subject by their attributes in the registry.
    private static IInterceptorSubjectContext CreateContextWithConfigurationAttributes() =>
        InterceptorSubjectContext.Create()
            .WithRegistry()
            .WithLifecycle()
            .WithService<IPropertyLifecycleHandler>(
                () => new PropertyAttributeInitializer(),
                handler => handler is PropertyAttributeInitializer);

    #region Serialize Tests

    [Fact]
    public void Serialize_SimpleSubject_IncludesTypeDiscriminatorAndConfigProperties()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create();
        var subject = new TestSubject(context)
        {
            ConfigProperty = "test-value",
            StateProperty = "state-value"
        };

        // Act
        var json = _serializer.Serialize(subject);

        // Assert
        Assert.Contains("\"$type\"", json);
        Assert.Contains("HomeBlaze.Services.Tests.Serialization.TestSubject", json);
        Assert.Contains("\"configProperty\"", json);
        Assert.Contains("\"test-value\"", json);
    }

    [Fact]
    public void Serialize_SimpleSubject_ExcludesStateProperties()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create();
        var subject = new TestSubject(context)
        {
            ConfigProperty = "config",
            StateProperty = "should-not-appear"
        };

        // Act
        var json = _serializer.Serialize(subject);

        // Assert
        Assert.DoesNotContain("stateProperty", json);
        Assert.DoesNotContain("should-not-appear", json);
    }

    [Fact]
    public void Serialize_SubjectWithNestedValueObject_SerializesValueObjectFully()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create();
        var subject = new ParentSubject(context)
        {
            Name = "parent",
            Config = new NestedValueObject { SettingA = "a-value", SettingB = "b-value" }
        };

        // Act
        var json = _serializer.Serialize(subject);

        // Assert
        Assert.Contains("\"config\"", json);
        Assert.Contains("\"settingA\"", json);
        Assert.Contains("\"a-value\"", json);
        Assert.Contains("\"settingB\"", json);
        Assert.Contains("\"b-value\"", json);
    }

    [Fact]
    public void Serialize_SubjectWithNestedSubject_IncludesNestedTypeDiscriminator()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create();
        var child = new ChildSubject(context) { ChildConfig = "child-config", ChildState = "child-state" };
        var parent = new ParentWithChildSubject(context) { Name = "parent", Child = child };

        // Act
        var json = _serializer.Serialize(parent);

        // Assert
        Assert.Contains("\"$type\"", json);
        Assert.Contains("ParentWithChildSubject", json);
        Assert.Contains("\"child\"", json);
        Assert.Contains("\"childConfig\"", json);
        Assert.Contains("\"child-config\"", json);
        Assert.DoesNotContain("childState", json);
    }

    [Fact]
    public void Serialize_SubjectWithDictionary_SerializesAllEntriesWithTypeDiscriminators()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create();
        var subject = new SubjectWithDictionary(context)
        {
            Items = new Dictionary<string, ChildSubject>
            {
                ["first"] = new ChildSubject(context) { ChildConfig = "config-1", ChildState = "state-1" },
                ["second"] = new ChildSubject(context) { ChildConfig = "config-2", ChildState = "state-2" }
            }
        };

        // Act
        var json = _serializer.Serialize(subject);

        // Assert
        Assert.Contains("\"items\"", json);
        Assert.Contains("\"first\"", json);
        Assert.Contains("\"second\"", json);
        Assert.Contains("\"config-1\"", json);
        Assert.Contains("\"config-2\"", json);
        Assert.DoesNotContain("state-1", json);
        Assert.DoesNotContain("state-2", json);
    }

    [Fact]
    public void Serialize_SubjectWithIntKeyDictionary_SerializesAllEntries()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create();
        var subject = new SubjectWithIntKeyDictionary(context)
        {
            Items = new Dictionary<int, ChildSubject>
            {
                [0] = new ChildSubject(context) { ChildConfig = "pin-0-config" },
                [1] = new ChildSubject(context) { ChildConfig = "pin-1-config" }
            }
        };

        // Act
        var json = _serializer.Serialize(subject);

        // Assert
        Assert.Contains("\"items\"", json);
        Assert.Contains("\"0\"", json);  // JSON keys are always strings
        Assert.Contains("\"1\"", json);
        Assert.Contains("\"pin-0-config\"", json);
        Assert.Contains("\"pin-1-config\"", json);
    }

    [Fact]
    public void Serialize_SubjectWithList_SerializesAllEntriesWithTypeDiscriminators()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create();
        var subject = new SubjectWithList(context)
        {
            Items =
            [
                new ChildSubject(context) { ChildConfig = "item-1" },
                new ChildSubject(context) { ChildConfig = "item-2" }
            ]
        };

        // Act
        var json = _serializer.Serialize(subject);

        // Assert
        Assert.Contains("\"items\"", json);
        Assert.Contains("\"item-1\"", json);
        Assert.Contains("\"item-2\"", json);
    }

    [Fact]
    public void Serialize_NullConfigProperty_WritesNull()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create();
        var subject = new ParentSubject(context)
        {
            Name = "test",
            Config = null
        };

        // Act
        var json = _serializer.Serialize(subject);

        // Assert
        // With DefaultIgnoreCondition.WhenWritingNull, null properties are omitted
        Assert.DoesNotContain("\"config\"", json);
    }

    [Fact]
    public void Serialize_MixedProperties_OnlyIncludesConfigProperties()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create();
        var subject = new SubjectWithMixedProperties(context)
        {
            ConfigOne = "config-1",
            ConfigTwo = 42,
            StateOne = "state-1",
            StateTwo = true
        };

        // Act
        var json = _serializer.Serialize(subject);

        // Assert
        Assert.Contains("\"configOne\"", json);
        Assert.Contains("\"config-1\"", json);
        Assert.Contains("\"configTwo\"", json);
        Assert.Contains("42", json);
        Assert.DoesNotContain("stateOne", json);
        Assert.DoesNotContain("stateTwo", json);
    }

    [Theory]
    [InlineData(ConfigurationNaming.JsonProperty)]
    [InlineData(ConfigurationNaming.CSharpProperty)]
    public void WhenNoPropertyIsExcluded_ThenTheJsonEqualsThatOfSerialize(ConfigurationNaming naming)
    {
        // Arrange
        var context = CreateContextWithConfigurationAttributes();
        var subject = new SubjectWithList(context)
        {
            Items = [new ChildSubject(context) { ChildConfig = "a", ChildState = "s" }, new ChildSubject(context) { ChildConfig = "b" }]
        };
        var mixed = new SubjectWithMixedProperties(context) { ConfigOne = "one \"quoted\"", ConfigTwo = 2, StateOne = "state" };

        // Act
        var list = _serializer.Serialize(subject, static _ => false, naming);
        var scalars = _serializer.Serialize(mixed, static _ => false, naming);

        // Assert
        Assert.Equal(_serializer.Serialize(subject, naming), list);
        Assert.Equal(_serializer.Serialize(mixed, naming), scalars);
    }

    [Theory]
    [InlineData(ConfigurationNaming.CSharpProperty, "\"ConfigTwo\": 2")]
    [InlineData(ConfigurationNaming.JsonProperty, "\"configTwo\": 2")]
    public void WhenPropertyIsExcludedByItsDeclaredName_ThenItIsNotWrittenAndTheOthersAre(ConfigurationNaming naming, string expectedOther)
    {
        // Arrange
        var context = CreateContextWithConfigurationAttributes();
        var subject = new SubjectWithMixedProperties(context) { ConfigOne = "one", ConfigTwo = 2 };

        // Act
        var json = _serializer.Serialize(subject, static property => property.Name == nameof(SubjectWithMixedProperties.ConfigOne), naming);

        // Assert
        Assert.DoesNotContain("ConfigOne", json);
        Assert.DoesNotContain("configOne", json);
        Assert.Contains(expectedOther, json);
        Assert.Contains($"\"$type\": \"{typeof(SubjectWithMixedProperties).FullName}\"", json);
    }

    [Fact]
    public void WhenExcludedPropertyHoldsASubjectThatCannotBeWritten_ThenItsValueIsNotRead()
    {
        // Arrange
        var context = CreateContextWithConfigurationAttributes();
        var subject = new SubjectWithAnyChild(context) { Child = new PlainSubject(context) };

        // Act
        var json = _serializer.Serialize(subject, static property => property.Name == nameof(SubjectWithAnyChild.Child));

        // Assert
        Assert.DoesNotContain("child", json);
        Assert.Contains($"\"$type\": \"{typeof(SubjectWithAnyChild).FullName}\"", json);
        Assert.ThrowsAny<Exception>(() => _serializer.Serialize(subject));
    }

    [Fact]
    public void WhenExclusionNamesAPropertyOfANestedSubject_ThenTheNestedSubjectIsWrittenInFull()
    {
        // Arrange
        var context = CreateContextWithConfigurationAttributes();
        var subject = new ParentWithChildSubject(context) { Name = "parent", Child = new ChildSubject(context) { ChildConfig = "kept" } };

        // Act
        var json = _serializer.Serialize(
            subject, static property => property.Name is nameof(ParentWithChildSubject.Name) or nameof(ChildSubject.ChildConfig), ConfigurationNaming.CSharpProperty);

        // Assert
        Assert.DoesNotContain("\"Name\"", json);
        Assert.Contains("\"ChildConfig\": \"kept\"", json);
    }

    [Fact]
    public void WhenSubjectIsNotRegistered_ThenSerializingWithAnExclusionThrows()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create();
        var subject = new SubjectWithMixedProperties(context) { ConfigOne = "one" };

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => _serializer.Serialize(subject, static _ => false));
    }

    #endregion

    #region Deserialize Tests

    [Fact]
    public void Deserialize_SimpleSubject_CreatesCorrectTypeFromDiscriminator()
    {
        // Arrange
        var json = """
        {
            "$type": "HomeBlaze.Services.Tests.Serialization.TestSubject",
            "configProperty": "test-value"
        }
        """;

        // Act
        var result = _serializer.Deserialize(json);

        // Assert
        Assert.NotNull(result);
        Assert.IsType<TestSubject>(result);
    }

    [Fact]
    public void Deserialize_SimpleSubject_PopulatesConfigProperties()
    {
        // Arrange
        var json = """
        {
            "$type": "HomeBlaze.Services.Tests.Serialization.TestSubject",
            "configProperty": "deserialized-value"
        }
        """;

        // Act
        var result = _serializer.Deserialize(json) as TestSubject;

        // Assert
        Assert.NotNull(result);
        Assert.Equal("deserialized-value", result.ConfigProperty);
    }

    [Fact]
    public void Deserialize_SubjectWithNestedSubject_CreatesNestedInstance()
    {
        // Arrange
        var json = """
        {
            "$type": "HomeBlaze.Services.Tests.Serialization.ParentWithChildSubject",
            "name": "parent-name",
            "child": {
                "$type": "HomeBlaze.Services.Tests.Serialization.ChildSubject",
                "childConfig": "child-config-value"
            }
        }
        """;

        // Act
        var result = _serializer.Deserialize(json) as ParentWithChildSubject;

        // Assert
        Assert.NotNull(result);
        Assert.Equal("parent-name", result.Name);
        Assert.NotNull(result.Child);
        Assert.Equal("child-config-value", result.Child.ChildConfig);
    }

    [Fact]
    public void Deserialize_SubjectWithDictionary_DeserializesAllEntries()
    {
        // Arrange
        var json = """
        {
            "$type": "HomeBlaze.Services.Tests.Serialization.SubjectWithDictionary",
            "items": {
                "first": {
                    "$type": "HomeBlaze.Services.Tests.Serialization.ChildSubject",
                    "childConfig": "value-1"
                },
                "second": {
                    "$type": "HomeBlaze.Services.Tests.Serialization.ChildSubject",
                    "childConfig": "value-2"
                }
            }
        }
        """;

        // Act
        var result = _serializer.Deserialize(json) as SubjectWithDictionary;

        // Assert
        Assert.NotNull(result);
        Assert.Equal(2, result.Items.Count);
        Assert.Equal("value-1", result.Items["first"].ChildConfig);
        Assert.Equal("value-2", result.Items["second"].ChildConfig);
    }

    [Fact]
    public void Deserialize_SubjectWithIntKeyDictionary_DeserializesAllEntries()
    {
        // Arrange
        var json = """
        {
            "$type": "HomeBlaze.Services.Tests.Serialization.SubjectWithIntKeyDictionary",
            "items": {
                "0": {
                    "$type": "HomeBlaze.Services.Tests.Serialization.ChildSubject",
                    "childConfig": "pin-0"
                },
                "1": {
                    "$type": "HomeBlaze.Services.Tests.Serialization.ChildSubject",
                    "childConfig": "pin-1"
                }
            }
        }
        """;

        // Act
        var result = _serializer.Deserialize(json) as SubjectWithIntKeyDictionary;

        // Assert
        Assert.NotNull(result);
        Assert.Equal(2, result.Items.Count);
        Assert.Equal("pin-0", result.Items[0].ChildConfig);
        Assert.Equal("pin-1", result.Items[1].ChildConfig);
    }

    [Fact]
    public void Deserialize_DeepNestedSubject_DeserializesAllLevels()
    {
        // Arrange
        var json = """
        {
            "$type": "HomeBlaze.Services.Tests.Serialization.Level1Subject",
            "level1Config": "l1",
            "child": {
                "$type": "HomeBlaze.Services.Tests.Serialization.Level2Subject",
                "level2Config": "l2",
                "child": {
                    "$type": "HomeBlaze.Services.Tests.Serialization.Level3Subject",
                    "level3Config": "l3"
                }
            }
        }
        """;

        // Act
        var result = _serializer.Deserialize(json) as Level1Subject;

        // Assert
        Assert.NotNull(result);
        Assert.Equal("l1", result.Level1Config);
        Assert.NotNull(result.Child);
        Assert.Equal("l2", result.Child.Level2Config);
        Assert.NotNull(result.Child.Child);
        Assert.Equal("l3", result.Child.Child.Level3Config);
    }

    [Fact]
    public void Deserialize_MissingTypeDiscriminator_ReturnsNull()
    {
        // Arrange
        var json = """
        {
            "configProperty": "test"
        }
        """;

        // Act
        var result = _serializer.Deserialize(json);

        // Assert - Returns null for missing type discriminator
        Assert.Null(result);
    }

    [Fact]
    public void WhenDeserializedSubjectHasAHostedService_ThenItIsActivated()
    {
        // Arrange
        var json = """{"$type":"HomeBlaze.Services.Tests.Serialization.ActivatableTestSubject","configProperty":"x"}""";

        // Act
        var subject = (IInterceptorSubject)_serializer.Deserialize(json)!;

        // Assert
        Assert.Single(subject.GetHostedServiceAttachments());
    }

    [Fact]
    public void WhenDeserializedSubjectHasNoHostedService_ThenNothingIsAttached()
    {
        // Arrange
        var json = """{"$type":"HomeBlaze.Services.Tests.Serialization.TestSubject","configProperty":"x"}""";

        // Act
        var subject = (IInterceptorSubject)_serializer.Deserialize(json)!;

        // Assert
        Assert.Empty(subject.GetHostedServiceAttachments());
    }

    [Fact]
    public void WhenDeserializedSubjectConfiguresASubjectWithAHostedService_ThenTheNestedSubjectIsActivated()
    {
        // Arrange
        var json = """{"$type":"HomeBlaze.Services.Tests.Serialization.ActivatableTestParent","child":{"configProperty":"x"}}""";

        // Act
        var parent = (ActivatableTestParent)_serializer.Deserialize(json)!;

        // Assert
        Assert.NotNull(parent.Child);
        Assert.Equal("x", parent.Child.ConfigProperty);
        Assert.Single(parent.Child.GetHostedServiceAttachments());
    }

    [Fact]
    public void WhenDeserializedSubjectConfiguresAPolymorphicSubjectWithAHostedService_ThenTheNestedSubjectIsActivated()
    {
        // Arrange
        var json = """{"$type":"HomeBlaze.Services.Tests.Serialization.ActivatableTestParent","device":{"$type":"HomeBlaze.Services.Tests.Serialization.ActivatableTestSubject","configProperty":"x"}}""";

        // Act
        var parent = (ActivatableTestParent)_serializer.Deserialize(json)!;

        // Assert
        var device = Assert.IsType<ActivatableTestSubject>(parent.Device);
        Assert.Equal("x", device.ConfigProperty);
        Assert.Single(device.GetHostedServiceAttachments());
    }

    [Theory]
    [InlineData("[1, 2, 3]")]
    [InlineData("42")]
    [InlineData("\"text\"")]
    [InlineData("null")]
    public void WhenJsonIsNotAnObject_ThenDeserializeReturnsNull(string json)
    {
        // Act
        var result = _serializer.Deserialize(json);

        // Assert
        Assert.Null(result);
    }

    [Fact]
    public void WhenNestedSubjectHasConstructorDependency_ThenDeserializeCreatesItThroughTheServiceProvider()
    {
        // Arrange
        var json = """
        {
            "$type": "HomeBlaze.Services.Tests.Serialization.SubjectWithAnyChild",
            "child": {
                "$type": "HomeBlaze.Services.Tests.Serialization.SubjectWithConstructorDependency",
                "config": "configured"
            }
        }
        """;

        // Act
        var result = _serializer.Deserialize(json) as SubjectWithAnyChild;

        // Assert
        var child = Assert.IsType<SubjectWithConstructorDependency>(result?.Child);
        Assert.Same(_constructorDependency, child.GetDependency());
        Assert.Equal("configured", child.Config);
    }

    #endregion

    #region UpdateConfiguration Tests

    [Fact]
    public void UpdateConfiguration_UpdatesExistingProperties()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithLifecycle()
            .WithService<IPropertyLifecycleHandler>(
                () => new PropertyAttributeInitializer(),
                handler => handler is PropertyAttributeInitializer);
        var subject = new TestSubject(context) { ConfigProperty = "original" };
        var json = """{ "configProperty": "updated" }""";

        // Act
        _serializer.UpdateConfiguration(subject, json);

        // Assert
        Assert.Equal("updated", subject.ConfigProperty);
    }

    [Fact]
    public void UpdateConfiguration_DoesNotCreateNewInstance()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithLifecycle()
            .WithService<IPropertyLifecycleHandler>(
                () => new PropertyAttributeInitializer(),
                handler => handler is PropertyAttributeInitializer);
        var subject = new TestSubject(context) { ConfigProperty = "original" };
        var originalReference = subject;
        var json = """{ "configProperty": "updated" }""";

        // Act
        _serializer.UpdateConfiguration(subject, json);

        // Assert
        Assert.Same(originalReference, subject);
    }

    [Fact]
    public void UpdateConfiguration_IgnoresMissingProperties()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithLifecycle()
            .WithService<IPropertyLifecycleHandler>(
                () => new PropertyAttributeInitializer(),
                handler => handler is PropertyAttributeInitializer);
        var subject = new SubjectWithMixedProperties(context)
        {
            ConfigOne = "original-one",
            ConfigTwo = 100
        };
        var json = """{ "configOne": "updated-one" }""";

        // Act
        _serializer.UpdateConfiguration(subject, json);

        // Assert
        Assert.Equal("updated-one", subject.ConfigOne);
        Assert.Equal(100, subject.ConfigTwo); // Unchanged
    }

    [Fact]
    public void WhenTypeHasNoDefaultConfiguration_ThenReplaceConfigurationKeepsTheValueOfAMissingKey()
    {
        // Arrange
        var serializer = new ConfigurableSubjectSerializer(new TypeProvider(), new ServiceCollection().BuildServiceProvider());
        var subject = new SubjectWithDefaults(CreateContextWithConfigurationAttributes())
        {
            Label = "configured",
            Interval = 5
        };
        var json = """{ "label": "updated" }""";

        // Act
        serializer.ReplaceConfiguration(subject, json, skipped: null);

        // Assert
        Assert.Equal("updated", subject.Label);
        Assert.Equal(5, subject.Interval);
    }

    [Fact]
    public void WhenKeyIsMissing_ThenReplaceConfigurationSetsTheTypeDefault()
    {
        // Arrange
        var subject = new SubjectWithDefaults(CreateContextWithConfigurationAttributes())
        {
            Label = "configured",
            Interval = 5
        };
        var json = """{ "label": "updated" }""";

        // Act
        _serializer.ReplaceConfiguration(subject, json, skipped: null);

        // Assert
        Assert.Equal("updated", subject.Label);
        Assert.Equal(30, subject.Interval);
    }

    [Fact]
    public void WhenKeyWithNullDefaultIsMissing_ThenReplaceConfigurationSetsNullAndDetachesTheOldSubject()
    {
        // Arrange
        var oldChild = new ChildSubject { ChildConfig = "child" };
        var parent = new ParentWithChildSubject(CreateContextWithConfigurationAttributes())
        {
            Name = "parent",
            Child = oldChild
        };
        var json = """{ "name": "parent" }""";

        // Act
        _serializer.ReplaceConfiguration(parent, json, skipped: null);

        // Assert
        Assert.Null(parent.Child);
        Assert.Equal(0, oldChild.GetReferenceCount());
    }

    [Fact]
    public void WhenNestedSubjectHasConstructorDependency_ThenUpdateConfigurationCreatesItThroughTheServiceProvider()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithLifecycle()
            .WithService<IPropertyLifecycleHandler>(
                () => new PropertyAttributeInitializer(),
                handler => handler is PropertyAttributeInitializer);
        var subject = new SubjectWithAnyChild(context);
        var json = """
        {
            "child": {
                "$type": "HomeBlaze.Services.Tests.Serialization.SubjectWithConstructorDependency",
                "config": "configured"
            }
        }
        """;

        // Act
        _serializer.UpdateConfiguration(subject, json);

        // Assert
        var child = Assert.IsType<SubjectWithConstructorDependency>(subject.Child);
        Assert.Same(_constructorDependency, child.GetDependency());
        Assert.Equal("configured", child.Config);
    }

    [Fact]
    public void WhenUpdatedConfigurationReplacesASubjectWithAHostedService_ThenTheNewSubjectIsActivated()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithLifecycle()
            .WithService<IPropertyLifecycleHandler>(
                () => new PropertyAttributeInitializer(),
                handler => handler is PropertyAttributeInitializer);
        var parent = new ActivatableTestParent(context);
        var json = """{ "child": { "configProperty": "updated" } }""";

        // Act
        _serializer.UpdateConfiguration(parent, json);

        // Assert
        Assert.NotNull(parent.Child);
        Assert.Equal("updated", parent.Child.ConfigProperty);
        Assert.Single(parent.Child.GetHostedServiceAttachments());
    }

    [Fact]
    public void WhenAValueIsOnlyCheckedToConvert_ThenTheSubjectItCreatesIsNotActivated()
    {
        // Arrange
        var json = """{ "configProperty": "x" }""";

        // Act
        var canDeserialize = _serializer.CanDeserialize(json, typeof(CheckedActivatableTestSubject));

        // Assert
        Assert.True(canDeserialize);
        var created = CheckedActivatableTestSubject.LastCreated;
        Assert.NotNull(created);
        Assert.Equal("x", created.ConfigProperty);
        Assert.Empty(created.GetHostedServiceAttachments());
    }

    #endregion

    #region Round-trip Tests

    [Fact]
    public void RoundTrip_SimpleSubject_PreservesAllConfigProperties()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create();
        var original = new TestSubject(context)
        {
            ConfigProperty = "round-trip-value",
            StateProperty = "state-should-not-survive"
        };

        // Act
        var json = _serializer.Serialize(original);
        var deserialized = _serializer.Deserialize(json) as TestSubject;

        // Assert
        Assert.NotNull(deserialized);
        Assert.Equal(original.ConfigProperty, deserialized.ConfigProperty);
        Assert.NotEqual(original.StateProperty, deserialized.StateProperty); // State not preserved
    }

    [Fact]
    public void RoundTrip_SubjectWithDictionary_PreservesAllEntries()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create();
        var original = new SubjectWithDictionary(context)
        {
            Items = new Dictionary<string, ChildSubject>
            {
                ["key1"] = new ChildSubject(context) { ChildConfig = "value1" },
                ["key2"] = new ChildSubject(context) { ChildConfig = "value2" }
            }
        };

        // Act
        var json = _serializer.Serialize(original);
        var deserialized = _serializer.Deserialize(json) as SubjectWithDictionary;

        // Assert
        Assert.NotNull(deserialized);
        Assert.Equal(2, deserialized.Items.Count);
        Assert.Equal("value1", deserialized.Items["key1"].ChildConfig);
        Assert.Equal("value2", deserialized.Items["key2"].ChildConfig);
    }

    [Fact]
    public void RoundTrip_SubjectWithIntKeyDictionary_PreservesAllEntries()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create();
        var original = new SubjectWithIntKeyDictionary(context)
        {
            Items = new Dictionary<int, ChildSubject>
            {
                [0] = new ChildSubject(context) { ChildConfig = "pin-0" },
                [5] = new ChildSubject(context) { ChildConfig = "pin-5" },
                [10] = new ChildSubject(context) { ChildConfig = "pin-10" }
            }
        };

        // Act
        var json = _serializer.Serialize(original);
        var deserialized = _serializer.Deserialize(json) as SubjectWithIntKeyDictionary;

        // Assert
        Assert.NotNull(deserialized);
        Assert.Equal(3, deserialized.Items.Count);
        Assert.Equal("pin-0", deserialized.Items[0].ChildConfig);
        Assert.Equal("pin-5", deserialized.Items[5].ChildConfig);
        Assert.Equal("pin-10", deserialized.Items[10].ChildConfig);
    }

    [Fact]
    public void RoundTrip_SubjectWithNestedSubjects_PreservesHierarchy()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create();
        var original = new Level1Subject(context)
        {
            Level1Config = "level-1",
            Child = new Level2Subject(context)
            {
                Level2Config = "level-2",
                Child = new Level3Subject(context)
                {
                    Level3Config = "level-3"
                }
            }
        };

        // Act
        var json = _serializer.Serialize(original);
        var deserialized = _serializer.Deserialize(json) as Level1Subject;

        // Assert
        Assert.NotNull(deserialized);
        Assert.Equal("level-1", deserialized.Level1Config);
        Assert.NotNull(deserialized.Child);
        Assert.Equal("level-2", deserialized.Child.Level2Config);
        Assert.NotNull(deserialized.Child.Child);
        Assert.Equal("level-3", deserialized.Child.Child.Level3Config);
    }

    #endregion

    #region CanDeserialize Tests

    [Theory]
    [InlineData("5", typeof(int), true)]
    [InlineData("1.5", typeof(int), false)]
    [InlineData("1.5", typeof(double), true)]
    [InlineData("5", typeof(int?), true)]
    [InlineData("\"00:00:01.500\"", typeof(TimeSpan), true)]
    [InlineData("\"abc\"", typeof(TimeSpan), false)]
    [InlineData("\"Monday\"", typeof(DayOfWeek), true)]
    [InlineData("\"Someday\"", typeof(DayOfWeek), false)]
    [InlineData("\"text\"", typeof(string), true)]
    [InlineData("true", typeof(string), false)]
    public void WhenValueIsChecked_ThenTheResultMatchesWhatDeserializationAccepts(string json, Type propertyType, bool expected)
    {
        // Act
        var canDeserialize = _serializer.CanDeserialize(json, propertyType);

        // Assert
        Assert.Equal(expected, canDeserialize);
    }

    #endregion
}
