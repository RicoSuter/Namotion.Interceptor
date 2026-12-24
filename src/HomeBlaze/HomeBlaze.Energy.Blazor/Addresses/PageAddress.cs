using System.Globalization;
using HomeBlaze.Energy.Results;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.WebUtilities;

namespace HomeBlaze.Energy.Blazor.Addresses;

/// <summary>
/// What the address of the page says about it, so that links, a reload and the back button of the browser work. Everything that is unknown or not
/// valid is left out.
/// </summary>
/// <param name="Tab">The open tab.</param>
/// <param name="Day">The chosen day, or null for the usual one.</param>
/// <param name="Charge">The charge that was followed to its day, with its wallbox and its plug in, or null.</param>
/// <param name="ShowsOnlyLess">Whether only the charges are shown after which a car would have left with less.</param>
internal sealed record PageAddress(PageTab Tab, DateOnly? Day, (string LoadId, DateTimeOffset PluggedInAt)? Charge, bool ShowsOnlyLess)
{
    // Parts of addresses, so a renamed one breaks links. The names of the tabs are those of the enumeration.
    private const string TabName = "tab";
    private const string DayName = "day";
    private const string LoadName = "wallbox";
    private const string PluggedInName = "since";
    private const string ChargesName = "charges";
    private const string OnlyLess = "less";
    private const string DayFormat = "yyyy-MM-dd";
    private const string TimeFormat = "yyyyMMdd'T'HHmmss'Z'";

    /// <summary>Reads an address.</summary>
    public static PageAddress Read(string uri)
    {
        var query = QueryHelpers.ParseQuery(new Uri(uri).Query);
        var (tab, day, load, pluggedIn) = (Get(TabName), Get(DayName), Get(LoadName), Get(PluggedInName));
        return new PageAddress(
            Array.Find(Enum.GetValues<PageTab>(), value => GetName(value) == tab),
            DateOnly.TryParseExact(day, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null,
            load is not null && DateTimeOffset.TryParseExact(pluggedIn, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time)
                ? (load, time)
                : null,
            Get(ChargesName) == OnlyLess);

        string? Get(string name) => query.TryGetValue(name, out var values) ? values.ToString() : null;
    }

    /// <summary>Gets the address of a tab, which keeps what is chosen in the others.</summary>
    public static string GetTab(NavigationManager navigation, PageTab tab) =>
        navigation.GetUriWithQueryParameter(TabName, tab == PageTab.Overview ? null : GetName(tab));

    /// <summary>Gets the address of a day.</summary>
    /// <param name="navigation">The present address.</param>
    /// <param name="day">The day.</param>
    /// <param name="session">The charge that is selected there, or null.</param>
    public static string GetDay(NavigationManager navigation, DateOnly day, SessionResult? session = null) =>
        navigation.GetUriWithQueryParameters(new Dictionary<string, object?>
        {
            [TabName] = GetName(PageTab.Day),
            [DayName] = day.ToString(DayFormat, CultureInfo.InvariantCulture),
            [LoadName] = session?.LoadId,
            [PluggedInName] = session?.PluggedInAt.UtcDateTime.ToString(TimeFormat, CultureInfo.InvariantCulture)
        });

    /// <summary>Gets the address of the charges.</summary>
    public static string GetCharges(NavigationManager navigation, bool showsOnlyLess) =>
        navigation.GetUriWithQueryParameters(new Dictionary<string, object?>
        {
            [TabName] = GetName(PageTab.Charging),
            [ChargesName] = showsOnlyLess ? OnlyLess : null
        });

    /// <summary>The query that a link from somewhere else has to the charges after which a car would have left with less.</summary>
    public static string OnlyLessQuery => $"?{TabName}={GetName(PageTab.Charging)}&{ChargesName}={OnlyLess}";

    private static string GetName(PageTab tab) => tab.ToString().ToLowerInvariant();
}
