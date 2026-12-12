using System.Reactive.Concurrency;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Authorization.Tests.Subjects;
using HomeBlaze.Services;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Xunit;

namespace HomeBlaze.Authorization.Tests;

public sealed class RoleOperationsTests : IDisposable
{
    private const string ChangedMessage =
        "The role was changed, renamed or deleted, or its file was reloaded, since it was opened. Open it again and repeat the change.";

    private const string DetachedAuthorizationMessage = "The Authorization subject is not part of the graph. It may have been deleted.";

    private const string InvalidNameMessage =
        "The role name is not valid. Use lowercase letters a-z, digits, '.', '-' or '_', starting with a letter or digit, at most 64 characters.";

    private readonly IInterceptorSubjectContext _context = TestContext.Create();
    private readonly ServiceProvider _serializerServices = new ServiceCollection().BuildServiceProvider();
    private readonly RootManager _rootManager;
    private readonly AuthorizationService _service;
    private readonly RecordingConfigurationWriter _writer;
    private readonly Authorization _authorization;

    public RoleOperationsTests()
    {
        var typeProvider = new TypeProvider();
        _rootManager = new RootManager(
            new SubjectTypeRegistry(typeProvider),
            new ConfigurableSubjectSerializer(typeProvider, _serializerServices),
            _context,
            new SubjectPathResolver(_context, () => null),
            new HomeBlaze.Services.Messaging.EventBus());
        _service = new AuthorizationService(_context, () => _writer);
        _authorization = new Authorization
        {
            Roles = new Dictionary<string, Role>(StringComparer.Ordinal)
            {
                ["kitchen"] = new Role(),
                ["garden"] = new Role()
            }
        };
        _writer = new RecordingConfigurationWriter(_context)
        {
            Children = new Dictionary<string, IInterceptorSubject>
            {
                ["Authorization"] = _authorization,
                ["Device"] = new TagTestSubject()
            }
        };
    }

    public void Dispose()
    {
        _service.Dispose();
        _rootManager.Dispose();
        _serializerServices.Dispose();
    }

    [Fact]
    public async Task WhenARoleIsAdded_ThenANewDictionaryHoldsTheExistingRolesAndANewEmptyOneAndTheConfigurationIsWrittenOnce()
    {
        // Arrange
        var previousRoles = _authorization.Roles;
        var kitchen = _authorization.Roles["kitchen"];

        // Act
        await _authorization.AddRoleAsync(" pantry ", _rootManager);

        // Assert
        Assert.NotSame(previousRoles, _authorization.Roles);
        Assert.Equal(["kitchen", "garden", "pantry"], _authorization.Roles.Keys);
        Assert.Same(kitchen, _authorization.Roles["kitchen"]);
        Assert.Empty(_authorization.Roles["pantry"].Allow);
        var write = Assert.Single(_writer.Writes);
        Assert.Same(_authorization, write.Subject);
        Assert.Equal(["kitchen", "garden", "pantry"], write.RoleNames);
    }

    [Theory]
    [InlineData("garden", "A role with this name exists already.")]
    [InlineData("reader", "The name 'reader' is reserved for a built-in role.")]
    [InlineData("  ", "Enter a name.")]
    [InlineData("kitchen/lights", InvalidNameMessage)]
    [InlineData("Garden", InvalidNameMessage)]
    [InlineData("System", InvalidNameMessage)]
    public async Task WhenTheNameIsInvalid_ThenAddingThrowsItsErrorAndChangesAndWritesNothing(string name, string error)
    {
        // Arrange
        var previousRoles = _authorization.Roles;

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _authorization.AddRoleAsync(name, _rootManager));
        Assert.Equal(error, exception.Message);
        Assert.Same(previousRoles, _authorization.Roles);
        Assert.Empty(_writer.Writes);
    }

    [Fact]
    public async Task WhenTheWriterWritesNothing_ThenAddingThrowsAndTheRoleStaysAdded()
    {
        // Arrange
        _writer.IsWriting = false;

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _authorization.AddRoleAsync("pantry", _rootManager));
        Assert.Equal("The role 'pantry' was added, but the configuration was not saved and will be lost on restart.", exception.Message);
        Assert.True(_authorization.Roles.ContainsKey("pantry"));
    }

    [Fact]
    public async Task WhenTheWriteFails_ThenAddingThrowsWithItsErrorAndTheRoleStaysAdded()
    {
        // Arrange
        var writeException = new IOException("The disk is full.");
        _writer.WriteException = writeException;

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _authorization.AddRoleAsync("pantry", _rootManager));
        Assert.Equal(
            "The role 'pantry' was added, but the configuration could not be saved (The disk is full.) and will be lost on restart.",
            exception.Message);
        Assert.Same(writeException, exception.InnerException);
        Assert.True(_authorization.Roles.ContainsKey("pantry"));
    }

    [Fact]
    public async Task WhenTheAuthorizationIsNotInTheGraph_ThenAddingThrowsAndChangesAndWritesNothing()
    {
        // Arrange
        var previousRoles = _authorization.Roles;
        _writer.Children = new Dictionary<string, IInterceptorSubject> { ["Device"] = _writer.Children["Device"] };

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _authorization.AddRoleAsync("pantry", _rootManager));
        Assert.Equal(DetachedAuthorizationMessage, exception.Message);
        Assert.Same(previousRoles, _authorization.Roles);
        Assert.Empty(_writer.Writes);
    }

    [Fact]
    public async Task WhenARoleIsAddedEditedRenamedAndDeleted_ThenEachChangeIsOneAssignmentOfTheRoles()
    {
        // Arrange
        var assignments = new List<string[]>();
        using var subscription = _context
            .GetPropertyChangeObservable(ImmediateScheduler.Instance)
            .Subscribe(change =>
            {
                if (change.Property.Name == nameof(Authorization.Roles))
                {
                    assignments.Add([.. _authorization.Roles.Keys]);
                }
            });

        // Act
        await _authorization.AddRoleAsync("pantry", _rootManager);
        var edited = _authorization.EditRole(_authorization.Roles["pantry"], [BuiltInRoles.ReaderName], [], [], _service);
        await edited.RenameAsync("cellar", _service, _rootManager);
        await _authorization.Roles["cellar"].DeleteAsync(_rootManager);

        // Assert
        Assert.Equal(
            [["kitchen", "garden", "pantry"], ["kitchen", "garden", "pantry"], ["kitchen", "garden", "cellar"], ["kitchen", "garden"]],
            assignments);
    }

    [Fact]
    public async Task WhenARoleIsRenamed_ThenANewRoleWithItsRulesIsHeldUnderTheNewNameAndTheConfigurationIsWrittenOnce()
    {
        // Arrange
        var kitchen = _authorization.Roles["kitchen"];
        var rule = new PermissionRule { Paths = ["Device/**"], Actions = [PermissionAction.Read] };
        kitchen.Includes = [BuiltInRoles.ReaderName];
        kitchen.Allow = [rule];
        kitchen.Deny = [rule];
        var garden = _authorization.Roles["garden"];

        // Act
        await kitchen.RenameAsync("pantry", _service, _rootManager);

        // Assert
        var pantry = _authorization.Roles["pantry"];
        Assert.Equal(["pantry", "garden"], _authorization.Roles.Keys);
        Assert.NotSame(kitchen, pantry);
        Assert.Same(garden, _authorization.Roles["garden"]);
        Assert.Equal([BuiltInRoles.ReaderName], pantry.Includes);
        Assert.Equal([rule], pantry.Allow);
        Assert.Equal([rule], pantry.Deny);
        Assert.Equal("pantry", pantry.Title);
        Assert.Null(kitchen.Title);
        Assert.Equal(["pantry", "garden"], Assert.Single(_writer.Writes).RoleNames);
    }

    [Theory]
    [InlineData("garden", "A role with this name exists already.")]
    [InlineData("reader", "The name 'reader' is reserved for a built-in role.")]
    [InlineData("  ", "Enter a name.")]
    [InlineData("kitchen/lights", InvalidNameMessage)]
    [InlineData("Kitchen", InvalidNameMessage)]
    public async Task WhenTheNewNameIsInvalid_ThenRenamingThrowsItsErrorAndChangesAndWritesNothing(string name, string error)
    {
        // Arrange
        var previousRoles = _authorization.Roles;

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _authorization.Roles["kitchen"].RenameAsync(name, _service, _rootManager));
        Assert.Equal(error, exception.Message);
        Assert.Same(previousRoles, _authorization.Roles);
        Assert.Empty(_writer.Writes);
    }

    [Fact]
    public async Task WhenTheNameIsUnchanged_ThenRenamingAssignsAndWritesNothing()
    {
        // Arrange
        var previousRoles = _authorization.Roles;

        // Act
        await _authorization.Roles["kitchen"].RenameAsync(" kitchen ", _service, _rootManager);

        // Assert
        Assert.Same(previousRoles, _authorization.Roles);
        Assert.Empty(_writer.Writes);
    }

    [Fact]
    public async Task WhenTheWriterWritesNothing_ThenRenamingThrowsAndTheRoleStaysRenamed()
    {
        // Arrange
        var kitchen = _authorization.Roles["kitchen"];
        _writer.IsWriting = false;

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => kitchen.RenameAsync("pantry", _service, _rootManager));
        Assert.Equal("The role was renamed to 'pantry', but the configuration was not saved and will be lost on restart.", exception.Message);
        Assert.Equal(["pantry", "garden"], _authorization.Roles.Keys);
    }

    [Fact]
    public async Task WhenTheWriteFails_ThenRenamingThrowsWithItsErrorAndTheRoleStaysRenamed()
    {
        // Arrange
        var kitchen = _authorization.Roles["kitchen"];
        var writeException = new IOException("The disk is full.");
        _writer.WriteException = writeException;

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => kitchen.RenameAsync("pantry", _service, _rootManager));
        Assert.Equal(
            "The role was renamed to 'pantry', but the configuration could not be saved (The disk is full.) and will be lost on restart.",
            exception.Message);
        Assert.Same(writeException, exception.InnerException);
        Assert.Equal(["pantry", "garden"], _authorization.Roles.Keys);
    }

    [Fact]
    public async Task WhenTheRoleWasDeleted_ThenRenamingAndDeletingItThrowAndChangeNothing()
    {
        // Arrange
        var kitchen = _authorization.Roles["kitchen"];
        _authorization.Roles = new Dictionary<string, Role>(StringComparer.Ordinal) { ["garden"] = _authorization.Roles["garden"] };

        // Act & Assert
        var renameException = await Assert.ThrowsAsync<InvalidOperationException>(() => kitchen.RenameAsync("pantry", _service, _rootManager));
        var deleteException = await Assert.ThrowsAsync<InvalidOperationException>(() => kitchen.DeleteAsync(_rootManager));
        Assert.Equal(ChangedMessage, renameException.Message);
        Assert.Equal(ChangedMessage, deleteException.Message);
        Assert.Equal(["garden"], _authorization.Roles.Keys);
        Assert.Empty(_writer.Writes);
    }

    [Fact]
    public void WhenARoleIsEdited_ThenOnlyItIsReplacedAndItsPolicyHasTheWholeEdit()
    {
        // Arrange
        var kitchen = _authorization.Roles["kitchen"];
        var garden = _authorization.Roles["garden"];
        var previousRoles = _authorization.Roles;
        var read = new PermissionRule { Paths = [$"**/{nameof(TagTestSubject.Plain)}"], Actions = [PermissionAction.Read] };
        var write = new PermissionRule { Actions = [PermissionAction.Write] };

        // Act
        var edited = _authorization.EditRole(kitchen, [BuiltInRoles.OperatorName], [read], [write], _service);

        // Assert
        Assert.NotSame(previousRoles, _authorization.Roles);
        Assert.Equal(["kitchen", "garden"], _authorization.Roles.Keys);
        Assert.NotSame(kitchen, edited);
        Assert.Same(edited, _authorization.Roles["kitchen"]);
        Assert.Same(garden, _authorization.Roles["garden"]);
        Assert.Equal([BuiltInRoles.OperatorName], edited.Includes);
        Assert.Equal([read], edited.Allow);
        Assert.Equal([write], edited.Deny);
        Assert.Empty(kitchen.Allow);
        var policy = _service.GetPolicy(["kitchen"]).Policy;
        Assert.True(policy.CanRead(PlainMember()));
        Assert.False(policy.CanWrite(PlainMember()));
        Assert.Empty(_writer.Writes);
    }

    [Theory]
    [InlineData("edited")]
    [InlineData("renamed")]
    [InlineData("deleted")]
    [InlineData("reloaded")]
    public async Task WhenTheRoleChangedSinceItWasOpened_ThenEveryChangeThroughItIsRefusedAndTheOtherChangeIsKept(string change)
    {
        // Arrange
        var opened = _authorization.Roles["kitchen"];
        switch (change)
        {
            case "edited":
                _authorization.EditRole(opened, [BuiltInRoles.ReaderName], [], [], _service);
                break;
            case "renamed":
                await opened.RenameAsync("pantry", _service, _rootManager);
                break;
            case "deleted":
                await opened.DeleteAsync(_rootManager);
                break;
            default:
                _authorization.Roles = new Dictionary<string, Role> { ["kitchen"] = new(), ["garden"] = new() };
                break;
        }

        var rolesAfterChange = _authorization.Roles;
        var writeCount = _writer.Writes.Count;

        // Act & Assert
        var edit = Assert.Throws<InvalidOperationException>(() => _authorization.EditRole(opened, [], [], [], _service));
        var rename = await Assert.ThrowsAsync<InvalidOperationException>(() => opened.RenameAsync("cellar", _service, _rootManager));
        var delete = await Assert.ThrowsAsync<InvalidOperationException>(() => opened.DeleteAsync(_rootManager));
        Assert.Equal([ChangedMessage, ChangedMessage, ChangedMessage], new[] { edit, rename, delete }.Select(exception => exception.Message));
        Assert.Same(rolesAfterChange, _authorization.Roles);
        Assert.Equal(writeCount, _writer.Writes.Count);
    }

    [Fact]
    public async Task WhenAnotherRoleChangedSinceTheRoleWasOpened_ThenTheRoleCanStillBeChanged()
    {
        // Arrange
        var kitchen = _authorization.Roles["kitchen"];
        _authorization.EditRole(_authorization.Roles["garden"], [BuiltInRoles.ReaderName], [], [], _service);
        await _authorization.AddRoleAsync("pantry", _rootManager);

        // Act
        _authorization.EditRole(kitchen, [BuiltInRoles.OperatorName], [], [], _service);

        // Assert
        Assert.Equal(["kitchen", "garden", "pantry"], _authorization.Roles.Keys);
        Assert.Equal([BuiltInRoles.OperatorName], _authorization.Roles["kitchen"].Includes);
        Assert.Equal([BuiltInRoles.ReaderName], _authorization.Roles["garden"].Includes);
    }

    [Fact]
    public void WhenAnotherAuthorizationHoldsTheRole_ThenEditingItThroughThisOneIsRefusedAndChangesNothing()
    {
        // Arrange
        var kitchen = _authorization.Roles["kitchen"];
        var otherRoles = new Dictionary<string, Role>(StringComparer.Ordinal) { ["kitchen"] = kitchen };
        var other = new Authorization { Roles = otherRoles };
        _writer.Children = new Dictionary<string, IInterceptorSubject>(_writer.Children) { ["Authorization"] = other };

        // Act & Assert
        var exception = Assert.Throws<InvalidOperationException>(
            () => _authorization.EditRole(kitchen, [BuiltInRoles.ReaderName], [], [], _service));
        Assert.Equal(ChangedMessage, exception.Message);
        Assert.Same(otherRoles, other.Roles);
        Assert.Empty(kitchen.Includes);
    }

    [Fact]
    public async Task WhenTheSameRoleIsEditedConcurrently_ThenExactlyOneEditIsKeptAndTheOthersAreRefused()
    {
        // Arrange
        const int editors = 8;
        for (var round = 0; round < 20; round++)
        {
            var opened = _authorization.Roles["kitchen"];
            var start = new TaskCompletionSource();
            var edits = Enumerable.Range(0, editors).Select(index =>
                DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
                {
                    start.Task.Wait();
                    return TryEdit(opened, index);
                })).ToList();

            // Act
            start.SetResult();
            var results = await Task.WhenAll(edits);

            // Assert
            var kept = Assert.Single(results, result => result.Edited is not null);
            Assert.Same(kept.Edited, _authorization.Roles["kitchen"]);
            Assert.Equal([$"**/Member{kept.Index}"], _authorization.Roles["kitchen"].Allow[0].Paths.AsEnumerable());
            Assert.All(results.Where(result => result.Edited is null), result => Assert.Equal(ChangedMessage, result.Error));
        }
    }

    [Fact]
    public async Task WhenDifferentRolesAreChangedConcurrently_ThenNoChangeIsLost()
    {
        // Arrange
        const int count = 8;
        for (var index = 0; index < count; index++)
        {
            await _authorization.AddRoleAsync($"edited-{index}", _rootManager);
        }

        var start = new TaskCompletionSource();
        var edits = Enumerable.Range(0, count).Select(index =>
            DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
            {
                start.Task.Wait();
                return TryEdit(_authorization.Roles[$"edited-{index}"], index);
            })).ToList();
        var adds = Enumerable.Range(0, count).Select(index =>
            DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
            {
                start.Task.Wait();
                return _authorization.AddRoleAsync($"added-{index}", _rootManager);
            })).ToList();

        // Act
        start.SetResult();
        await Task.WhenAll(adds);
        var results = await Task.WhenAll(edits);

        // Assert
        Assert.All(results, result => Assert.Null(result.Error));
        Assert.Equal(2 + (2 * count), _authorization.Roles.Count);
        for (var index = 0; index < count; index++)
        {
            Assert.Equal([$"**/Member{index}"], _authorization.Roles[$"edited-{index}"].Allow[0].Paths.AsEnumerable());
            Assert.Contains($"added-{index}", _authorization.Roles.Keys);
        }
    }

    [Fact]
    public void WhenAnEditCompletesAnIncludeCycle_ThenItIsRefusedWithTheErrorAndChangesNothing()
    {
        // Arrange
        _authorization.EditRole(_authorization.Roles["garden"], ["kitchen"], [], [], _service);
        var previousRoles = _authorization.Roles;

        // Act & Assert
        var exception = Assert.Throws<InvalidOperationException>(
            () => _authorization.EditRole(_authorization.Roles["kitchen"], ["garden"], [], [], _service));
        Assert.Contains("includes itself", exception.Message);
        Assert.Same(previousRoles, _authorization.Roles);
    }

    [Fact]
    public async Task WhenARenameCompletesAnIncludeCycle_ThenItIsRefusedWithTheErrorAndChangesNothing()
    {
        // Arrange: garden names a role that does not exist, so it is broken; kitchen includes garden.
        _authorization.Roles["garden"].Includes = ["pantry"];
        _authorization.Roles["kitchen"].Includes = ["garden"];
        var previousRoles = _authorization.Roles;

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _authorization.Roles["kitchen"].RenameAsync("pantry", _service, _rootManager));
        Assert.Contains("includes itself", exception.Message);
        Assert.Same(previousRoles, _authorization.Roles);
        Assert.Empty(_writer.Writes);
    }

    [Theory]
    [InlineData("missing", null, "missing")]
    [InlineData(null, "/Devices", "starts with the path separator")]
    public void WhenAnEditDoesNotCompile_ThenItIsRefusedWithTheErrorAndChangesNothing(string? include, string? path, string expectedError)
    {
        // Arrange
        var previousRoles = _authorization.Roles;
        IReadOnlyList<PermissionRule> allow = path is null ? [] : [new PermissionRule { Paths = [path], Actions = [PermissionAction.Read] }];

        // Act & Assert
        var exception = Assert.Throws<InvalidOperationException>(
            () => _authorization.EditRole(_authorization.Roles["kitchen"], include is null ? [] : [include], allow, [], _service));
        Assert.Contains(expectedError, exception.Message);
        Assert.Same(previousRoles, _authorization.Roles);
    }

    [Fact]
    public void WhenAnEditDeniesAnUnknownTag_ThenItIsRefusedWithTheErrorAndChangesNothing()
    {
        // Arrange
        var previousRoles = _authorization.Roles;
        var deny = new PermissionRule { Tags = ["operations"], Actions = [AuthorizationActions.Execute] };

        // Act & Assert
        var exception = Assert.Throws<InvalidOperationException>(
            () => _authorization.EditRole(_authorization.Roles["kitchen"], [BuiltInRoles.OperatorName], [], [deny], _service));
        Assert.Contains("Tag 'operations' of role 'kitchen' is unknown", exception.Message);
        Assert.Same(previousRoles, _authorization.Roles);
    }

    [Fact]
    public async Task WhenAnotherRoleIsBroken_ThenUnrelatedRolesCanStillBeChanged()
    {
        // Arrange: a role that does not compile and one whose name cannot be used, as written by hand.
        _authorization.Roles = new Dictionary<string, Role>
        {
            ["kitchen"] = new(),
            ["garden"] = new() { Includes = ["missing", "garden"], Allow = [new PermissionRule { Paths = ["/Devices"] }] },
            ["Not Valid\u200B"] = new()
        };

        // Act
        var kitchen = _authorization.EditRole(_authorization.Roles["kitchen"], [BuiltInRoles.ReaderName], [], [], _service);
        await kitchen.RenameAsync("pantry", _service, _rootManager);
        await _authorization.AddRoleAsync("cellar", _rootManager);
        await _authorization.Roles["garden"].DeleteAsync(_rootManager);

        // Assert
        Assert.Equal(["pantry", "Not Valid\u200B", "cellar"], _authorization.Roles.Keys);
        Assert.Equal([BuiltInRoles.ReaderName], _authorization.Roles["pantry"].Includes);
    }

    [Fact]
    public async Task WhenTheRoleIsHeldByNoAuthorization_ThenRenamingThrows()
    {
        // Arrange
        var role = new Role(_context);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => role.RenameAsync("pantry", _service, _rootManager));
        Assert.Equal(ChangedMessage, exception.Message);
    }

    [Fact]
    public async Task WhenARoleIsDeleted_ThenItIsLeftOutOfANewDictionaryAndTheConfigurationIsWrittenOnce()
    {
        // Arrange
        var previousRoles = _authorization.Roles;

        // Act
        await _authorization.Roles["garden"].DeleteAsync(_rootManager);

        // Assert
        Assert.NotSame(previousRoles, _authorization.Roles);
        Assert.Equal(["kitchen"], _authorization.Roles.Keys);
        Assert.Equal(["kitchen"], Assert.Single(_writer.Writes).RoleNames);
    }

    [Fact]
    public async Task WhenTheWriterWritesNothing_ThenDeletingThrowsAndTheRoleStaysDeleted()
    {
        // Arrange
        _writer.IsWriting = false;

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _authorization.Roles["garden"].DeleteAsync(_rootManager));
        Assert.Equal("The role 'garden' was deleted, but the configuration was not saved and will be lost on restart.", exception.Message);
        Assert.Equal(["kitchen"], _authorization.Roles.Keys);
    }

    [Fact]
    public async Task WhenTheWriteFails_ThenDeletingThrowsWithItsErrorAndTheRoleStaysDeleted()
    {
        // Arrange
        var writeException = new IOException("The disk is full.");
        _writer.WriteException = writeException;

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _authorization.Roles["garden"].DeleteAsync(_rootManager));
        Assert.Equal(
            "The role 'garden' was deleted, but the configuration could not be saved (The disk is full.) and will be lost on restart.",
            exception.Message);
        Assert.Same(writeException, exception.InnerException);
        Assert.Equal(["kitchen"], _authorization.Roles.Keys);
    }

    [Fact]
    public async Task WhenARoleThatAgentsNameIsDeleted_ThenTheirPolicyReportsItAsUnknown()
    {
        // Act
        await _authorization.Roles["garden"].DeleteAsync(_rootManager);

        // Assert
        var result = _service.GetPolicy(["garden"]);
        Assert.Same(AuthorizationPolicy.DenyAll, result.Policy);
        Assert.Contains("'garden'", result.Error);
    }

    [Fact]
    public void WhenTheOperationsAreRegistered_ThenTheyAreNamedWithoutAsyncAndRenameAndDeleteRequireConfirmation()
    {
        // Arrange
        var authorization = _authorization.TryGetRegisteredSubject()!;
        var kitchen = _authorization.Roles["kitchen"].TryGetRegisteredSubject()!;

        // Act
        var addRole = authorization.TryGetProperty("AddRole")?.TryGetMethodMetadata();
        var rename = kitchen.TryGetProperty("Rename")?.TryGetMethodMetadata();
        var delete = kitchen.TryGetProperty("Delete")?.TryGetMethodMetadata();

        // Assert
        Assert.False(addRole!.RequiresConfirmation);
        Assert.True(rename!.RequiresConfirmation);
        Assert.True(delete!.RequiresConfirmation);
        Assert.Equal("Add Role", addRole.Title);
        Assert.Equal("Add", addRole.Icon);
        Assert.Equal("Rename", rename.Title);
        Assert.Equal("DriveFileRenameOutline", rename.Icon);
        Assert.Equal("Delete", delete.Title);
        Assert.Equal("Delete", delete.Icon);
    }

    [Fact]
    public void WhenTheDeleteOperationOfARoleIsLookedUp_ThenItIsTheRolesDeleteOperation()
    {
        // Arrange
        var kitchen = _authorization.Roles["kitchen"].TryGetRegisteredSubject()!;

        // Act
        var deleteOperation = kitchen.GetDeleteOperation(browsableOnly: true);

        // Assert
        Assert.NotNull(deleteOperation);
        Assert.Equal("Delete", deleteOperation.PropertyName);
        Assert.Equal(OperationPurpose.Delete, deleteOperation.Purpose);
        Assert.True(deleteOperation.RequiresConfirmation);
        Assert.DoesNotContain(kitchen.GetAllMethods(browsableOnly: true, excludeMethodsWithPurpose: true), method => method.PropertyName == "Delete");
    }

    private (int Index, Role? Edited, string? Error) TryEdit(Role role, int index)
    {
        try
        {
            var rule = new PermissionRule { Paths = [$"**/Member{index}"], Actions = [PermissionAction.Read] };
            return (index, _authorization.EditRole(role, [], [rule], [], _service), null);
        }
        catch (InvalidOperationException exception)
        {
            return (index, null, exception.Message);
        }
    }

    private RegisteredSubjectProperty PlainMember() =>
        _writer.Children["Device"].TryGetRegisteredSubject()!.TryGetProperty(nameof(TagTestSubject.Plain))!;
}
