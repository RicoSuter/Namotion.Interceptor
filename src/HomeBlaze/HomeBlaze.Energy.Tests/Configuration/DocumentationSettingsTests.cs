using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Site;
using HomeBlaze.Energy.Tests.Testing;
using HomeBlaze.Energy.Tests.Testing.Graph;

namespace HomeBlaze.Energy.Tests.Configuration;

/// <summary>
/// Compares the tables of settings on the user page with the configuration of the code.
/// </summary>
public partial class DocumentationSettingsTests
{
    [GeneratedRegex(@"^\| `(?<name>\w+)` \|[^|]*\| (?<default>[^|]+) \|$", RegexOptions.Multiline)]
    private static partial Regex SettingRegex();

    [Theory]
    [InlineData(typeof(EnergyManager), "#### General")]
    [InlineData(typeof(EnergySite), "#### Your house")]
    [InlineData(typeof(PowerMeterReference), "Each entry in `gridMeters` and `productionMeters` has:")]
    [InlineData(typeof(BatteryReference), "Each entry in `batteries` has:")]
    [InlineData(typeof(ChargerLoad), "#### Your wallboxes")]
    [InlineData(typeof(VehicleConfiguration), "Each entry in `vehicles` has:")]
    [InlineData(typeof(TimingConfiguration), "#### Waiting times")]
    [InlineData(typeof(CircuitConfiguration), "#### Shared cables")]
    [InlineData(typeof(TariffConfiguration), "#### Your prices")]
    [InlineData(typeof(TariffPeriodConfiguration), "Each entry in `periods` has:")]
    [InlineData(typeof(TariffWindowConfiguration), "Each entry in `windows`, of the tariff or of a period, has:")]
    public async Task WhenASettingExists_ThenTheUserPageHasItWithItsDefault(Type type, string textBeforeTable)
    {
        // Arrange
        var page = await UserPage.ReadAsync();
        await using var host = new EnergyTestHost();
        var defaults = type == typeof(EnergyManager) ? host.CreateManager() : Activator.CreateInstance(type)!;

        // Act
        var documented = ReadTable(page, textBeforeTable);

        // Assert
        var settings = type.GetProperties().Where(property => property.IsDefined(typeof(ConfigurationAttribute))).ToArray();
        Assert.Equal(settings.Select(GetName).Order(), documented.Keys.Order());
        Assert.All(settings, setting => AssertDefault(GetDefault(setting, defaults), documented[GetName(setting)]));
    }

    private static Dictionary<string, string> ReadTable(string page, string textBeforeTable)
    {
        var start = page.IndexOf($"\n{textBeforeTable}\n", StringComparison.Ordinal);
        Assert.True(start >= 0, $"The page has no '{textBeforeTable}'.");
        var table = page.IndexOf("\n|", start, StringComparison.Ordinal);
        var end = page.IndexOf("\n\n", table, StringComparison.Ordinal);
        return SettingRegex().Matches(page[table..end]).ToDictionary(match => match.Groups["name"].Value, match => match.Groups["default"].Value);
    }

    // A value that is not set has no default in the notation of the file, so the page describes it in words.
    private static void AssertDefault(string? expected, string documented)
    {
        if (expected is null)
        {
            Assert.DoesNotMatch("^`", documented);
        }
        else
        {
            Assert.StartsWith($"`{expected}`", documented, StringComparison.Ordinal);
        }
    }

    private static string? GetDefault(PropertyInfo setting, object defaults)
    {
        // Without a value, the one of the allocation applies.
        if (defaults is TimingConfiguration)
        {
            return $"\"{typeof(LoadOptions).GetProperty(setting.Name)!.GetValue(new LoadOptions { ChangeThreshold = 1m })}\"";
        }

        return setting.GetValue(defaults) switch
        {
            bool value => value ? "true" : "false",
            TimeOnly value => $"\"{value:HH\\:mm}\"",
            Enum or TimeSpan => $"\"{setting.GetValue(defaults)}\"",
            decimal or int => Convert.ToString(setting.GetValue(defaults), CultureInfo.InvariantCulture),
            _ => null
        };
    }

    private static string GetName(PropertyInfo setting) => JsonNamingPolicy.CamelCase.ConvertName(setting.Name);
}
