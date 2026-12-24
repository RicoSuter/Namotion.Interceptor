using HomeBlaze.Abstractions;
using HomeBlaze.Energy.Blazor.Status;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Results.Publishing;

namespace HomeBlaze.Energy.Blazor.Tests.Documentation;

/// <summary>
/// Compares the messages at the top of the page with the list in the documentation, so that an owner who looks one up finds it word for word. The
/// engine writes the messages of these tests, so that another wording of it is noticed here.
/// </summary>
public class UserPageMessageTests
{
    private static readonly (string Entry, string Path, decimal Share)[] Missing = [("Grid meter 1", "/Grid/MeasuredPower", 0.19m)];

    [Theory]
    [InlineData("Starting", "", true)]
    [InlineData("Starting", "Grid", false)]
    [InlineData("Error", "Grid", false)]
    [InlineData("Error", "", true)]
    public void WhenTheManagerWaitsOrHasAnError_ThenTheUserPageListsItsMessage(string status, string removed, bool isQuoted)
    {
        // Arrange
        var installation = CreateInstallation();
        installation.Remove(removed);

        // Act & Assert: one with the name of a field has its own quotation marks.
        var text = GetText(installation, Enum.Parse<ServiceStatus>(status), StatusMessages.WaitingForValues);
        Assert.Contains(isQuoted ? $"| \"{text}\" |" : $"| {text} |", UserPage.Read(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0.81)]
    [InlineData(0)]
    public void WhenValuesAreMissing_ThenTheUserPageListsTheMessageAndThePageHasTheAddressesAsADetail(double coveredShare)
    {
        // Arrange
        var message = MissingValuesMessage.Create((decimal)coveredShare, Missing)!;

        // Act
        var text = GetText(CreateInstallation(), ServiceStatus.Running, message);

        // Assert
        Assert.DoesNotContain("/Grid", text, StringComparison.Ordinal);
        Assert.Contains($"| \"{text}\" |", UserPage.Read(), StringComparison.Ordinal);
    }

    [Fact]
    public void WhenTheMessageHasANumberOrADate_ThenTheUserPageListsTheWordsAroundIt()
    {
        // Arrange
        var unknown = GetText(CreateInstallation(), ServiceStatus.Running, MissingValuesMessage.Create(0.81m, [])!).Split("19 %");
        var start = GetText(CreateInstallation(), ServiceStatus.Running, StatusMessages.GetLaterStart(new DateOnly(2027, 2, 1))).Split("Mon 1 Feb 2027");

        // Act & Assert
        Assert.Contains($"| \"{unknown[0].Trim()}\" a share \"{unknown[1].Trim()}\" |", UserPage.Read(), StringComparison.Ordinal);
        Assert.Contains($"| \"{start[0].Trim()}\" and a date |", UserPage.Read(), StringComparison.Ordinal);
    }

    [Fact]
    public void WhenASettingIsMissing_ThenTheUserPageListsItsMessage()
    {
        // Arrange
        var installation = CreateInstallation();
        installation.Manager.Tariff.ImportPrice = null;

        // Act & Assert
        Assert.Contains($"| {GetText(installation, ServiceStatus.Error, "Technical.")} |", UserPage.Read(), StringComparison.Ordinal);
    }

    [Fact]
    public void WhenTheFileHasUnknownSettings_ThenTheUserPageListsTheMessage()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Load("""{ "$type": "HomeBlaze.Energy.EnergyManager", "timing": { "startDelai": "00:05:00" } }""");

        // Act & Assert
        Assert.Contains($"| \"{GetText(installation, ServiceStatus.Error, "Technical.")}\" |", UserPage.Read(), StringComparison.Ordinal);
    }

    private static TestInstallation CreateInstallation()
    {
        var installation = new TestInstallation();
        installation.Configure();
        return installation;
    }

    private static string GetText(TestInstallation installation, ServiceStatus status, string message)
    {
        (installation.Manager.Status, installation.Manager.StatusMessage) = (status, message);
        return StatusNotice.Create(installation.Manager, installation.Resolver, installation.Time)!.Text;
    }
}
