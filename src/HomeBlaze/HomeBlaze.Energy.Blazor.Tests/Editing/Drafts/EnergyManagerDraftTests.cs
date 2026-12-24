using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Energy.Blazor.Editing.Drafts;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Site;

namespace HomeBlaze.Energy.Blazor.Tests.Editing.Drafts;

/// <summary>A configuration that the dialog saves must be the same as the one written by hand.</summary>
public partial class EnergyManagerDraftTests
{
    private const string EverySetting = """
        {
          "$type": "HomeBlaze.Energy.EnergyManager",
          "title": "House ",
          "mode": "Active", "isEnabled": true, "notifyAbout": "Problems, Sessions", "notificationTargets": [ "/Phone" ],
          "simulationStart": "2026-06-01",
          "site": {
            "gridMeters": [ { "path": "/Grid/MeasuredPower", "isInverted": true }, { "path": "../Other/Power" } ],
            "productionMeters": [ { "path": "/Solar/MeasuredPower" } ],
            "productionIncludesBattery": false,
            "batteries": [
              {
                "levelPath": "/Battery/BatteryLevel", "powerPath": "/Battery/Power", "isInverted": true, "capacity": 13.950, "reserveLevel": 0.05,
                "maximumChargePower": 4999, "maximumDischargePower": 4600.5, "roundTripEfficiency": 0.885
              }
            ],
            "priorityLevel": 0.123, "bufferLevel": 0.7, "bufferStartLevel": 0.90, "residualPower": 0, "voltage": 127.5
          },
          "circuits": {
            "House": { "maximumPower": 17000 },
            "Garage": { "parent": "House", "maximumCurrent": 20, "isEnforcedByDevices": true }
          },
          "loads": {
            "B": {
              "$type": "HomeBlaze.Energy.Loads.ChargerLoad", "chargerPath": "/Wallbox", "circuit": "Garage", "priority": 7, "mode": "Fast",
              "whenNoSurplus": "Minimum", "allowance": 1000, "phases": 1, "maximumCurrent": 10.5, "reportingDelay": "00:00:45",
              "returnToOptimizeOnUnplug": false, "whenDataMissing": "Minimum", "externalChange": "Override",
              "timing": { "startDelay": "00:00:30", "stopDelay": "00:01:00", "minimumOnTime": "1.00:00:00", "minimumOffTime": "00:00:00", "changeInterval": "00:02:00" }
            },
            "A": { "$type": "HomeBlaze.Energy.Loads.ChargerLoad", "chargerPath": "/Other", "priority": -2, "timing": { },
              "whenUnknown": "Fast",
              "vehicles": {
                "Small": { "vehiclePath": "/Car", "capacity": 52.40, "minimumLevel": 0.25, "efficiency": 0.875 },
                "Large one": { "vehiclePath": "/Other/Charge", "capacity": 75, "minimumLevel": 0 }
              }
            }
          },
          "timing": { "startDelay": "00:10:00" },
          "tariff": {
            "currency": "chf", "importPrice": 0.30, "exportPrice": -0.0800,
            "windows": [ { "days": "Weekday", "from": "12:00", "to": "13:15", "importPrice": 0.4, "exportPrice": 0.090 } ],
            "periods": [
              {
                "name": "Summer", "importPrice": 0.31, "exportPrice": -0.01, "fromMonth": 4, "fromDay": 1, "toMonth": 9, "toDay": 30,
                "windows": [
                  { "days": "Weekday, Saturday", "from": "06:00", "to": "22:00", "importPrice": 0.2850, "exportPrice": 0.1 },
                  { "from": "22:00:30", "to": "06:00", "importPrice": 0.2 }
                ]
              },
              { "fromMonth": 10, "toMonth": 3 }
            ],
            "holidays": [ "2026-12-25", "2026-08-01" ]
          }
        }
        """;

    [GeneratedRegex("```json\n(?<json>.*?)\n```", RegexOptions.Singleline)]
    private static partial Regex JsonFenceRegex();

    [Fact]
    public void WhenEverySettingIsWrittenByHand_ThenTheSavedOneIsTheSame()
    {
        // Act & Assert
        AssertSavedAsWritten(EverySetting);
    }

    [Theory]
    [InlineData(typeof(EnergyManager))]
    [InlineData(typeof(ChargerLoad))]
    [InlineData(typeof(EnergySite))]
    [InlineData(typeof(CircuitConfiguration))]
    [InlineData(typeof(TimingConfiguration))]
    [InlineData(typeof(VehicleConfiguration))]
    public void WhenASettingExists_ThenTheTestOfEverySettingHasIt(Type type)
    {
        // Act: without it, the dialog could lose a new setting without a failing test. The choice of the owner is kept by the load itself.
        var settings = type.GetProperties()
            .Where(property => property.IsDefined(typeof(ConfigurationAttribute), inherit: true) && property.Name != nameof(ChargerLoad.VehicleSelection))
            .Select(property => $"\"{char.ToLowerInvariant(property.Name[0])}{property.Name[1..]}\"");

        // Assert
        Assert.DoesNotContain(settings, setting => !EverySetting.Contains(setting, StringComparison.Ordinal));
    }

    [Fact]
    public void WhenAKindOfLoadExists_ThenTheDialogKeepsIt()
    {
        // Act: the dialog creates each kind again, so it would lose another one.
        var kinds = typeof(FlexibleLoadAdapter).Assembly.GetTypes().Where(type => type.IsSubclassOf(typeof(FlexibleLoadAdapter)) && !type.IsAbstract);

        // Assert
        Assert.Equal([nameof(ChargerLoad)], kinds.Select(type => type.Name));
    }

    [Fact]
    public void WhenTheDialogChecksAnEdit_ThenTheLoadsOfTheManagerStayAsTheyAre()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        var manager = installation.Manager;
        manager.Circuits = new Dictionary<string, CircuitConfiguration> { ["House"] = new() { MaximumPower = 17_000m } };
        foreach (var load in manager.Loads.Values)
        {
            load.Circuit = "House";
        }

        var (loads, settings) = (manager.Loads.Values.ToArray(), installation.Serialize(manager));
        var draft = EnergyManagerDraft.From(manager);

        // Act: this is what the dialog does at every edit, long before it is saved.
        draft.Circuits[0].Name = "Cellar";
        var problem = installation.Editor.FindError(draft.ApplyTo);

        // Assert: a relative path only leads somewhere from the manager of the installation.
        Assert.Null(problem);
        Assert.Equal(settings, installation.Serialize(manager));
        Assert.Equal(loads, manager.Loads.Values);
        Assert.All(loads, load => Assert.Equal("House", load.Circuit));
        Assert.All(loads, load => Assert.Same(installation.Wallbox, load.FindSubject("../Wallbox")));
    }

    [Theory]
    [InlineData("{ \"$type\": \"HomeBlaze.Energy.EnergyManager\" }")]
    [InlineData("""{ "$type": "HomeBlaze.Energy.EnergyManager", "loads": { "A": { "$type": "HomeBlaze.Energy.Loads.ChargerLoad", "circuit": "Unknown", "mode": 99 } } }""")]
    [InlineData("""{ "$type": "HomeBlaze.Energy.EnergyManager", "circuits": { "A": { "parent": "B" }, "B": { "parent": "A" }, "C": { "parent": "Unknown" } } }""")]
    public void WhenTheConfigurationIsIncompleteOrInvalid_ThenNothingOfItChangesByItself(string json)
    {
        // Act & Assert: the empty grid meter is there to be filled in.
        AssertSavedAsWritten(json.Replace("EnergyManager\"", "EnergyManager\", \"site\": { \"gridMeters\": [ { } ] }"));
    }

    [Fact]
    public void WhenAFileOfTheUserPageIsWrittenByHand_ThenTheSavedOneIsTheSame()
    {
        // Arrange
        var files = JsonFenceRegex().Matches(UserPage.Read()).Select(match => match.Groups["json"].Value).ToArray();

        // Act & Assert
        Assert.NotEmpty(files);
        Assert.All(files, AssertSavedAsWritten);
    }

    [Fact]
    public void WhenTheFileHasEmptyEntries_ThenTheyAreLeftOut()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Load("""
            {
              "$type": "HomeBlaze.Energy.EnergyManager",
              "site": { "gridMeters": [ null ], "productionMeters": [ null ], "batteries": [ null ] },
              "circuits": { "A": null }, "loads": { "B": null, "C": { "$type": "HomeBlaze.Energy.Loads.ChargerLoad", "vehicles": { "D": null } } },
              "tariff": { "windows": [ null ], "periods": [ null, { "windows": [ null ] }, { "windows": null } ] }
            }
            """);

        // Act
        var draft = EnergyManagerDraft.From(installation.Manager);

        // Assert
        Assert.Null(Assert.Single(draft.Site.GridMeters).Path);
        Assert.Empty(draft.Site.ProductionMeters);
        Assert.Empty(draft.Site.Batteries);
        Assert.Empty(draft.Circuits);
        var load = Assert.Single(draft.Loads);
        Assert.Equal((false, 0), (load.HasMinimumLevel, load.Vehicles.Count));
        Assert.All(draft.Tariff.Periods, period => Assert.Empty(period.Windows));
        Assert.Equal(2, draft.Tariff.Periods.Count);
        Assert.Empty(draft.Tariff.Windows);
    }

    [Fact]
    public void WhenPeriodsAreNotInTheOrderOfTheYear_ThenTheyAreSortedWhenTheDialogOpensAndWhenItIsSaved()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Load("""
            {
              "$type": "HomeBlaze.Energy.EnergyManager",
              "tariff": { "periods": [ { "name": "C", "fromMonth": 10, "toMonth": 1 }, { "name": "B", "fromMonth": 4, "fromDay": 2, "toMonth": 5 }, { "name": "A", "fromMonth": 4, "toMonth": 4, "toDay": 1 } ] }
            }
            """);
        var draft = EnergyManagerDraft.From(installation.Manager);
        var opened = draft.Tariff.Periods.Select(period => period.Name!).ToArray();

        // Act: the field with the date stays where it is while the owner types.
        draft.Tariff.Periods[0].FromMonth = 6;
        draft.ApplyTo(installation.Manager);

        // Assert
        Assert.Equal(["A", "B", "C"], opened);
        Assert.Equal(["A", "B", "C"], draft.Tariff.Periods.Select(period => period.Name!));
        Assert.Equal(["B", "A", "C"], installation.Manager.Tariff.Periods.Select(period => period.Name!));
    }

    [Fact]
    public void WhenADateIsTwiceInTheFile_ThenItIsSavedOnce()
    {
        // Arrange
        const string holidays = "\"2026-12-25\", \"2026-08-01\"";
        var installation = new TestInstallation();
        installation.Load(EverySetting.Replace(holidays, $"{holidays}, \"2026-12-25\""));
        var expected = new TestInstallation();
        expected.Load(EverySetting);

        // Act
        EnergyManagerDraft.From(installation.Manager).ApplyTo(installation.Manager);

        // Assert
        Assert.Equal(expected.Serialize(expected.Manager), installation.Serialize(installation.Manager));
    }

    [Fact]
    public void WhenTheMinimumLevelIsSwitchedOff_ThenTheCarsAreNotSavedButStayInTheDialog()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Load(EverySetting);
        var draft = EnergyManagerDraft.From(installation.Manager);
        var load = draft.Loads.Single(load => load.Name == "A");
        var wasOn = load.HasMinimumLevel;

        // Act
        load.HasMinimumLevel = false;
        draft.ApplyTo(installation.Manager);

        // Assert
        Assert.True(wasOn);
        Assert.Empty(((ChargerLoad)installation.Manager.Loads["A"]).Vehicles);
        Assert.Equal(["Small", "Large one"], load.Vehicles.Select(vehicle => vehicle.Name));
    }

    [Fact]
    public void WhenACableIsRenamed_ThenEverythingStaysConnectedToIt()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Load(EverySetting);
        var draft = EnergyManagerDraft.From(installation.Manager);

        // Act: an owner empties the field before typing the new name.
        draft.Circuits[0].Name = string.Empty;
        draft.Circuits[0].Name = "Main";
        draft.Circuits[1].Name = "Carport";
        draft.ApplyTo(installation.Manager);

        // Assert
        Assert.Equal(["Main", "Carport"], installation.Manager.Circuits.Keys);
        Assert.Equal("Main", installation.Manager.Circuits["Carport"].Parent);
        Assert.Equal("Carport", installation.Manager.Loads["B"].Circuit);
    }

    [Fact]
    public void WhenACableIsRemoved_ThenNothingIsConnectedToItAnymore()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Load(EverySetting);
        var draft = EnergyManagerDraft.From(installation.Manager);

        // Act
        draft.RemoveCircuit(draft.Circuits[0]);
        draft.RemoveCircuit(draft.Circuits[0]);
        draft.ApplyTo(installation.Manager);

        // Assert
        Assert.Empty(installation.Manager.Circuits);
        Assert.All(installation.Manager.Loads.Values, load => Assert.Null(load.Circuit));
    }

    private static void AssertSavedAsWritten(string json)
    {
        var installation = new TestInstallation();
        installation.Load(json);
        var written = installation.Serialize(installation.Manager);

        // The dialog does not contain these settings, so that it never switches the control on again that was switched off meanwhile.
        var saved = installation.CreateManager();
        (saved.Mode, saved.IsEnabled) = (installation.Manager.Mode, installation.Manager.IsEnabled);
        (saved.NotifyAbout, saved.NotificationTargets) = (installation.Manager.NotifyAbout, installation.Manager.NotificationTargets);

        EnergyManagerDraft.From(installation.Manager).ApplyTo(saved);

        Assert.Equal(written, installation.Serialize(saved));
        Assert.Empty(installation.Editor.GetIgnoredSettings());
    }
}
