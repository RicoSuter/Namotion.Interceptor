using System.Globalization;
using Namotion.Interceptor.Testing;
using Namotion.ZWave.Tests.Testing;
using Namotion.ZWave.Transport;
using Namotion.ZWave.Transport.Unix;

namespace Namotion.ZWave.Tests.Transport;

/// <summary>
/// Tests against a pseudo-terminal, which does not exist on Windows, so every test returns early there.
/// </summary>
public class SerialTransportTests
{
    // Contains the bytes that a terminal in its default mode would translate, echo or act on.
    private static readonly byte[] Frame = [0x01, 0x03, 0x0A, 0x0D, 0x11, 0x13, 0x7F, 0xFF];

    [Fact]
    public async Task WhenThePortHasNoModemControlLines_ThenItOpens()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        // Arrange
        // A pseudo-terminal, as socat creates for a network bridge, rejects DTR and RTS.
        using var terminal = new PseudoTerminal();
        var transport = new SerialTransport(terminal.DeviceName);

        // Act
        var exception = await Record.ExceptionAsync(async () =>
        {
            await using var stream = await transport.OpenAsync(CancellationToken.None);
        });

        // Assert
        Assert.Null(exception);
    }

    [Fact]
    public async Task WhenTheControllerSendsBytes_ThenTheyAreReadUnchanged()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        // Arrange
        using var terminal = new PseudoTerminal();
        await using var stream = await new SerialTransport(terminal.DeviceName).OpenAsync(CancellationToken.None);
        var received = new byte[Frame.Length];

        // Act
        var read = ReadAsync(stream, received);
        await terminal.ControllerSide.WriteAsync(Frame);
        await read.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(Frame, received);
    }

    [Fact]
    public async Task WhenBytesAreWritten_ThenTheControllerReceivesThemUnchanged()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        // Arrange
        using var terminal = new PseudoTerminal();
        await using var stream = await new SerialTransport(terminal.DeviceName).OpenAsync(CancellationToken.None);
        var received = new byte[Frame.Length];

        // Act
        await stream.WriteAsync(Frame);
        await stream.FlushAsync();
        await Task.Run(() => terminal.ControllerSide.ReadExactly(received)).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(Frame, received);
    }

    [Fact]
    public async Task WhenMoreIsWrittenThanThePortTakesAtOnce_ThenTheWriteContinuesOnceThereIsRoom()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        // Arrange
        using var terminal = new PseudoTerminal();
        await using var stream = await new SerialTransport(terminal.DeviceName).OpenAsync(CancellationToken.None);
        var sent = Enumerable.Range(0, 100_000).Select(index => (byte)index).ToArray();
        var received = new byte[sent.Length];

        // Act
        var write = stream.WriteAsync(sent).AsTask();
        var wasWaiting = !write.IsCompleted;
        await Task.Run(() => terminal.ControllerSide.ReadExactly(received)).WaitAsync(TestTimeouts.Default);
        await write.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(wasWaiting);
        Assert.Equal(sent, received);
    }

    [Fact]
    public async Task WhenAReadIsCanceled_ThenTheNextReadReceivesTheBytes()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        // Arrange
        using var terminal = new PseudoTerminal();
        await using var stream = await new SerialTransport(terminal.DeviceName).OpenAsync(CancellationToken.None);
        using var cancellation = new CancellationTokenSource();
        var received = new byte[Frame.Length];
        var canceledRead = ReadAsync(stream, received, cancellation.Token);

        // Act
        await cancellation.CancelAsync();
        var exception = await Record.ExceptionAsync(() => canceledRead.WaitAsync(TestTimeouts.Default));
        await terminal.ControllerSide.WriteAsync(Frame);
        await ReadAsync(stream, received).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(exception);
        Assert.Equal(Frame, received);
    }

    [Fact]
    public async Task WhenTheStreamIsDisposedDuringARead_ThenTheReadEndsAndThePortOpensAgain()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        // Arrange
        using var terminal = new PseudoTerminal();
        var transport = new SerialTransport(terminal.DeviceName);
        var stream = await transport.OpenAsync(CancellationToken.None);
        var read = ReadAsync(stream, new byte[1]);

        // Act
        await Task.Run(async () => await stream.DisposeAsync()).WaitAsync(TestTimeouts.Default);
        var exception = await Record.ExceptionAsync(() => read.WaitAsync(TestTimeouts.Default));
        await using var reopened = await transport.OpenAsync(CancellationToken.None);

        // Assert
        Assert.IsType<ObjectDisposedException>(exception);
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await stream.WriteAsync(Frame));
    }

    [Fact]
    public async Task WhenTheStickIsUnplugged_ThenReadsAndWritesFailAndTheStreamCloses()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        // Arrange
        using var terminal = new PseudoTerminal();
        var stream = await new SerialTransport(terminal.DeviceName).OpenAsync(CancellationToken.None);
        var read = ReadAsync(stream, new byte[1]);

        // Act
        terminal.Unplug();
        var readException = await Record.ExceptionAsync(() => read.WaitAsync(TestTimeouts.Default));
        var writeException = await Record.ExceptionAsync(() => stream.WriteAsync(Frame).AsTask().WaitAsync(TestTimeouts.Default));
        await Task.Run(async () => await stream.DisposeAsync()).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.IsType<IOException>(readException);
        Assert.IsType<IOException>(writeException);
    }

    [Fact]
    public async Task WhenThePortIsInUse_ThenOpeningItAgainFails()
    {
        // macOS lets a pseudo-terminal in use be opened again, and Linux lets a privileged process do so.
        if (!OperatingSystem.IsLinux() || Environment.IsPrivilegedProcess)
        {
            return;
        }

        // Arrange
        using var terminal = new PseudoTerminal();
        var transport = new SerialTransport(terminal.DeviceName);
        await using var stream = await transport.OpenAsync(CancellationToken.None);

        // Act
        var exception = await Record.ExceptionAsync(async () => await transport.OpenAsync(CancellationToken.None));

        // Assert
        Assert.True(exception is IOException or UnauthorizedAccessException, exception?.ToString());
    }

    [Fact]
    public async Task WhenNothingArrives_ThenTheReceivingThreadSleeps()
    {
        // The number of wake-ups of a thread comes from /proc.
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        // Arrange
        using var terminal = new PseudoTerminal();
        await using var stream = await new SerialTransport(terminal.DeviceName).OpenAsync(CancellationToken.None);

        // A received byte proves that the thread runs, as its start counts wake-ups as well.
        await terminal.ControllerSide.WriteAsync(new byte[1]);
        await ReadAsync(stream, new byte[1]).WaitAsync(TestTimeouts.Default);
        var read = ReadAsync(stream, new byte[1]);
        var before = ReadWakeUps();

        // Act
        await Task.Delay(300);
        var wakeUps = ReadWakeUps() - before;

        // Assert
        Assert.False(read.IsCompleted);
        Assert.NotNull(wakeUps);
        Assert.InRange(wakeUps.Value, 0, 5);
    }

    private static Task ReadAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken = default) =>
        stream.ReadExactlyAsync(buffer, cancellationToken).AsTask();

    /// <summary>Sums how often the receiving threads of this process went to sleep, or returns null while there is none.</summary>
    private static long? ReadWakeUps()
    {
        long? wakeUps = null;
        foreach (var thread in Directory.GetDirectories("/proc/self/task"))
        {
            try
            {
                if (File.ReadAllText($"{thread}/comm").Trim() == UnixSerialStream.ThreadName)
                {
                    var line = File.ReadLines($"{thread}/status").Single(line => line.StartsWith("voluntary_ctxt_switches:", StringComparison.Ordinal));
                    wakeUps = (wakeUps ?? 0) + long.Parse(line.Split(':')[1], CultureInfo.InvariantCulture);
                }
            }
            catch (IOException)
            {
                // The thread ended meanwhile.
            }
        }

        return wakeUps;
    }
}
