namespace Namotion.Devices.RtspCameras.Tests.Testing;

/// <summary>
/// The pictures of a fixture, a made-up bouncing ball in an H.264 byte stream (640x360, 15 pictures per second,
/// a key frame every 15 pictures, five slices per picture), and their packing into RTP payloads (RFC 6184).
/// </summary>
public static class H264Fixture
{
    public const uint TimestampStep = 90000 / 15;

    private const int MaximumPayloadSize = 1400;
    private const int MaximumFragmentSize = 100;

    /// <summary>Reads the pictures of a fixture, each as its units without start codes.</summary>
    public static IReadOnlyList<byte[][]> LoadPictures(string name)
    {
        ReadOnlySpan<byte> stream = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
        ReadOnlySpan<byte> startCode = [0, 0, 1];
        var pictures = new List<byte[][]>();
        var units = new List<byte[]>();

        var position = stream.IndexOf(startCode);
        while (position >= 0)
        {
            var rest = stream[(position + startCode.Length)..];
            var next = rest.IndexOf(startCode);
            var unit = next < 0 ? rest : rest[..next].TrimEnd((byte)0);

            // An access unit delimiter starts every picture of the fixtures.
            if ((unit[0] & 0x1F) == 9 && units.Count > 0)
            {
                pictures.Add([.. units]);
                units.Clear();
            }

            units.Add(unit.ToArray());
            position = next < 0 ? -1 : position + startCode.Length + next;
        }

        pictures.Add([.. units]);
        return pictures;
    }

    /// <summary>STAP-A payloads with as many units as fit.</summary>
    public static IEnumerable<byte[]> PackAggregated(IEnumerable<byte[]> units)
    {
        var payload = new List<byte> { 24 };
        foreach (var unit in units)
        {
            if (payload.Count > 1 && payload.Count + 2 + unit.Length > MaximumPayloadSize)
            {
                yield return payload.ToArray();
                payload = [24];
            }

            payload.Add((byte)(unit.Length >> 8));
            payload.Add((byte)unit.Length);
            payload.AddRange(unit);
        }

        yield return payload.ToArray();
    }

    /// <summary>FU-A payloads, at least two per unit. A unit that is too short to be split stays a single payload.</summary>
    public static IEnumerable<byte[]> PackFragmented(IEnumerable<byte[]> units)
    {
        foreach (var unit in units)
        {
            if (unit.Length < 3)
            {
                yield return unit;
                continue;
            }

            var fragmentSize = Math.Min(MaximumFragmentSize, unit.Length / 2);
            for (var position = 1; position < unit.Length; position += fragmentSize)
            {
                var size = Math.Min(fragmentSize, unit.Length - position);
                var start = position == 1 ? 0x80 : 0;
                var end = position + size == unit.Length ? 0x40 : 0;
                yield return [(byte)((unit[0] & 0xE0) | 28), (byte)(start | end | (unit[0] & 0x1F)), .. unit.AsSpan(position, size)];
            }
        }
    }
}
