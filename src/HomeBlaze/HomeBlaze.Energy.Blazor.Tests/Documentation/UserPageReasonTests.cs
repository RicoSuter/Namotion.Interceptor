using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Blazor.Texts;
using HomeBlaze.Energy.Blazor.Timelines;
using HomeBlaze.Energy.Blazor.Timelines.Stretches;
using HomeBlaze.Energy.Loads.Vehicles;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Results.Profiles;
using static HomeBlaze.Energy.Blazor.Tests.Testing.TimelineDay;

namespace HomeBlaze.Energy.Blazor.Tests.Documentation;

/// <summary>
/// Compares the reasons that the page shows with the list in the documentation, so that an owner who looks one up finds it word for word.
/// </summary>
public class UserPageReasonTests
{
    private const string Time = "14:35";

    public static TheoryData<LoadReasonKind> Kinds => [.. Enum.GetValues<LoadReasonKind>()];

    public static TheoryData<VehicleLevelUnknownReason> UnknownLevels => [.. Enum.GetValues<VehicleLevelUnknownReason>()];

    [Theory]
    [MemberData(nameof(Kinds))]
    public void WhenTheEnergyManagerHasAReason_ThenTheUserPageListsItsSentences(LoadReasonKind kind)
    {
        // Act
        var present = ReasonText.Describe(kind, Time, hasBattery: true);
        var lasting = ReasonText.DescribeLasting(kind, hasBattery: true);

        // Assert: the past with a time is only shown for an announced time that is over.
        AssertListed(present);
        AssertListed(lasting);
        if (present.Contains(Time, StringComparison.Ordinal))
        {
            AssertListed(ReasonText.DescribePast(kind, Time, hasBattery: true));
        }
    }

    [Theory]
    [InlineData(ReasonText.ShortDeficit)]
    [InlineData(ReasonText.Full)]
    public void WhenThePageReplacesAReason_ThenTheUserPageListsTheSentence(string sentence) => AssertListed(sentence);

    [Fact]
    public void WhenATimelineHasNoReasonOfTheEnergyManager_ThenTheUserPageListsTheSentence()
    {
        // Arrange
        var (charged, uncharged, open) = (Session(8, 18, (12, 13), (12, 13)), Session(8, 18, null, null), Session(8, null, (12, 13), (12, 13)));
        (SessionResult? Session, StretchKind Kind, TimelineSource Source)[] cases =
        [
            (null, StretchKind.Charging, TimelineSource.Real),
            (charged, StretchKind.Waiting, TimelineSource.Real),
            (charged, StretchKind.Full, TimelineSource.Real),
            (uncharged, StretchKind.Full, TimelineSource.Real),
            (charged, StretchKind.Full, TimelineSource.WithManager),
            (uncharged, StretchKind.Full, TimelineSource.WithManager),
            (open, StretchKind.Full, TimelineSource.WithManager)
        ];
        var timeZone = new TimeZoneDisplayService();
        timeZone.SetResolved(TimeZonePreference.Automatic, TimeZoneInfo.Utc);
        var text = new TimelineText(timeZone, new Dictionary<string, string>(), currency: null, hasBattery: true, averageImportPrice: 0.3m);

        // Act
        var sentences = cases.Select(entry => text.DescribeReason(CreateStretch(entry.Session, entry.Kind, entry.Source))).ToArray();

        // Assert
        Assert.Equal(cases.Length, sentences.Distinct().Count());
        Assert.All(sentences, sentence => AssertListed(Assert.IsType<string>(sentence)));
    }

    [Theory]
    [MemberData(nameof(UnknownLevels))]
    public void WhenTheLevelOfACarIsNotKnown_ThenTheUserPageListsTheSentence(VehicleLevelUnknownReason reason) =>
        AssertListed(CarLevelText.DescribeUnknown(new VehicleStatus("Car", Level: null, reason, MeasuredAt: null, ChargedEnergy: 0m))!);

    [Fact]
    public void WhenTheUserPageShowsAPicture_ThenItsFileExists()
    {
        // Arrange
        const string marker = "](images/";
        var page = UserPage.Read();

        // Act
        var pictures = page.Split(marker).Skip(1).Select(text => text[..text.IndexOf(')', StringComparison.Ordinal)]).ToArray();

        // Assert
        Assert.NotEmpty(pictures);
        Assert.All(pictures, picture => Assert.True(File.Exists(Path.Combine(UserPage.FindDirectory(), "images", picture)), picture));
    }

    private static TimelineStretch CreateStretch(SessionResult? session, StretchKind kind, TimelineSource source)
    {
        LoadPeriod period = kind == StretchKind.Charging ? Charging(13, 14, 4100m) : Idle(13, 14);
        return new TimelineStretch("Left", session, source, kind, [period], BeganBefore: false, BeganBeforeSimulation: false, ContinuesAfter: false, IsOngoing: false);
    }

    private static void AssertListed(string sentence) => Assert.Contains($"\"{sentence}\"", UserPage.Read(), StringComparison.Ordinal);
}
