using System.Buffers.Binary;
using System.Text;
using Xunit;

namespace HomeBlaze.Cameras.Components.Tests.Streaming;

/// <summary>The message with one picture, read back.</summary>
internal sealed record VideoFragment(int SequenceNumber, long DecodeTime, int Duration, bool IsKeyFrame, IReadOnlyList<byte[]> Units)
{
    public static VideoFragment Parse(byte[] message)
    {
        // The boxes before the units have a fixed size.
        Assert.Equal(["moof", "mfhd", "traf", "tfhd", "tfdt", "trun", "mdat"], new[] { 4, 12, 28, 36, 52, 72, 104 }.Select(position => Encoding.ASCII.GetString(message, position, 4)));

        var units = new List<byte[]>();
        for (var position = 108; position < message.Length; position += 4 + units[^1].Length)
        {
            units.Add(message[(position + 4)..(position + 4 + Read(position))]);
        }

        return new VideoFragment(Read(20), BinaryPrimitives.ReadInt64BigEndian(message.AsSpan(60)), Read(88), Read(96) == 0x02000000, units);

        int Read(int position) => BinaryPrimitives.ReadInt32BigEndian(message.AsSpan(position));
    }
}
