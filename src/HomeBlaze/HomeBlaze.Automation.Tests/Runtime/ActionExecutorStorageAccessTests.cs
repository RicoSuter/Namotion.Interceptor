using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Automation.Expressions;
using HomeBlaze.Automation.Runtime;
using HomeBlaze.Automation.Tests.Testing;
using HomeBlaze.Services;
using HomeBlaze.Storage;
using HomeBlaze.Storage.Files;
using HomeBlaze.Storage.Internal;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.Automation.Tests.Runtime;

/// <summary>
/// The write operations of a storage that ask their caller's permissions get those of the automation, which refuse a write
/// its roles do not allow, as they refuse a person. Set Metadata is checked through those permissions directly, since an
/// automation cannot bind a JSON object to its values.
/// </summary>
public sealed class ActionExecutorStorageAccessTests : IAsyncLifetime
{
    // Reads everything and executes operations, but writes nothing, metadata included.
    private const string Caller = "caller";

    // All operator allows, but not reading the text of a page, which Replace Content checks itself.
    private const string ContentHidden = "content-hidden";

    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("homeblaze-automation-");
    private FluentStorageContainer _storage = null!;
    private SubjectPathResolver _resolver = null!;
    private AuthorizationService _authorization = null!;

    public async Task InitializeAsync()
    {
        await File.WriteAllTextAsync(Path.Combine(_directory.FullName, "Notes.md"), "# Notes\n");

        var typeProvider = new TypeProvider();
        typeProvider.AddAssembly(typeof(FluentStorageContainer).Assembly);
        var services = new ServiceCollection();
        var context = SubjectContextFactory.Create(services);
        services.AddSingleton(typeProvider);
        services.AddSingleton(new SubjectTypeRegistry(typeProvider));
        services.AddSingleton(context);
        services.AddSingleton<SubjectFactory>();
        services.AddSingleton<ConfigurableSubjectSerializer>();
        services.AddSingleton(_ => _resolver);
        services.AddSingleton<MarkdownContentParser>();
        var provider = services.BuildServiceProvider();

        _storage = new FluentStorageContainer(provider.GetRequiredService<SubjectTypeRegistry>(), provider.GetRequiredService<ConfigurableSubjectSerializer>(), provider)
        {
            StorageType = "disk",
            ConnectionString = _directory.FullName,
            EnableFileWatching = false
        };
        ((IInterceptorSubject)_storage).Context.AddFallbackContext(context);
        var authorization = new global::HomeBlaze.Authorization.Authorization();
        authorization.ReplaceRoles(
        [
            new AuthorizationRole
            {
                Name = Caller,
                Includes = [BuiltInRoles.ReaderName],
                Allow = [new PermissionRule { Tags = [MemberTags.Operation], Actions = [AuthorizationActions.Execute] }]
            },
            new AuthorizationRole
            {
                Name = ContentHidden,
                Includes = [BuiltInRoles.OperatorName],
                Deny = [new PermissionRule { Types = [typeof(MarkdownFile).FullName!], Paths = ["**/" + nameof(MarkdownFile.Content)], Actions = [PermissionAction.Read] }]
            }
        ]);
        var root = new TestRoot(context)
        {
            Children = new Dictionary<string, IInterceptorSubject> { ["Storage"] = _storage, ["Authorization"] = authorization }
        };
        _resolver = new SubjectPathResolver(context, () => root);
        _authorization = new AuthorizationService(context, () => root);
        await _storage.ConnectAsync(CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        _authorization.Dispose();
        _storage.Dispose();
        await AsyncTestHelpers.WaitUntilAsync(() => TryDelete(_directory));
    }

    private Task<ActionResult> InvokeAsync(string path, Dictionary<string, string> arguments, string role)
    {
        var rule = new AutomationRule();
        var executor = new ActionExecutor(_resolver, _authorization, serviceProvider: null, TimeProvider.System);
        var scope = new ActionScope(_storage, rule, new AutomationEvaluation(_resolver, rule, DateTimeOffset.UtcNow, TimeZoneInfo.Utc, FixedPermissions.Unrestricted), AllowsEvent: false, Roles: [role]);
        return executor.InvokeOperationAsync(new InvokeOperationAction { OperationPath = path, Arguments = arguments }, scope, CancellationToken.None);
    }

    [Fact]
    public async Task WhenTheRolesOfAnAutomationDoNotAllowReadingThePage_ThenReplaceContentIsRefusedAndThePageStays()
    {
        // Arrange
        var arguments = new Dictionary<string, string> { ["content"] = "# Replaced" };

        // Act
        var refused = await InvokeAsync("/Storage/Notes.md/ReplaceContent", arguments, ContentHidden);
        var contentAfterRefusal = Assert.IsType<MarkdownFile>(_storage.Children["Notes.md"]).Content;
        var allowed = await InvokeAsync("/Storage/Notes.md/ReplaceContent", arguments, BuiltInRoles.OperatorName);

        // Assert
        Assert.False(refused.IsSuccess);
        Assert.Contains("This page is not editable", refused.Message, StringComparison.Ordinal);
        Assert.Equal("# Notes\n", contentAfterRefusal);
        Assert.True(allowed.IsSuccess, allowed.Message);
        Assert.Equal("# Replaced", Assert.IsType<MarkdownFile>(_storage.Children["Notes.md"]).Content);
    }

    [Fact]
    public void WhenTheRolesOfAnAutomationDoNotAllowWritingMetadata_ThenItsPermissionsRefuseTheWrite()
    {
        // Arrange
        var notes = _storage.Children["Notes.md"].TryGetRegisteredSubject()!;

        // Act
        var callerCanWrite = AutomationTargets.GetPermissions(_authorization, [Caller]).CanWriteMetadata(notes, "Name");
        var operatorCanWrite = AutomationTargets.GetPermissions(_authorization, [BuiltInRoles.OperatorName]).CanWriteMetadata(notes, "Name");

        // Assert
        Assert.False(callerCanWrite);
        Assert.True(operatorCanWrite);
    }

    private static bool TryDelete(DirectoryInfo directory)
    {
        try
        {
            directory.Delete(recursive: true);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }
}
