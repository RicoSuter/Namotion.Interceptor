using HomeBlaze.Energy.Results.Publishing;

namespace HomeBlaze.Energy.Tests.Results;

public class MissingValuesMessageTests
{
    private const string End = " of the simulated time. Check whether the devices are online and history records these values.";

    [Theory]
    [InlineData(0.95, 0.05, 0.01, null)]
    [InlineData(0.94, 0.03, 0.03, "Recorded values are missing, so the results are less reliable: A ('/a') 3 %, B ('/b') 3 %" + End)]
    [InlineData(0.8, 0.004, 0.2, "Recorded values are missing, so the results are less reliable: B ('/b') 20 %" + End)]
    [InlineData(1, 0, 0.06, "Recorded values are missing, so the results are less reliable: B ('/b') 6 %" + End)]
    [InlineData(0, 0.4, 0.6, "No results, because not all values were ever recorded at the same time. Missing: B ('/b') 60 %, A ('/a') 40 %" + End)]
    [InlineData(0.9, 0.001, 0.001, "The consumption without the cars is unknown for 10 % of the simulated time, because a car changed its power right after values were missing.")]
    public void WhenValuesAreMissing_ThenTheMessageNamesThoseFromOnePercentOnceAnyOrAllMissMoreThanFive(
        double coveredShare, double first, double second, string? expected)
    {
        // Act
        var message = MissingValuesMessage.Create((decimal)coveredShare, [("A", "/a", (decimal)first), ("B", "/b", (decimal)second)]);

        // Assert
        Assert.Equal(expected, message);
    }
}
