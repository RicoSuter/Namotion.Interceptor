using HomeBlaze.Abstractions;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Tests.Testing.Graph;

namespace HomeBlaze.Energy.Tests.Configuration;

/// <summary>
/// The name of a load or circuit is a part of its address, under which history records its results.
/// </summary>
public class EntryNameTests
{
    [Theory]
    [InlineData("Garage left")]
    [InlineData("Dr. Miller's \"new\" box")]
    [InlineData("A.B")]
    [InlineData("..")]
    [InlineData("Größe (2) & more? #1 + $x = {y} | \\ ~ ^ ` , ; : * < > @ !")]
    public async Task WhenANameIsValid_ThenTheEntryIsFoundAtItsAddress(string name)
    {
        // Act
        var (isFoundInPath, isFoundInRoute) = await FindAsync(name);

        // Assert
        Assert.True(EntryName.IsValid(name));
        Assert.Equal((true, true), (isFoundInPath, isFoundInRoute));
    }

    [Theory]
    [InlineData("Garage/left", false, false)]
    [InlineData("50%20", false, false)]
    [InlineData("Left [1]", true, false)]
    [InlineData("Left ]", true, false)]
    [InlineData("", true, false)]
    public async Task WhenANameIsNotValid_ThenTheEntryIsNotFoundAtEveryAddress(string name, bool isFoundInPath, bool isFoundInRoute)
    {
        // Act
        var found = await FindAsync(name);

        // Assert
        Assert.False(EntryName.IsValid(name));
        Assert.Equal((isFoundInPath, isFoundInRoute), found);
    }

    [Theory]
    [InlineData("Garage/left", "Garage left")]
    [InlineData(" Left [1] 100%", "Left 1 100")]
    [InlineData("Charger left", "Charger left")]
    [InlineData("/[]%", null)]
    [InlineData(" ", null)]
    public void WhenANameIsCreatedFromATitle_ThenItIsValid(string title, string? expected)
    {
        // Act
        var name = EntryName.Create(title);

        // Assert
        Assert.Equal(expected, name);
        Assert.Equal(expected is not null, EntryName.IsValid(name));
    }

    private static async Task<(bool IsFoundInPath, bool IsFoundInRoute)> FindAsync(string name)
    {
        await using var host = new EnergyTestHost();
        var manager = host.CreateManager();
        manager.Loads = new Dictionary<string, FlexibleLoadAdapter> { [name] = new ChargerLoad { ChargerPath = "/Charger" } };
        host.Add(EnergyTestHost.ManagerName, manager);
        var load = manager.Loads[name];
        return (IsFound(PathStyle.Canonical), IsFound(PathStyle.Route));

        bool IsFound(PathStyle style) => host.Resolver.ResolveSubject(host.Resolver.GetPath(load, style)!, style) == load;
    }
}
