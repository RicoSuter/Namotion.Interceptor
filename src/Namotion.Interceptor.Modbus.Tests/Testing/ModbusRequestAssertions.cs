using Namotion.Interceptor.Testing;

namespace Namotion.Interceptor.Modbus.Tests.Testing;

internal static class ModbusRequestAssertions
{
    /// <summary>
    /// The time a check that something does not happen waits.
    /// </summary>
    public static readonly TimeSpan ShortBound = TimeSpan.FromMilliseconds(300);

    /// <summary>
    /// Asserts that the request count of the server stays at <paramref name="count"/> for a short time and, when given,
    /// that <paramref name="pendingRead"/> has not completed.
    /// </summary>
    public static async Task AssertRequestCountStaysAsync(ModbusTestServer server, int count, Task? pendingRead = null)
    {
        var exception = await Record.ExceptionAsync(() =>
            AsyncTestHelpers.WaitUntilAsync(() => server.Requests.Count != count, ShortBound));
        Assert.IsType<TimeoutException>(exception);
        if (pendingRead is not null)
        {
            Assert.False(pendingRead.IsCompleted);
        }
    }
}
