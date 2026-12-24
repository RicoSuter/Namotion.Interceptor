using HomeBlaze.Abstractions;
using HomeBlaze.Energy.Blazor.Editing;
using HomeBlaze.Energy.Blazor.Status;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Results.Publishing;

namespace HomeBlaze.Energy.Blazor.Tests.Status;

/// <summary>The messages at the top of the page, in the words of the settings, with what the energy manager reports as a detail.</summary>
public class StatusNoticeTests
{
    [Fact]
    public void WhenASettingIsMissing_ThenItHasItsNameFromTheDialogAndTheSectionIsKnown()
    {
        // Arrange
        var installation = Create(ServiceStatus.Error, "Tariff: ImportPrice is missing.");
        installation.Manager.Tariff.ImportPrice = null;

        // Act & Assert
        Assert.Equal(
            new StatusNotice("\"What you pay\" is still needed in the settings.", "Tariff: ImportPrice is missing.", EditSection.Prices, IsWaiting: false),
            GetNotice(installation));
    }

    [Fact]
    public void WhenSeveralSettingsAreWrong_ThenTheFirstOneIsNamedAndTheOthersAreCounted()
    {
        // Arrange
        var installation = Create(ServiceStatus.Error, "Battery 1: Capacity must be above 0.");
        installation.Manager.Site.Batteries[0].Capacity = 0m;
        installation.Manager.Tariff.ExportPrice = null;
        installation.Manager.Tariff.ImportPrice = null;

        // Act
        var notice = GetNotice(installation);

        // Assert
        Assert.Equal(("Please correct \"House battery: size\". Enter a number above 0. The settings show 2 more.", EditSection.House), (notice.Text, notice.Section));
    }

    [Theory]
    [InlineData(ServiceStatus.Starting, "Waiting for \"Grid meter\". HomeBlaze may still be loading it.", true)]
    [InlineData(ServiceStatus.Error, "\"Grid meter\" was not found. It may have been renamed or removed. Choose it again in the settings.", false)]
    public void WhenADeviceIsNotThere_ThenTheNoticeSaysWhichOneAndWhatToDo(ServiceStatus status, string expected, bool isWaiting)
    {
        // Arrange
        var installation = Create(status, "Technical.");
        installation.Remove("Grid");

        // Act & Assert
        Assert.Equal(new StatusNotice(expected, "Technical.", EditSection.House, isWaiting), GetNotice(installation));
    }

    [Fact]
    public void WhenSeveralDevicesAreNotThere_ThenAllAreNamed()
    {
        // Arrange
        var installation = Create(ServiceStatus.Error, "Technical.");
        installation.Remove("Solar");
        installation.Remove("Wallbox");

        // Act & Assert
        Assert.Equal(
            "\"Solar power\" and \"Wallbox\" were not found. They may have been renamed or removed. Choose them again in the settings.", GetNotice(installation).Text);
    }

    [Fact]
    public void WhenTheHistoryIsNotReady_ThenTheManagerWaitsWithoutATechnicalPart()
    {
        // Arrange
        var installation = Create(ServiceStatus.Starting, StatusMessages.WaitingForValues);

        // Act & Assert
        Assert.Equal(new StatusNotice("Waiting for recorded values.", Details: null, Section: null, IsWaiting: true), GetNotice(installation));
    }

    [Fact]
    public void WhenTheFileHasSettingsThatNobodyKnows_ThenTheNoticeIsAboutTheFile()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Load("""{ "$type": "HomeBlaze.Energy.EnergyManager", "timing": { "startDelai": "00:05:00" } }""");
        SetStatus(installation, ServiceStatus.Error, "Timing: unknown setting 'startDelai'.");

        // Act & Assert
        Assert.Equal("The file of this energy manager has settings that cannot be used.", GetNotice(installation).Text);
    }

    [Fact]
    public void WhenTheErrorIsNotInTheSettings_ThenTheNoticeSaysThatItIsTriedAgain()
    {
        // Arrange
        var installation = Create(ServiceStatus.Error, "The disk is gone.");

        // Act & Assert
        Assert.Equal(
            new StatusNotice("The results could not be calculated. HomeBlaze tries it again every minute.", "The disk is gone.", Section: null, IsWaiting: false),
            GetNotice(installation));
    }

    [Theory]
    [InlineData(0.81, "Recorded values are missing, so the results are less reliable. Check whether your devices were offline.")]
    [InlineData(0, "No results, because not all values were ever recorded at the same time. Check whether your devices were offline.")]
    public void WhenValuesAreMissing_ThenTheListOfAddressesIsADetail(double coveredShare, string expected)
    {
        // Arrange
        var message = MissingValuesMessage.Create((decimal)coveredShare, [("Grid meter 1", "/Grid/MeasuredPower", 0.19m)])!;

        // Act & Assert
        Assert.Equal(new StatusNotice(expected, message, Section: null, IsWaiting: false), GetNotice(Create(ServiceStatus.Running, message)));
    }

    [Fact]
    public void WhenTheMessageHasNoAddress_ThenItIsShownAsItIs()
    {
        // Arrange
        var message = StatusMessages.GetLaterStart(new DateOnly(2026, 6, 17));

        // Act & Assert
        Assert.Equal(new StatusNotice(message, Details: null, Section: null, IsWaiting: false), GetNotice(Create(ServiceStatus.Running, message)));
    }

    private static TestInstallation Create(ServiceStatus status, string message)
    {
        var installation = new TestInstallation();
        installation.Configure();
        SetStatus(installation, status, message);
        return installation;
    }

    private static void SetStatus(TestInstallation installation, ServiceStatus status, string message) =>
        (installation.Manager.Status, installation.Manager.StatusMessage) = (status, message);

    private static StatusNotice GetNotice(TestInstallation installation) =>
        StatusNotice.Create(installation.Manager, installation.Resolver, installation.Time)!;
}
