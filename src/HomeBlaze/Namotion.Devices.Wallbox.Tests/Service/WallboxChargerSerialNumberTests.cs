using Namotion.Devices.Wallbox.Model;
using Namotion.Devices.Wallbox.Tests.Testing;
using Namotion.Interceptor.Testing;
using Xunit;

namespace Namotion.Devices.Wallbox.Tests.Service;

/// <summary>
/// A change of the serial number: free before the first request, and refused after it, so that the number stays.
/// </summary>
public class WallboxChargerSerialNumberTests
{
    private const string NewSerialNumber = "670000";

    [Theory]
    [InlineData("pause")]
    [InlineData("current")]
    [InlineData("reboot")]
    public async Task WhenTheSerialNumberChangesBeforeTheFirstRequest_ThenTheChargerWorksWithTheNewNumber(string command)
    {
        // Arrange: the number is set after the constructor, as a configuration or a setup sets it. A refused command sends no request.
        var (charger, handler) = TestCharger.Create(() => Task.FromResult("""{"status_id":194}"""));
        var refusal = await Record.ExceptionAsync(() => TestCharger.SendAsync(charger, command, CancellationToken.None));

        // Act
        charger.SerialNumber = NewSerialNumber;
        await charger.PollAsync(CancellationToken.None);
        await TestCharger.SendAsync(charger, command, CancellationToken.None);

        // Assert: a command is sent only to a charger that has answered.
        Assert.Contains($"{TestCharger.SerialNumber} has not answered yet", Assert.IsType<InvalidOperationException>(refusal).Message);
        Assert.Equal(3, GetRequests(handler).Length);
        Assert.All(TestCharger.GetRequestsWithoutSignIn(handler), request => Assert.Contains($"/{NewSerialNumber}", request));
        Assert.Equal(NewSerialNumber, charger.SerialNumber);
    }

    [Fact]
    public async Task WhenTheSerialNumberChangesAfterTheFirstRequest_ThenTheWriteThrowsAndTheNumberTheValuesAndTheCommandsStay()
    {
        // Arrange
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(() => Task.FromResult("""{"status_id":194}"""));
        var before = (charger.LastUpdated, charger.IsConnected, charger.IsPluggedIn, charger.ChargerStatus);
        var changes = new List<string?>();
        charger.PropertyChanged += (_, change) => changes.Add(change.PropertyName);

        // Act
        var exception = Record.Exception(() => charger.SerialNumber = NewSerialNumber);
        var changesOfTheWrite = changes.ToArray();
        var afterTheWrite = (charger.LastUpdated, charger.IsConnected, charger.IsPluggedIn, charger.ChargerStatus);
        await charger.PauseChargingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(WallboxCharger.SerialNumberChangeMessage, Assert.IsType<InvalidOperationException>(exception).Message);
        Assert.Equal(TestCharger.SerialNumber, charger.SerialNumber);
        Assert.Empty(changesOfTheWrite);
        Assert.NotNull(before.LastUpdated);
        Assert.Equal(before, afterTheWrite);
        Assert.Equal(["POST", "GET"], GetRequests(handler));
        Assert.All(TestCharger.GetRequestsWithoutSignIn(handler), request => Assert.Contains($"/{TestCharger.SerialNumber}", request));
    }

    [Fact]
    public async Task WhenTheFirstRequestFails_ThenTheSerialNumberCannotChangeAnymore()
    {
        // Arrange
        var (charger, _) = TestCharger.Create(() => throw new HttpRequestException("The cloud is unreachable."));
        await Record.ExceptionAsync(() => charger.PollAsync(CancellationToken.None));

        // Act
        var exception = Record.Exception(() => charger.SerialNumber = NewSerialNumber);

        // Assert
        Assert.Equal(WallboxCharger.SerialNumberChangeMessage, Assert.IsType<InvalidOperationException>(exception).Message);
        Assert.Equal(TestCharger.SerialNumber, charger.SerialNumber);
    }

    [Fact]
    public async Task WhenTheSameSerialNumberIsSet_ThenTheValuesStayAndTheChargerTakesCommands()
    {
        // Arrange
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(() => Task.FromResult("""{"status_id":194}"""));
        var before = (charger.LastUpdated, charger.IsConnected, charger.IsPluggedIn, charger.ChargerStatus);
        var changes = new List<string?>();
        charger.PropertyChanged += (_, change) => changes.Add(change.PropertyName);

        // Act
        var exception = Record.Exception(() => charger.SerialNumber = TestCharger.SerialNumber);
        var changesOfTheNumber = changes.ToArray();
        await charger.PauseChargingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Null(exception);
        Assert.NotNull(before.LastUpdated);
        Assert.Equal((true, true, WallboxChargerStatus.Charging), (before.IsConnected, before.IsPluggedIn, before.ChargerStatus));
        Assert.Empty(changesOfTheNumber);
        Assert.Equal(["POST", "GET"], GetRequests(handler));
    }

    [Fact]
    public async Task WhenAWriteOfTheSerialNumberStoresAfterTheFirstRequest_ThenTheNumberOfTheRequestIsSetBackAndTheWriteThrows()
    {
        // Arrange: the first request runs after the changing hook of the write has passed and before the write stores the number.
        var (charger, handler) = TestCharger.Create(() => Task.FromResult("""{"status_id":194}"""));
        var serialNumbers = new List<string?>();
        using var subscription = TestCharger.ObserveChanges(charger, change =>
        {
            if (change.Property.Name == nameof(WallboxCharger.SerialNumber))
            {
                serialNumbers.Add(change.GetNewValue<string?>());
            }
        });
        var serialNumberWrite = PropertyWriteHook.Attach(charger, nameof(WallboxCharger.SerialNumber));
        serialNumberWrite.RunBeforeNextWrite(() => Task.Run(() => charger.PollAsync(CancellationToken.None))
            .WaitAsync(TestTimeouts.Default).GetAwaiter().GetResult());

        // Act
        var exception = Record.Exception(() => charger.SerialNumber = NewSerialNumber);
        await charger.PauseChargingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(WallboxCharger.SerialNumberChangeMessage, Assert.IsType<InvalidOperationException>(exception).Message);
        Assert.Equal(TestCharger.SerialNumber, charger.SerialNumber);
        Assert.Equal([NewSerialNumber, TestCharger.SerialNumber], serialNumbers);
        Assert.NotNull(charger.LastUpdated);
        Assert.Equal(["GET", "POST", "GET"], GetRequests(handler));
        Assert.All(TestCharger.GetRequestsWithoutSignIn(handler), request => Assert.Contains($"/{TestCharger.SerialNumber}", request));
    }

    [Fact]
    public async Task WhenAWriteOfTheSerialNumberThrowsAfterItStoredAfterTheFirstRequest_ThenTheNextPollShowsTheNumberOfTheRequestsAgain()
    {
        // Arrange: the first request runs after the changing hook of the write has passed, and the write throws after it has stored the
        // number, so that OnSerialNumberChanged does not run.
        var (charger, handler) = TestCharger.Create(() => Task.FromResult("""{"status_id":194}"""));
        var serialNumberWrite = PropertyWriteHook.Attach(charger, nameof(WallboxCharger.SerialNumber));
        serialNumberWrite.RunBeforeNextWrite(() => Task.Run(() => charger.PollAsync(CancellationToken.None))
            .WaitAsync(TestTimeouts.Default).GetAwaiter().GetResult());
        serialNumberWrite.RunAfterNextWrite(() => throw new InvalidOperationException("The write failed after the store."));
        var exception = Record.Exception(() => charger.SerialNumber = NewSerialNumber);
        var serialNumberAfterTheWrite = charger.SerialNumber;

        // Act
        await charger.PollAsync(CancellationToken.None);

        // Assert
        Assert.Equal("The write failed after the store.", Assert.IsType<InvalidOperationException>(exception).Message);
        Assert.Equal(NewSerialNumber, serialNumberAfterTheWrite);
        Assert.Equal(TestCharger.SerialNumber, charger.SerialNumber);
        Assert.Equal(["GET", "GET"], GetRequests(handler));
        Assert.All(TestCharger.GetRequestsWithoutSignIn(handler), request => Assert.Contains($"/{TestCharger.SerialNumber}", request));
    }

    // Without the sign in, only the methods of the requests.
    private static string[] GetRequests(StubHandler handler) =>
        [.. TestCharger.GetRequestsWithoutSignIn(handler).Select(request => request.Split(' ')[0])];
}
