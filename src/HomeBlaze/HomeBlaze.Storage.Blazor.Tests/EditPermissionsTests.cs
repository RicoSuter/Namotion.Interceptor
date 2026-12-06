using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Components.Tests.Models;
using HomeBlaze.Services;
using HomeBlaze.Storage.Files;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Xunit;

namespace HomeBlaze.Storage.Blazor.Tests;

public class EditPermissionsTests
{
    /// <summary>Which of the configuration members of the subject the viewer may administer.</summary>
    public enum EditMembers { None, Some, All }

    /// <summary>The edit operation of the subject: none, or one the viewer may or may not administer.</summary>
    public enum EditOperation { None, Allowed, Denied }

    [Theory]
    [InlineData(false, EditMembers.All, EditOperation.None, true, false)]
    [InlineData(false, EditMembers.All, EditOperation.None, false, false)]
    [InlineData(false, EditMembers.All, EditOperation.Allowed, true, true)]
    [InlineData(false, EditMembers.All, EditOperation.Allowed, false, false)]
    [InlineData(false, EditMembers.All, EditOperation.Denied, true, false)]
    [InlineData(false, EditMembers.All, EditOperation.Denied, false, false)]
    [InlineData(true, EditMembers.None, EditOperation.None, false, false)]
    [InlineData(true, EditMembers.Some, EditOperation.None, false, false)]
    [InlineData(true, EditMembers.All, EditOperation.None, false, true)]
    [InlineData(true, EditMembers.All, EditOperation.None, true, true)]
    [InlineData(true, EditMembers.None, EditOperation.Allowed, true, false)]
    [InlineData(true, EditMembers.Some, EditOperation.Allowed, true, false)]
    [InlineData(true, EditMembers.All, EditOperation.Allowed, true, true)]
    public void WhenTheViewerChangesASubject_ThenTheyMayEditItThroughItsEditOperationWithoutConfigurationOrByAdministeringItsConfiguration(
        bool hasConfiguration, EditMembers administrableMembers, EditOperation editOperation, bool hasEditComponent, bool expected)
    {
        // Arrange
        var context = CreateContext();
        IInterceptorSubject subject = (hasConfiguration, editOperation) switch
        {
            (false, EditOperation.None) => new UnconfiguredEditedSubject(context),
            (false, _) => new OperationSavedSubject(context),
            (true, EditOperation.None) => new ConfiguredEditedSubject(context),
            (true, _) => new ConfiguredOperationSavedSubject(context)
        };

        var permissions = new TestUserPermissions();
        if (administrableMembers != EditMembers.All)
        {
            permissions.CannotAdminister.Add(GetMember(subject, nameof(ConfiguredEditedSubject.Label)));
        }

        if (administrableMembers == EditMembers.None && subject is ConfiguredEditedSubject)
        {
            permissions.CannotAdminister.Add(GetMember(subject, nameof(ConfiguredEditedSubject.Host)));
        }

        if (editOperation == EditOperation.Denied)
        {
            permissions.CannotAdminister.Add(GetMember(subject, "Save"));
        }

        // Act
        var canEdit = permissions.CanEdit(subject, hasEditComponent);

        // Assert
        if (editOperation == EditOperation.Allowed)
        {
            Assert.True(permissions.CanInvoke(GetMember(subject, "Save")));
        }

        Assert.Equal(expected, canEdit);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    public async Task WhenTheViewerMayEditOrAdministerTheContentOfAPage_ThenTheyMayOpenItsEditor(bool canEdit, bool canAdminister, bool expected)
    {
        // Arrange
        var graph = await PageTestGraph.CreateAsync("Some text.");
        var content = GetMember(graph.Page, nameof(MarkdownFile.Content));
        var permissions = new TestUserPermissions();
        if (!canEdit)
        {
            permissions.CannotEdit.Add(content);
        }

        if (!canAdminister)
        {
            permissions.CannotAdminister.Add(content);
        }

        // Act
        var canOpen = permissions.CanEdit(graph.Page, hasEditComponent: true);

        // Assert
        Assert.Equal(expected, canOpen);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task WhenTheViewerMayEditAPageButNotReadOrRunItsReadRawContent_ThenTheyMayNotOpenItsEditor(bool cannotRead, bool cannotInvoke)
    {
        // Arrange
        var graph = await PageTestGraph.CreateAsync("Some text.");
        var readRawContent = graph.Page.TryGetMethodMember(nameof(MarkdownFile.ReadRawContent))!;
        var permissions = new TestUserPermissions { CannotAdminister = [GetMember(graph.Page, nameof(MarkdownFile.Content))] };
        if (cannotRead)
        {
            permissions.CannotRead.Add(readRawContent);
        }

        if (cannotInvoke)
        {
            permissions.CannotInvoke.Add(readRawContent);
        }

        // Act
        var canOpen = permissions.CanEdit(graph.Page, hasEditComponent: true);

        // Assert
        Assert.False(canOpen);
    }

    private static RegisteredSubjectProperty GetMember(IInterceptorSubject subject, string name) =>
        subject.TryGetRegisteredSubject()!.TryGetProperty(name)!;

    private static IInterceptorSubjectContext CreateContext() => SubjectContextFactory.Create(new ServiceCollection());
}
