using System.Globalization;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Configuration.Notifications;
using HomeBlaze.Energy.Control;
using HomeBlaze.Energy.Control.Notifications;
using HomeBlaze.Energy.Tests.Testing.Control;
using HomeBlaze.Energy.Tests.Testing.Graph;
using Xunit.Abstractions;

namespace HomeBlaze.Energy.Tests.Control.Notifications;

/// <summary>The messages of days on which everything goes wrong.</summary>
public class RandomNotificationTests(ITestOutputHelper output)
{
    // More of them with the environment variable, for example after a change of the messages.
    private static readonly int DayCount =
        int.TryParse(Environment.GetEnvironmentVariable("ENERGY_NOTIFICATION_DAYS"), CultureInfo.InvariantCulture, out var count) ? count : 1;

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task WhenAnythingHappens_ThenTheMessagesAreFewAndNameNoPath(int seed, bool isPhoneUnreliable)
    {
        // Arrange
        await using var run = new RandomHouseRun(seed, new UnreliableCloud(IsSlow: true, Repeats: false, Refuses: true, Loses: true));
        var house = run.House;
        var random = new Random(seed);
        var phone = new TestRecipient();
        house.Host.Add("Phone", phone);
        house.Manager.NotifyAbout = NotificationTopics.Problems | NotificationTopics.Throttling | NotificationTopics.Sessions;
        house.Notifications = new ManagerNotifications(house.Manager, house.Host.Logger);
        var stepped = house.Stepped;
        house.Stepped = () =>
        {
            stepped?.Invoke();
            phone.IsReachable = !isPhoneUnreliable || random.Next(3) > 0;
        };

        // Act
        await run.RunAsync(days: DayCount);

        // Assert: cars come and go about every hour. A day with everything switched on and off all the time has more problems than one message each.
        output.WriteLine(string.Join('\n', phone.Messages));
        var unplugCount = house.Events.Count(entry => entry.Kind == ControlEventKind.Unplugged);
        Assert.Equal(0, phone.Messages.Count(message => NotificationTests.PathRegex().IsMatch(message)));
        Assert.InRange(phone.Messages.Count(message => message.Contains(" was unplugged at ", StringComparison.Ordinal)), 1, unplugCount);
        Assert.InRange(phone.Messages.Length, 10, house.Events.Count);
        Assert.DoesNotContain(house.Host.Logger.Messages, entry => entry.Message.StartsWith("The messages of", StringComparison.Ordinal));
    }
}
