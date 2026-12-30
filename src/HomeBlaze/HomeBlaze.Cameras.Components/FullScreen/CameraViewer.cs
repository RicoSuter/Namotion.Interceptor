using HomeBlaze.Abstractions.Common;
using HomeBlaze.Cameras.Abstractions;
using MudBlazor;

namespace HomeBlaze.Cameras.Components.FullScreen;

/// <summary>
/// Shows an image source in the <see cref="CameraDialog"/>.
/// </summary>
internal sealed class CameraViewer(IDialogService dialogService) : ICameraViewer
{
    public async Task ShowAsync(IImageProvider source, string? title, CancellationToken cancellationToken)
    {
        var dialog = await CameraDialog.ShowAsync(dialogService, source, title);
        try
        {
            await dialog.Result.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            dialog.Close();
            throw;
        }
    }
}
