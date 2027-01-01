using System.Buffers;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Cameras.Abstractions.Video;
using ManagedCodecs.Thumbnails;

namespace Namotion.Devices.RtspCameras.H264;

/// <summary>Turns a key frame into a JPEG, one at a time in the whole application.</summary>
internal static class KeyFrameDecoder
{
    private const int MaximumSliceStart = 16; // More than the fields that are read here

    internal static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>The wait of the latest caller for the <see cref="Gate"/>.</summary>
    internal static Task LatestWait { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// Decodes the key frame to a JPEG that fits the requested size, with the proportions of the picture and never
    /// larger than it. Throws <see cref="ArgumentException"/> for another frame than a key frame and
    /// <see cref="CameraException"/> when the picture cannot be read. The cancellation ends the wait for another picture, but
    /// does not interrupt a decode that is running, so a caller that must not wait for it leaves on its own.
    /// </summary>
    public static async Task<byte[]> DecodeToJpegAsync(H264Format format, H264Frame keyFrame, ImageRequest request, CancellationToken cancellationToken)
    {
        if (!keyFrame.IsKeyFrame)
        {
            throw new ArgumentException("Only a key frame can be decoded on its own.", nameof(keyFrame));
        }

        var wait = Gate.WaitAsync(cancellationToken);
        LatestWait = wait;
        await wait.ConfigureAwait(false);
        try
        {
            return await Task.Run(() => Decode(format, keyFrame, request, cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Gate.Release();
        }
    }

    private static byte[] Decode(H264Format format, H264Frame keyFrame, ImageRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var video = new ArrayBufferWriter<byte>();
            video.Write(FragmentedMp4.CreateHeader([format.SequenceParameterSet, format.PictureParameterSet], format.Width, format.Height));
            FragmentedMp4.WriteFragment(video, 1, 0, 1, [.. keyFrame.Slices.Where(IsIntra)], isKeyFrame: true);

            var options = new ThumbnailOptions
            {
                At = TimeSpan.Zero,
                MaxWidth = request.MaximumWidth ?? format.Width,
                MaxHeight = request.MaximumHeight ?? format.Height,
                MaxPixels = H264Format.MaximumCodedPixels
            };

            using var stream = new MemoryStream(video.WrittenSpan.ToArray());
            return VideoThumbnail.Create(stream, options, cancellationToken).ToJpeg();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new CameraException("The picture of the camera cannot be read.", exception);
        }
    }

    /// <summary>
    /// Whether the slice needs no other picture. The headers of others can make the decoder fill lists without a limit, and a
    /// key frame has them only for the second field of interlaced video.
    /// </summary>
    private static bool IsIntra(ReadOnlyMemory<byte> slice)
    {
        if ((slice.Span[0] & 0x1F) != 5)
        {
            return false;
        }

        var reader = new BitReader(slice.Span[..Math.Min(slice.Length, MaximumSliceStart)]);
        reader.ReadUnsigned(); // First macroblock
        return reader.ReadUnsigned() % 5 == 2;
    }
}
