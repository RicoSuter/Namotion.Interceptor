using Bunit;
using HomeBlaze.Energy.Blazor.Editing;
using HomeBlaze.Energy.Blazor.Tests.Testing;

namespace HomeBlaze.Energy.Blazor.Tests.Editing;

/// <summary>The section "General" of the dialog.</summary>
public class GeneralSettingsTests
{
    [Fact]
    public async Task WhenADateIsNotComplete_ThenItBlocksSavingAndAnEmptyOneDoesNot()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        installation.Manager.SimulationStart = new DateOnly(2026, 4, 1);
        await using var host = new EditorTestHost(installation);

        // Act
        host.SetDateIncomplete(true);
        await host.TypeAsync(EditSection.General, "SimulationStart", string.Empty);
        var (isValid, problems) = (host.Editor.Instance.IsValid, host.GetProblems());
        host.SetDateIncomplete(false);
        await host.FindInput(EditSection.General, "SimulationStart").BlurAsync(new());
        await host.SaveAsync();

        // Assert
        Assert.False(isValid);
        Assert.Equal(["First day that counts"], problems);
        Assert.Null(installation.Manager.SimulationStart);
    }

    [Theory]
    [InlineData("0002-11-15", false)]
    [InlineData("1999-12-31", false)]
    [InlineData("2000-01-01", true)]
    [InlineData("2027-05-20", true)]
    [InlineData("2027-05-21", false)]
    public async Task WhenAFirstDayIsTyped_ThenItIsFromTheYear2000UntilInOneYear(string date, bool expected)
    {
        // Arrange: today is 20 May 2026. With "15.11.2", the browser already gives the year 2.
        var installation = new TestInstallation();
        installation.Configure();
        await using var host = new EditorTestHost(installation);

        // Act
        await host.TypeAsync(EditSection.General, "SimulationStart", date);

        // Assert
        Assert.Equal(expected, host.Editor.Instance.IsValid);
        Assert.Equal(!expected, host.Editor.Text("energy-edit-general").Contains("Enter a day from 1 Jan 2000 until one year from today.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenAnEmptyDateIsLeftWithOnlySomeParts_ThenSavingRejectsIt()
    {
        // Arrange: the text stays empty, so the browser reports no change.
        var installation = new TestInstallation();
        installation.Configure();
        await using var host = new EditorTestHost(installation);
        host.SetDateIncomplete(true);

        // Act
        await host.FindInput(EditSection.General, "SimulationStart").BlurAsync(new());

        // Assert
        await Assert.ThrowsAsync<InvalidOperationException>(host.SaveAsync);
        Assert.False(host.Editor.Instance.IsValid);
    }
}
