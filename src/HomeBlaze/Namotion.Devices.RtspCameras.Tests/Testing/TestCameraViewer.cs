using HomeBlaze.Abstractions.Common;
using HomeBlaze.Cameras.Abstractions;

namespace Namotion.Devices.RtspCameras.Tests.Testing;

/// <summary>Records what is shown, which stays open until the test closes it.</summary>
public sealed class TestCameraViewer : ICameraViewer
{
    private readonly TaskCompletionSource _closed = new();

    public List<IImageProvider> Sources { get; } = [];

    public List<string?> Titles { get; } = [];

    public Task ShowAsync(IImageProvider source, string? title, CancellationToken cancellationToken)
    {
        Sources.Add(source);
        Titles.Add(title);
        return _closed.Task;
    }

    public void Close() => _closed.SetResult();

    public void Fail(Exception exception) => _closed.SetException(exception);
}
