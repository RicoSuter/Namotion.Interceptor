namespace Namotion.Devices.RtspCameras.H264;

/// <summary>An open connection that delivers the pictures of one H.264 video.</summary>
internal interface IH264Source : IAsyncDisposable
{
    /// <summary>The format of the pictures, known at the latest when <see cref="ReadFramesAsync"/> returns the first one.</summary>
    H264Format? Format { get; }

    /// <summary>
    /// Returns the pictures from the first key frame on, for a single reader. Ends only with a <see cref="CameraException"/>,
    /// also after the disposal, or with the cancellation.
    /// </summary>
    IAsyncEnumerable<H264Frame> ReadFramesAsync(CancellationToken cancellationToken);
}
