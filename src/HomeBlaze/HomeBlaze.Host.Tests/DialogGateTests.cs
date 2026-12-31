using Bunit;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Messaging;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Abstractions;
using HomeBlaze.Components.Abstractions.Access;
using HomeBlaze.Components.Dialogs;
using HomeBlaze.Components.Metadata;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Host.Components.Clients;
using HomeBlaze.Services;
using HomeBlaze.Services.Clients;
using HomeBlaze.Services.Components;
using HomeBlaze.Services.Metadata;
using HomeBlaze.Storage.Abstractions.Metadata;
using HomeBlaze.Storage.Components.Tests;
using HomeBlaze.Storage.Metadata;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.Host.Tests;

/// <summary>A circuit whose operation naming its browser requires administration, as that of the application does.</summary>
[InterceptorSubject]
public partial class RenamedCircuit
{
    public string? Name { get; private set; }

    [Operation(RequiresAdministration = true)]
    public Task RenameAsync(string name, CancellationToken cancellationToken)
    {
        Name = name;
        return Task.CompletedTask;
    }
}

/// <summary>
/// The metadata dialog saves only when the viewer may write the metadata member, and the dialog that names a browser runs
/// the operation naming the browser of its circuit only when the viewer may run it, also when Save was clicked.
/// </summary>
public sealed class DialogGateTests : WidgetAccessTestBase
{
    private readonly ClientCircuitService _clientCircuits = new(TimeProvider.System, NullLogger<ClientCircuitService>.Instance);
    private PageTestGraph _graph = null!;
    private IRenderedComponent<MudDialogProvider> _provider = null!;

    public DialogGateTests()
    {
        Services.AddSingleton(_clientCircuits);
        Services.AddSingleton(new SubjectComponentRegistry(new TypeProvider()));
        Services.AddScoped<ISubjectEditService, SubjectEditService>();
        Services.AddSingleton<IMetadataNotesFormat, MetadataNotesFormat>();
    }

    public override async Task InitializeAsync()
    {
        _graph = await PageTestGraph.CreateAsync("Some text.");
        Services.AddSingleton(_graph.Services.GetRequiredService<RootManager>());
        _provider = Render<MudDialogProvider>();
    }

    private IEnumerable<string?> SnackbarMessages => Services.GetRequiredService<ISnackbar>().ShownSnackbars.Select(snackbar => snackbar.Message);

    [Fact]
    public async Task WhenTheViewerMayNotWriteTheMetadata_ThenTheMetadataDialogCannotSave()
    {
        // Arrange
        Permissions.CannotWriteMetadata.Add((_graph.Page, null));

        // Act
        await ShowMetadataDialogAsync();

        // Assert
        Assert.True(_provider.Find("[data-testid='metadata-save']").HasAttribute("disabled"));
    }

    [Fact]
    public async Task WhenTheViewerMayNoLongerWriteTheMetadataWhenSaveIsClicked_ThenNoMetadataIsWritten()
    {
        // Arrange
        await ShowMetadataDialogAsync();
        await _provider.Find("input[data-testid='metadata-navigation-title']").ChangeAsync(new ChangeEventArgs { Value = "Start" });

        // Act
        Permissions.CannotWriteMetadata.Add((_graph.Page, null));
        await _provider.Find("[data-testid='metadata-save']").ClickAsync(new MouseEventArgs());

        // Assert
        Assert.Null(_graph.Page.GetMetadata());
        Assert.Contains("Your roles do not allow changing this.", SnackbarMessages);
        Assert.NotEmpty(_provider.FindAll("[data-testid='metadata-edit-dialog']"));
    }

    [Fact]
    public async Task WhenTheViewerMayWriteTheMetadata_ThenTheMetadataDialogCanSave()
    {
        // Act
        await ShowMetadataDialogAsync();

        // Assert
        Assert.False(_provider.Find("[data-testid='metadata-save']").HasAttribute("disabled"));
    }

    [Fact]
    public async Task WhenTheViewerMayNotRunTheRenameOperation_ThenTheNameDialogCannotSave()
    {
        // Arrange
        var (circuit, member, _) = CreateCircuit();
        Permissions.CannotInvoke.Add(member);

        // Act
        await ShowNameDialogAsync(circuit);
        await _provider.Find("input[data-testid='client-name-input']").InputAsync(new ChangeEventArgs { Value = "Kitchen" });

        // Assert
        Assert.True(_provider.Find("[data-testid='client-name-save']").HasAttribute("disabled"));
    }

    [Fact]
    public async Task WhenTheViewerMayNoLongerRunTheRenameOperationWhenSaveIsClicked_ThenTheBrowserIsNotNamed()
    {
        // Arrange
        var (circuit, member, renamed) = CreateCircuit();
        await ShowNameDialogAsync(circuit);
        await _provider.Find("input[data-testid='client-name-input']").InputAsync(new ChangeEventArgs { Value = "Kitchen" });

        // Act: the click waits for the refusal to be closed.
        Permissions.CannotAdminister.Add(member);
        var save = _provider.Find("[data-testid='client-name-save']").ClickAsync(new MouseEventArgs());
        await _provider.WaitForAssertionAsync(
            () => Assert.Contains(AccessDeniedTexts.Invoke, _provider.Markup, StringComparison.Ordinal), TestTimeouts.Default);
        var title = _provider.FindAll(".mud-dialog-title")[^1].TextContent.Trim();
        await _provider.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync(new MouseEventArgs());
        await save;

        // Assert
        Assert.Equal(AccessDeniedTexts.Title, title);
        Assert.Null(renamed.Name);
        Assert.NotEmpty(_provider.FindAll("[data-testid='client-name-dialog']"));
    }

    [Fact]
    public async Task WhenTheViewerMayRunTheRenameOperation_ThenTheNameDialogNamesTheBrowser()
    {
        // Arrange
        var (circuit, _, renamed) = CreateCircuit();
        await ShowNameDialogAsync(circuit);
        await _provider.Find("input[data-testid='client-name-input']").InputAsync(new ChangeEventArgs { Value = "Kitchen" });

        // Act
        await _provider.Find("[data-testid='client-name-save']").ClickAsync(new MouseEventArgs());

        // Assert
        await _provider.WaitForAssertionAsync(() => Assert.Equal("Kitchen", renamed.Name));
        await _provider.WaitForAssertionAsync(() => Assert.Empty(_provider.FindAll("[data-testid='client-name-dialog']")));
    }

    private Task ShowMetadataDialogAsync() =>
        _provider.InvokeAsync(() => MetadataEditDialog.ShowAsync(Services.GetRequiredService<IDialogService>(), _graph.Page, "Metadata"));

    private Task ShowNameDialogAsync(ClientCircuit circuit) =>
        _provider.InvokeAsync(() => ClientNameDialog.ShowAsync(Services.GetRequiredService<IDialogService>(), circuit));

    private (ClientCircuit Circuit, RegisteredSubjectProperty Member, RenamedCircuit Renamed) CreateCircuit()
    {
        var renamed = new RenamedCircuit(_graph.Services.GetRequiredService<IInterceptorSubjectContext>());
        var member = renamed.TryGetMethodMember(nameof(RenamedCircuit.RenameAsync))!;
        var circuit = _clientCircuits.Connect(null, ClientRequestDetails.None, new NoCallbacks());
        _clientCircuits.SetRenameMemberResolver(resolved => ReferenceEquals(resolved, circuit) ? member : null);
        return (circuit, member, renamed);
    }

    private sealed class NoCallbacks : IClientCircuitCallbacks
    {
        public Task ShowNotificationAsync(Notification notification, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StoreClientTokenAsync(string token) => Task.CompletedTask;
    }
}
