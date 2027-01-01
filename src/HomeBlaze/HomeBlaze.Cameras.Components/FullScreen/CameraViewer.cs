using HomeBlaze.Abstractions.Common;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Cameras.Abstractions;
using MudBlazor;

namespace HomeBlaze.Cameras.Components.FullScreen;

/// <summary>
/// Shows an image source in the <see cref="CameraDialog"/>, when the person may see it.
/// </summary>
internal sealed class CameraViewer(IDialogService dialogService, IUserPermissions permissions) : ICameraViewer
{
    public async Task ShowAsync(IImageProvider source, string? title, CancellationToken cancellationToken)
    {
        if (!permissions.CanView(source))
        {
            throw new InvalidOperationException(CameraAccess.DeniedMessage);
        }

        var dialog = await CameraDialog.ShowAsync(dialogService, source, string.IsNullOrEmpty(title) ? permissions.GetSourceTitle(source) : title);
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
