using Bunit;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Cameras.Abstractions;
using HomeBlaze.Cameras.Components.FullScreen;
using HomeBlaze.Cameras.Components.Images;
using HomeBlaze.Components.Abstractions.TimeZones;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using MudBlazor;
using MudBlazor.Services;
using Namotion.Devices.RtspCameras;
using Namotion.Interceptor.Testing;
using Xunit;

namespace HomeBlaze.Cameras.Components.Tests.FullScreen;

// Owns the bUnit context, because the services of MudBlazor can only be disposed asynchronously.
public class CameraViewerTests : IAsyncLifetime
{
    private readonly BunitContext _context = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 1, 1, 14, 32, 0, TimeSpan.Zero));

    public CameraViewerTests()
    {
        var timeZone = new TimeZoneDisplayService();
        timeZone.SetResolved(TimeZonePreference.Automatic, TimeZoneInfo.Utc);
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddMudServices();
        _context.Services.AddSingleton<TimeProvider>(_time);
        _context.Services.AddSingleton<ITimeZoneDisplay>(timeZone);
        _context.Services.AddCameraViewer();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _context.DisposeAsync();

    [Fact]
    public async Task WhenASourceIsShown_ThenItsWholePictureShowsWithItsTitleAndTime()
    {
        // Arrange
        var source = new TestImageProvider { Answer = _ => Task.FromResult<Image?>(TestImageProvider.CreateImage(_time.GetUtcNow())) };

        // Act
        var (provider, _) = await ShowAsync(source);
        await RefreshAsync(provider);

        // Assert
        var view = provider.FindComponent<CameraImageView>().Instance;
        Assert.Same(source, view.Source);
        Assert.Equal(ImageFit.Whole, view.Fit);
        Assert.Equal(TimeSpan.FromSeconds(15), view.Interval);
        Assert.Equal("Doorbell", provider.Find("[data-testid=camera-dialog-title]").TextContent);
        Assert.Equal("14:32", provider.Find("[data-testid=camera-dialog-time]").TextContent);
        Assert.Empty(provider.FindAll("[data-testid=camera-dialog-warning]"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task WhenNeitherTheCallerNorTheSourceGivesATitle_ThenTheNameOfTheTypeShows(string? title)
    {
        // Act
        var (provider, _) = await ShowAsync(new TestCamera { Title = title }, title);

        // Assert
        Assert.Equal("TestCamera", provider.Find("[data-testid=camera-dialog-title]").TextContent);
    }

    [Fact]
    public async Task WhenCallerGivesATitle_ThenItReplacesTheOneOfTheSource()
    {
        // Act
        var (provider, _) = await ShowAsync(new TestImageProvider(), "Front yard");

        // Assert
        Assert.Equal("Front yard", provider.Find("[data-testid=camera-dialog-title]").TextContent);
    }

    [Fact]
    public async Task WhenRequestFails_ThenTheErrorAndTheTimeOfThePictureShowAsText()
    {
        // Arrange
        var camera = new TestCamera
        {
            LatestImage = TestImageProvider.CreateImage(_time.GetUtcNow() - TimeSpan.FromHours(1)),
            Capture = () => throw new CameraException("The camera did not answer.")
        };

        // Act
        var (provider, _) = await ShowAsync(camera);
        await RefreshAsync(provider);

        // Assert
        Assert.Equal(
            "The camera did not answer. Time of the picture: 13:32",
            provider.Find("[data-testid=camera-dialog-warning]").TextContent.Trim());
        Assert.Empty(provider.FindAll("[data-testid=camera-dialog-time]"));
    }

    [Fact]
    public async Task WhenDialogIsClosed_ThenTheViewerCompletes()
    {
        // Arrange
        var (provider, shown) = await ShowAsync(new TestImageProvider());
        var wasCompleted = shown.IsCompleted;

        // Act
        await provider.Find("button[aria-label=Close]").ClickAsync(new MouseEventArgs());

        // Assert
        Assert.False(wasCompleted);
        await shown.WaitAsync(TestTimeouts.Default);
        await provider.WaitForAssertionAsync(() => Assert.Empty(provider.FindComponents<CameraDialog>()), TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenCallerCancels_ThenTheDialogCloses()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var (provider, shown) = await ShowAsync(new TestImageProvider(), cancellationToken: cancellation.Token);

        // Act
        await cancellation.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => shown.WaitAsync(TestTimeouts.Default));
        await provider.WaitForAssertionAsync(() => Assert.Empty(provider.FindComponents<CameraDialog>()), TestTimeouts.Default);
    }

    // Returns once the dialog shows.
    private async Task<(IRenderedComponent<MudDialogProvider> Provider, Task Shown)> ShowAsync(
        IImageProvider source, string? title = null, CancellationToken cancellationToken = default)
    {
        var provider = _context.Render<MudDialogProvider>();
        var viewer = _context.Services.GetRequiredService<ICameraViewer>();
        Task? shown = null;
        await provider.InvokeAsync(() => { shown = viewer.ShowAsync(source, title, cancellationToken); });
        await provider.WaitForAssertionAsync(() => provider.FindComponent<CameraDialog>(), TestTimeouts.Default);
        return (provider, shown!);
    }

    // As the script does: the second call says that the browser shows the picture of the first one.
    private static Task RefreshAsync(IRenderedComponent<MudDialogProvider> provider) => provider.InvokeAsync(async () =>
    {
        var view = provider.FindComponent<CameraImageView>().Instance;
        var update = await view.RefreshAsync(0);
        await view.RefreshAsync(update!.Id);
    });
}
