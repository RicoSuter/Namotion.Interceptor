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
        var (node, changes) = CreateNodeWithChangeRecording();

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
    public void WhenObjectPropertyChangesToSubject_ThenPartialUpdateCarriesObjectReference()
    {
        // Arrange
        var (node, changes) = CreateNodeWithChangeRecording();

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
        var (node, changes) = CreateNodeWithChangeRecording();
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
        var (node, changes) = CreateNodeWithChangeRecording();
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
        var (node, changes) = CreateNodeWithChangeRecording();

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
    public void WhenInterfacePropertyHoldsNonSubjectImplementation_ThenUpdatesCarryValue()
    {
        // Arrange
        var (node, changes) = CreateNodeWithChangeRecording();

        // Act
        node.Formattable = 42.5m;
        var partialUpdate = SubjectUpdate.CreatePartialUpdateFromChanges(node, changes.ToArray(), []);
        var completeUpdate = SubjectUpdate.CreateCompleteUpdate(node, []);

        // Assert
        foreach (var update in new[] { partialUpdate, completeUpdate })
        {
            var formattableUpdate = update.Subjects[update.Root][nameof(BroadReferenceNode.Formattable)];
            Assert.Equal(SubjectPropertyUpdateKind.Value, formattableUpdate.Kind);
            Assert.Equal(42.5m, formattableUpdate.Value);
        }
    }

    [Fact]
    public void WhenObjectPropertyHoldsSubjectCollection_ThenCreatingUpdatesThrowsNotSupportedException()
    {
        // Arrange
        var (node, changes) = CreateNodeWithChangeRecording();
        node.Payload = new List<BroadReferenceNode> { new() { Name = "Item" } };

        // Act & Assert
        Assert.Throws<NotSupportedException>(() =>
            SubjectUpdate.CreatePartialUpdateFromChanges(node, changes.ToArray(), []));
        Assert.Throws<NotSupportedException>(() =>
            SubjectUpdate.CreateCompleteUpdate(node, []));
    }

    [Theory]
    [MemberData(nameof(NonSubjectValues))]
    public void WhenNonSubjectValueUpdateIsApplied_ThenSecondGraphReceivesValue(object value)
    {
        // Arrange
        var (node, changes) = CreateNodeWithChangeRecording();
        var target = new BroadReferenceNode(CreateContext()) { Payload = new BroadReferenceNode { Name = "Previous" } };

        node.Payload = value;
        node.Formattable = 7m;
        var partialUpdate = SubjectUpdate.CreatePartialUpdateFromChanges(node, changes.ToArray(), []);
        var completeUpdate = SubjectUpdate.CreateCompleteUpdate(node, []);

        // Act & Assert
        foreach (var update in new[] { partialUpdate, completeUpdate })
        {
            target.Payload = new BroadReferenceNode { Name = "Previous" };
            target.Formattable = null;

            target.ApplySubjectUpdate(update, DefaultSubjectFactory.Instance, ChangeOrigin.Local);

            Assert.Equal(value, target.Payload);
            Assert.Equal(7m, target.Formattable);
        }
    }

    [Theory]
    [MemberData(nameof(NonSubjectValues))]
    public void WhenNonSubjectValueUpdateIsAppliedAfterJsonSerialization_ThenObjectPropertyReceivesTheJsonValue(object value)
    {
        // Arrange
        var (node, changes) = CreateNodeWithChangeRecording();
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

    [Fact]
    public void WhenInterfaceValueUpdateIsAppliedAfterJsonSerialization_ThenApplyingThrowsAndSiblingsStillApply()
    {
        // Arrange
        var (node, changes) = CreateNodeWithChangeRecording();
        node.Formattable = 42.5m;
        node.Name = "Sibling";
        var update = SubjectUpdate.CreatePartialUpdateFromChanges(node, changes.ToArray(), []);
        var deserializedUpdate = JsonSerializer.Deserialize<SubjectUpdate>(JsonSerializer.Serialize(update))!;

        var target = new BroadReferenceNode(CreateContext());

        // Act & Assert
        Assert.Throws<JsonException>(() =>
            target.ApplySubjectUpdate(deserializedUpdate, DefaultSubjectFactory.Instance, ChangeOrigin.Local));
        Assert.Null(target.Formattable);
        Assert.Equal("Sibling", target.Name);
    }

    private static IInterceptorSubjectContext CreateContext()
    {
        return InterceptorSubjectContext
            .Create()
            .WithPropertyChangeSubscriptions()
            .WithRegistry();
    }

    private static (BroadReferenceNode Node, List<SubjectPropertyChange> Changes) CreateNodeWithChangeRecording()
    {
        var context = CreateContext();
        var node = new BroadReferenceNode(context);

        var changes = new List<SubjectPropertyChange>();
        context.GetPropertyChangeObservable(ImmediateScheduler.Instance).Subscribe(changes.Add);

        return (node, changes);
    }
}
