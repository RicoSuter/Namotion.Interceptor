using System.Collections;
using System.Reactive.Concurrency;
using System.Text.Json;
using Namotion.Interceptor.Connectors.Tests.Models;
using Namotion.Interceptor.Connectors.Updates;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Change;

namespace Namotion.Interceptor.Connectors.Tests.Updates;

/// <summary>
/// Covers properties declared as <see cref="object"/> or as a plain interface. They classify as subject
/// references, but their value is not always a subject, so the update has to follow the value.
/// </summary>
public class SubjectUpdateBroadReferenceTests
{
    public static TheoryData<object> NonSubjectValues => new()
    {
        new Guid("5a2b3c4d-1e2f-4a5b-8c9d-0e1f2a3b4c5d"),
        "text",
        12.5m
    };

    [Theory]
    [MemberData(nameof(NonSubjectValues))]
    public void WhenObjectPropertyChangesToNonSubjectValue_ThenPartialUpdateCarriesValue(object value)
    {
        // Arrange
        var (node, changes, subscription) = CreateNodeWithChangeRecording();
        using var _ = subscription;

        // Act
        node.Payload = value;
        var update = SubjectUpdate.CreatePartialUpdateFromChanges(node, changes.ToArray(), []);

        // Assert
        var payloadUpdate = update.Subjects[update.Root][nameof(BroadReferenceNode.Payload)];
        Assert.Equal(SubjectPropertyUpdateKind.Value, payloadUpdate.Kind);
        Assert.Equal(value, payloadUpdate.Value);
        Assert.Null(payloadUpdate.Id);
    }

    [Theory]
    [MemberData(nameof(NonSubjectValues))]
    public void WhenObjectPropertyHoldsNonSubjectValue_ThenCompleteUpdateCarriesValue(object value)
    {
        // Arrange
        var node = new BroadReferenceNode(CreateContext()) { Payload = value };

        // Act
        var update = SubjectUpdate.CreateCompleteUpdate(node, []);

        // Assert
        var payloadUpdate = update.Subjects[update.Root][nameof(BroadReferenceNode.Payload)];
        Assert.Equal(SubjectPropertyUpdateKind.Value, payloadUpdate.Kind);
        Assert.Equal(value, payloadUpdate.Value);
        Assert.Null(payloadUpdate.Id);
    }

    [Fact]
    public void WhenObjectPropertyHoldsPlainObject_ThenCompleteUpdateCarriesValue()
    {
        // Arrange
        var value = new object();
        var node = new BroadReferenceNode(CreateContext()) { Payload = value };

        // Act
        var update = SubjectUpdate.CreateCompleteUpdate(node, []);

        // Assert
        var payloadUpdate = update.Subjects[update.Root][nameof(BroadReferenceNode.Payload)];
        Assert.Equal(SubjectPropertyUpdateKind.Value, payloadUpdate.Kind);
        Assert.Same(value, payloadUpdate.Value);
    }

    [Fact]
    public void WhenObjectAttributeHoldsNonSubjectValue_ThenUpdatesCarryValue()
    {
        // Arrange
        var (node, changes, subscription) = CreateNodeWithChangeRecording();
        using var _ = subscription;
        var value = Guid.NewGuid();

        // Act
        node.Name_Meta = value;
        var partialUpdate = SubjectUpdate.CreatePartialUpdateFromChanges(node, changes.ToArray(), []);
        var completeUpdate = SubjectUpdate.CreateCompleteUpdate(node, []);

        // Assert
        foreach (var update in new[] { partialUpdate, completeUpdate })
        {
            var nameUpdate = update.Subjects[update.Root][nameof(BroadReferenceNode.Name)];
            Assert.NotNull(nameUpdate.Attributes);
            var metaUpdate = nameUpdate.Attributes["Meta"];
            Assert.Equal(SubjectPropertyUpdateKind.Value, metaUpdate.Kind);
            Assert.Equal(value, metaUpdate.Value);
        }
    }

    [Fact]
    public void WhenObjectPropertyChangesToSubject_ThenPartialUpdateCarriesObjectReference()
    {
        // Arrange
        var (node, changes, subscription) = CreateNodeWithChangeRecording();
        using var _ = subscription;

        // Act
        node.Payload = new BroadReferenceNode { Name = "Child" };
        var update = SubjectUpdate.CreatePartialUpdateFromChanges(node, changes.ToArray(), []);

        // Assert
        var payloadUpdate = update.Subjects[update.Root][nameof(BroadReferenceNode.Payload)];
        Assert.Equal(SubjectPropertyUpdateKind.Object, payloadUpdate.Kind);
        Assert.Null(payloadUpdate.Value);
        Assert.NotNull(payloadUpdate.Id);
        Assert.Equal("Child", update.Subjects[payloadUpdate.Id][nameof(BroadReferenceNode.Name)].Value);
    }

    [Fact]
    public void WhenObjectPropertyHoldsSubject_ThenCompleteUpdateCarriesObjectReference()
    {
        // Arrange
        var node = new BroadReferenceNode(CreateContext()) { Payload = new BroadReferenceNode { Name = "Child" } };

        // Act
        var update = SubjectUpdate.CreateCompleteUpdate(node, []);

        // Assert
        var payloadUpdate = update.Subjects[update.Root][nameof(BroadReferenceNode.Payload)];
        Assert.Equal(SubjectPropertyUpdateKind.Object, payloadUpdate.Kind);
        Assert.NotNull(payloadUpdate.Id);
        Assert.Equal("Child", update.Subjects[payloadUpdate.Id][nameof(BroadReferenceNode.Name)].Value);
    }

    [Fact]
    public void WhenObjectPropertyChangesToNull_ThenUpdatesCarryNullObjectReference()
    {
        // Arrange
        var (node, changes, subscription) = CreateNodeWithChangeRecording();
        using var _ = subscription;
        node.Payload = Guid.NewGuid();
        changes.Clear();

        // Act
        node.Payload = null;
        var partialUpdate = SubjectUpdate.CreatePartialUpdateFromChanges(node, changes.ToArray(), []);
        var completeUpdate = SubjectUpdate.CreateCompleteUpdate(node, []);

        // Assert
        foreach (var update in new[] { partialUpdate, completeUpdate })
        {
            var payloadUpdate = update.Subjects[update.Root][nameof(BroadReferenceNode.Payload)];
            Assert.Equal(SubjectPropertyUpdateKind.Object, payloadUpdate.Kind);
            Assert.Null(payloadUpdate.Id);
            Assert.Null(payloadUpdate.Value);
        }
    }

    [Fact]
    public void WhenObjectPropertyChangesFromSubjectToValueInOneBatch_ThenUpdateCarriesOnlyTheValue()
    {
        // Arrange
        var (node, changes, subscription) = CreateNodeWithChangeRecording();
        using var _ = subscription;
        var value = Guid.NewGuid();

        // Act
        node.Payload = new BroadReferenceNode { Name = "Child" };
        node.Payload = value;
        var update = SubjectUpdate.CreatePartialUpdateFromChanges(node, changes.ToArray(), []);

        // Assert
        var payloadUpdate = update.Subjects[update.Root][nameof(BroadReferenceNode.Payload)];
        Assert.Equal(SubjectPropertyUpdateKind.Value, payloadUpdate.Kind);
        Assert.Equal(value, payloadUpdate.Value);
        Assert.Null(payloadUpdate.Id);
    }

    [Fact]
    public void WhenObjectPropertyChangesFromSubjectToNullInOneBatch_ThenUpdateCarriesNullObjectReference()
    {
        // Arrange
        var (node, changes, subscription) = CreateNodeWithChangeRecording();
        using var _ = subscription;

        // Act
        node.Payload = new BroadReferenceNode { Name = "Child" };
        node.Payload = null;
        var update = SubjectUpdate.CreatePartialUpdateFromChanges(node, changes.ToArray(), []);

        // Assert
        var payloadUpdate = update.Subjects[update.Root][nameof(BroadReferenceNode.Payload)];
        Assert.Equal(SubjectPropertyUpdateKind.Object, payloadUpdate.Kind);
        Assert.Null(payloadUpdate.Id);
    }

    [Fact]
    public void WhenInterfacePropertyHoldsSubjectOrNull_ThenUpdatesCarryObjectReference()
    {
        // Arrange
        var (node, changes, subscription) = CreateNodeWithChangeRecording();
        using var _ = subscription;

        // Act
        node.Formattable = new BroadReferenceNode { Name = "Child" };
        var subjectUpdate = SubjectUpdate.CreatePartialUpdateFromChanges(node, changes.ToArray(), []);
        changes.Clear();
        node.Formattable = null;
        var nullUpdate = SubjectUpdate.CreatePartialUpdateFromChanges(node, changes.ToArray(), []);

        // Assert
        var formattableUpdate = subjectUpdate.Subjects[subjectUpdate.Root][nameof(BroadReferenceNode.Formattable)];
        Assert.Equal(SubjectPropertyUpdateKind.Object, formattableUpdate.Kind);
        Assert.NotNull(formattableUpdate.Id);

        var nullFormattableUpdate = nullUpdate.Subjects[nullUpdate.Root][nameof(BroadReferenceNode.Formattable)];
        Assert.Equal(SubjectPropertyUpdateKind.Object, nullFormattableUpdate.Kind);
        Assert.Null(nullFormattableUpdate.Id);
    }

    [Fact]
    public void WhenInterfacePropertyHoldsNonSubjectImplementation_ThenCreatingUpdatesThrowsNotSupportedException()
    {
        // Arrange
        var (node, changes, subscription) = CreateNodeWithChangeRecording();
        using var _ = subscription;
        node.Formattable = 42.5m;

        // Act & Assert
        var partialException = Assert.Throws<NotSupportedException>(() =>
            SubjectUpdate.CreatePartialUpdateFromChanges(node, changes.ToArray(), []));
        var completeException = Assert.Throws<NotSupportedException>(() =>
            SubjectUpdate.CreateCompleteUpdate(node, []));

        Assert.Contains("BroadReferenceNode.Formattable", partialException.Message);
        Assert.Contains("'Decimal'", partialException.Message);
        Assert.Equal(partialException.Message, completeException.Message);
    }

    [Fact]
    public void WhenObjectPropertyHoldsSubjectCollection_ThenCreatingUpdatesThrowsNotSupportedException()
    {
        // Arrange
        var (node, changes, subscription) = CreateNodeWithChangeRecording();
        using var _ = subscription;
        node.Payload = new List<BroadReferenceNode> { new() { Name = "Item" } };

        // Act & Assert
        var partialException = Assert.Throws<NotSupportedException>(() =>
            SubjectUpdate.CreatePartialUpdateFromChanges(node, changes.ToArray(), []));
        Assert.Throws<NotSupportedException>(() =>
            SubjectUpdate.CreateCompleteUpdate(node, []));

        Assert.Contains("BroadReferenceNode.Payload", partialException.Message);
        Assert.Contains("'List<BroadReferenceNode>'", partialException.Message);
    }

    public static TheoryData<object, string> StructuralValues => new()
    {
        { new List<object>(), "List<Object>" },
        { Array.Empty<object>(), "Object[]" },
        { new Dictionary<string, object> { ["count"] = 1 }, "Dictionary<String, Object>" },
        { new List<Exception>(), "List<Exception>" },
        { new List<IFormattable> { new BroadReferenceNode { Name = "Item" } }, "List<IFormattable>" },
        { new ArrayList { 1 }, "ArrayList" }
    };

    public static TheoryData<object> EnumerablePlainValues => new()
    {
        new[] { 1, 2 },
        new List<int> { 1, 2 },
        new[] { "a", "b" },
        new Dictionary<string, int> { ["count"] = 1 },
        new int[,] { { 1, 2 } }
    };

    [Theory]
    [MemberData(nameof(StructuralValues))]
    public void WhenObjectPropertyHoldsStructuralValue_ThenCreatingUpdatesThrowsNotSupportedException(object value, string typeName)
    {
        // Arrange
        var (node, changes, subscription) = CreateNodeWithChangeRecording();
        using var _ = subscription;
        node.Payload = value;

        // Act & Assert
        var partialException = Assert.Throws<NotSupportedException>(() =>
            SubjectUpdate.CreatePartialUpdateFromChanges(node, changes.ToArray(), []));
        Assert.Throws<NotSupportedException>(() =>
            SubjectUpdate.CreateCompleteUpdate(node, []));

        Assert.Contains($"'{typeName}'", partialException.Message);
    }

    [Theory]
    [MemberData(nameof(EnumerablePlainValues))]
    public void WhenObjectPropertyHoldsEnumerableOfPlainValues_ThenUpdatesCarryValue(object value)
    {
        // Arrange
        var (node, changes, subscription) = CreateNodeWithChangeRecording();
        using var _ = subscription;

        // Act
        node.Payload = value;
        var partialUpdate = SubjectUpdate.CreatePartialUpdateFromChanges(node, changes.ToArray(), []);
        var completeUpdate = SubjectUpdate.CreateCompleteUpdate(node, []);

        // Assert
        foreach (var update in new[] { partialUpdate, completeUpdate })
        {
            var payloadUpdate = update.Subjects[update.Root][nameof(BroadReferenceNode.Payload)];
            Assert.Equal(SubjectPropertyUpdateKind.Value, payloadUpdate.Kind);
            Assert.Same(value, payloadUpdate.Value);
        }
    }

    [Fact]
    public void WhenStructuralObjectPropertyIsExcluded_ThenUpdatesOmitIt()
    {
        // Arrange
        var (node, changes, subscription) = CreateNodeWithChangeRecording();
        using var _ = subscription;
        var item = new BroadReferenceNode { Name = "Item" };
        var processor = new AttributeExclusionProcessor(
            node.TryGetRegisteredSubject()!.TryGetProperty(nameof(BroadReferenceNode.Payload))!);

        node.Payload = new List<BroadReferenceNode> { item };
        item.Name = "Changed";

        // Act
        var partialUpdate = SubjectUpdate.CreatePartialUpdateFromChanges(node, changes.ToArray(), [processor]);
        var completeUpdate = SubjectUpdate.CreateCompleteUpdate(node, [processor]);

        // Assert
        Assert.False(partialUpdate.Subjects.TryGetValue(partialUpdate.Root, out var partialRootProperties) &&
                     partialRootProperties.ContainsKey(nameof(BroadReferenceNode.Payload)));
        Assert.DoesNotContain(nameof(BroadReferenceNode.Payload), completeUpdate.Subjects[completeUpdate.Root].Keys);
    }

    [Fact]
    public void WhenObjectPropertyPassesThroughStructuralValueInOneBatch_ThenCreatingPartialUpdateThrowsNotSupportedException()
    {
        // Arrange
        var (node, changes, subscription) = CreateNodeWithChangeRecording();
        using var _ = subscription;
        node.Payload = new List<BroadReferenceNode> { new() { Name = "Item" } };
        node.Payload = 5;

        // Act & Assert
        Assert.Throws<NotSupportedException>(() =>
            SubjectUpdate.CreatePartialUpdateFromChanges(node, changes.ToArray(), []));
    }

    [Fact]
    public void WhenItemOfSubjectCollectionInObjectPropertyChanges_ThenCreatingPartialUpdateThrowsNotSupportedException()
    {
        // Arrange
        var (node, changes, subscription) = CreateNodeWithChangeRecording();
        using var _ = subscription;
        var item = new BroadReferenceNode { Name = "Item" };
        node.Payload = new List<BroadReferenceNode> { item };
        changes.Clear();

        item.Name = "Changed";

        // Act & Assert
        var exception = Assert.Throws<NotSupportedException>(() =>
            SubjectUpdate.CreatePartialUpdateFromChanges(node, changes.ToArray(), []));
        Assert.Contains("BroadReferenceNode.Payload", exception.Message);
    }

    [Fact]
    public void WhenItemOfSubjectDictionaryInObjectPropertyChanges_ThenCreatingPartialUpdateThrowsNotSupportedException()
    {
        // Arrange
        var (node, changes, subscription) = CreateNodeWithChangeRecording();
        using var _ = subscription;
        var item = new BroadReferenceNode { Name = "Item" };
        node.Payload = new Dictionary<string, BroadReferenceNode> { ["first"] = item };
        changes.Clear();

        item.Name = "Changed";

        // Act & Assert
        var exception = Assert.Throws<NotSupportedException>(() =>
            SubjectUpdate.CreatePartialUpdateFromChanges(node, changes.ToArray(), []));
        Assert.Contains("BroadReferenceNode.Payload", exception.Message);
    }

    [Theory]
    [MemberData(nameof(NonSubjectValues))]
    public void WhenNonSubjectValueUpdateIsApplied_ThenSecondGraphReceivesValue(object value)
    {
        // Arrange
        var (node, changes, subscription) = CreateNodeWithChangeRecording();
        using var _ = subscription;
        node.Payload = value;
        var partialUpdate = SubjectUpdate.CreatePartialUpdateFromChanges(node, changes.ToArray(), []);
        var completeUpdate = SubjectUpdate.CreateCompleteUpdate(node, []);

        var partialTarget = new BroadReferenceNode(CreateContext()) { Payload = new BroadReferenceNode { Name = "Previous" } };
        var completeTarget = new BroadReferenceNode(CreateContext()) { Payload = new BroadReferenceNode { Name = "Previous" } };

        // Act
        partialTarget.ApplySubjectUpdate(partialUpdate, DefaultSubjectFactory.Instance, ChangeOrigin.Local);
        completeTarget.ApplySubjectUpdate(completeUpdate, DefaultSubjectFactory.Instance, ChangeOrigin.Local);

        // Assert
        Assert.Equal(value, partialTarget.Payload);
        Assert.Equal(value, completeTarget.Payload);
    }

    [Theory]
    [MemberData(nameof(NonSubjectValues))]
    public void WhenNonSubjectValueUpdateIsAppliedAfterJsonSerialization_ThenObjectPropertyReceivesTheJsonValue(object value)
    {
        // Arrange
        var (node, changes, subscription) = CreateNodeWithChangeRecording();
        using var _ = subscription;
        node.Payload = value;
        var update = SubjectUpdate.CreatePartialUpdateFromChanges(node, changes.ToArray(), []);
        var deserializedUpdate = JsonSerializer.Deserialize<SubjectUpdate>(JsonSerializer.Serialize(update))!;

        var target = new BroadReferenceNode(CreateContext());

        // Act
        target.ApplySubjectUpdate(deserializedUpdate, DefaultSubjectFactory.Instance, ChangeOrigin.Local);

        // Assert
        var received = Assert.IsType<JsonElement>(target.Payload);
        Assert.Equal(JsonSerializer.Serialize(value), received.GetRawText());
    }

    private static IInterceptorSubjectContext CreateContext()
    {
        return InterceptorSubjectContext
            .Create()
            .WithPropertyChangeSubscriptions()
            .WithRegistry();
    }

    private static (BroadReferenceNode Node, List<SubjectPropertyChange> Changes, IDisposable Subscription) CreateNodeWithChangeRecording()
    {
        var context = CreateContext();
        var node = new BroadReferenceNode(context);

        var changes = new List<SubjectPropertyChange>();
        var subscription = context.GetPropertyChangeObservable(ImmediateScheduler.Instance).Subscribe(changes.Add);

        return (node, changes, subscription);
    }
}
