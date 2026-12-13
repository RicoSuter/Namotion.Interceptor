using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Components.Tests.Models;
using HomeBlaze.Services;
using HomeBlaze.Storage.Files;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Storage.Blazor.Tests;

public class EditPermissionsTests
{
    /// <summary>Whether the subject has configuration members, and which of its two the viewer may administer.</summary>
    public enum Configuration { Absent, NoneAdministrable, SomeAdministrable, AllAdministrable }

    /// <summary>The edit operation of the subject: none, or one the viewer may or may not administer.</summary>
    public enum EditOperation { None, Allowed, Denied }

    [Theory]
    [InlineData(Configuration.Absent, EditOperation.None, true, false)]
    [InlineData(Configuration.Absent, EditOperation.None, false, false)]
    [InlineData(Configuration.Absent, EditOperation.Allowed, true, true)]
    [InlineData(Configuration.Absent, EditOperation.Allowed, false, false)]
    [InlineData(Configuration.Absent, EditOperation.Denied, true, false)]
    [InlineData(Configuration.NoneAdministrable, EditOperation.None, false, false)]
    [InlineData(Configuration.SomeAdministrable, EditOperation.None, false, false)]
    [InlineData(Configuration.AllAdministrable, EditOperation.None, false, true)]
    [InlineData(Configuration.AllAdministrable, EditOperation.None, true, true)]
    [InlineData(Configuration.NoneAdministrable, EditOperation.Allowed, true, false)]
    [InlineData(Configuration.SomeAdministrable, EditOperation.Allowed, true, false)]
    [InlineData(Configuration.AllAdministrable, EditOperation.Allowed, true, true)]
    public void WhenTheViewerMayRunTheEditOperationOfASubjectWithoutConfigurationOrAdministerItsConfiguration_ThenTheyMayEditIt(
        Configuration configuration, EditOperation editOperation, bool hasEditComponent, bool expected)
    {
        // Arrange
        var context = CreateContext();
        IInterceptorSubject subject = (configuration, editOperation) switch
        {
            (Configuration.Absent, EditOperation.None) => new UnconfiguredEditedSubject(context),
            (Configuration.Absent, _) => new OperationSavedSubject(context),
            (_, EditOperation.None) => new ConfiguredEditedSubject(context),
            _ => new ConfiguredOperationSavedSubject(context)
        };

        var permissions = new TestUserPermissions();
        if (configuration is Configuration.NoneAdministrable or Configuration.SomeAdministrable)
        {
            permissions.CannotAdminister.Add(GetMember(subject, nameof(ConfiguredEditedSubject.Label)));
        }

        if (configuration == Configuration.NoneAdministrable && subject is ConfiguredEditedSubject)
        {
            permissions.CannotAdminister.Add(GetMember(subject, nameof(ConfiguredEditedSubject.Host)));
        }

        if (editOperation == EditOperation.Denied)
        {
            permissions.CannotAdminister.Add(GetMember(subject, "Save"));
        }

        // Act
        var canEdit = permissions.CanOpenEditor(subject, hasEditComponent);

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
    public async Task WhenTheViewerMayRunReplaceContentOrAdministerTheFolderOfAPage_ThenTheyMayOpenItsEditor(bool canInvoke, bool canAdminister, bool expected)
    {
        // Arrange
        var graph = await PageTestGraph.CreateAsync("Some text.");
        var permissions = new TestUserPermissions();
        if (!canInvoke)
        {
            permissions.CannotInvoke.Add(graph.Page.TryGetMethodMember(nameof(MarkdownFile.ReplaceContentAsync))!);
        }

        if (!canAdminister)
        {
            permissions.CannotAdminister.Add(GetHoldingMember(graph));
        }

        // Act
        var canOpen = permissions.CanOpenEditor(graph.Page, hasEditComponent: true);

        // Assert
        Assert.Equal(expected, canOpen);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task WhenTheViewerMayRunReplaceContentButNotReadOrRunItsReadRawContent_ThenTheyMayNotOpenItsEditor(bool cannotRead, bool cannotInvoke)
    {
        // Arrange
        var graph = await PageTestGraph.CreateAsync("Some text.");
        var readRawContent = graph.Page.TryGetMethodMember(nameof(MarkdownFile.ReadRawContent))!;
        var permissions = new TestUserPermissions { CannotAdminister = [GetHoldingMember(graph)] };
        if (cannotRead)
        {
            permissions.CannotRead.Add(readRawContent);
        }

        if (cannotInvoke)
        {
            permissions.CannotInvoke.Add(readRawContent);
        }

        // Act
        var canOpen = permissions.CanOpenEditor(graph.Page, hasEditComponent: true);

        // Assert
        Assert.False(canOpen);
    }

    [Fact]
    public async Task WhenTheViewerMayNotRunReplaceContent_ThenTheyMayNotEditItsText()
    {
        // Arrange
        var graph = await PageTestGraph.CreateAsync("Some text.");
        var permissions = new TestUserPermissions
        {
            CannotAdminister = [GetHoldingMember(graph)],
            CannotInvoke = [graph.Page.TryGetMethodMember(nameof(MarkdownFile.ReplaceContentAsync))!]
        };

        // Act
        var canEditText = permissions.CanEditPageText(graph.Page);
        var canOpen = permissions.CanOpenEditor(graph.Page, hasEditComponent: true);

        // Assert
        Assert.False(canEditText);
        Assert.False(canOpen);
    }

    [Fact]
    public async Task WhenTheViewerMayNotReadTheContentOfAPage_ThenTheyMayNotEditItsText()
    {
        // Arrange
        var graph = await PageTestGraph.CreateAsync("Some text.");
        var permissions = new TestUserPermissions
        {
            CannotAdminister = [GetHoldingMember(graph)],
            CannotRead = [GetMember(graph.Page, nameof(MarkdownFile.Content))]
        };

        // Act
        var canEditText = permissions.CanEditPageText(graph.Page);

        // Assert
        Assert.True(permissions.CanInvoke(graph.Page.TryGetMethodMember(nameof(MarkdownFile.ReplaceContentAsync))!));
        Assert.False(canEditText);
    }

    [Fact]
    public async Task WhenTheViewerMayAdministerTheContentMemberButNotTheFolderThatHoldsThePage_ThenTheyMayNotChangeTheFile()
    {
        // Arrange
        var graph = await PageTestGraph.CreateAsync("Some text.");
        var permissions = new TestUserPermissions { CannotAdminister = [GetHoldingMember(graph)] };

        // Act
        var canChange = permissions.CanAdministerFileContent(graph.Page);

        // Assert
        Assert.True(permissions.CanAdminister(GetMember(graph.Page, nameof(MarkdownFile.Content))));
        Assert.False(canChange);
    }

    private static RegisteredSubjectProperty GetHoldingMember(PageTestGraph graph) =>
        GetMember(graph.Storage, nameof(FluentStorageContainer.Children));

    private static RegisteredSubjectProperty GetMember(IInterceptorSubject subject, string name) =>
        subject.TryGetRegisteredSubject()!.TryGetProperty(name)!;

    private static IInterceptorSubjectContext CreateContext() => SubjectContextFactory.Create(new ServiceCollection());
}
