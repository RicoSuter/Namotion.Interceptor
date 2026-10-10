using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Namotion.Interceptor.AspNetCore.Tests.Models;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;

namespace Namotion.Interceptor.AspNetCore.Tests;

public class SubjectWebApiTests
{
    [Fact]
    public async Task WhenGettingSubject_ThenReturnsSubjectAsJson()
    {
        // Arrange
        var machine = CreateMachine();
        await using var server = await SubjectWebApiTestServer<Machine>.StartAsync(machine);

        // Act
        var json = await server.Client.GetFromJsonAsync<JsonObject>("api/subject");

        // Assert
        Assert.NotNull(json);
        Assert.Equal("Machine", json["name"]?.GetValue<string>());
        Assert.Equal(90.0, json["boiler"]?["targetTemperature"]?.GetValue<double>());
    }

    [Fact]
    public async Task WhenPostingValidValue_ThenPropertyIsUpdated()
    {
        // Arrange
        var machine = CreateMachine();
        await using var server = await SubjectWebApiTestServer<Machine>.StartAsync(machine);

        // Act
        var response = await server.Client.PostAsJsonAsync("api/subject", new Dictionary<string, object>
        {
            ["name"] = "Updated",
            ["boiler.targetTemperature"] = 92.5
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Updated", machine.Name);
        Assert.Equal(92.5, machine.Boiler.TargetTemperature);
    }

    [Fact]
    public async Task WhenPostingUnknownPath_ThenReturnsBadRequestWithUnknownPaths()
    {
        // Arrange
        var machine = CreateMachine();
        await using var server = await SubjectWebApiTestServer<Machine>.StartAsync(machine);

        // Act
        var response = await server.Client.PostAsJsonAsync("api/subject", new Dictionary<string, object>
        {
            ["boiler.unknown"] = 1
        });

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal("Unknown property paths.", problem?["detail"]?.GetValue<string>());
        Assert.Equal("boiler.unknown", problem?["unknownPaths"]?[0]?.GetValue<string>());
    }

    [Fact]
    public async Task WhenPostingDictionaryKeyPath_ThenDictionaryEntryIsUpdated()
    {
        // Arrange
        var machine = CreateMachine();
        machine.Recipes = new Dictionary<string, Recipe>
        {
            ["Espresso"] = new Recipe { WaterAmount = 30 }
        };
        await using var server = await SubjectWebApiTestServer<Machine>.StartAsync(machine);

        // Act
        var response = await server.Client.PostAsJsonAsync("api/subject", new Dictionary<string, object>
        {
            ["recipes[Espresso].waterAmount"] = 40
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(40, machine.Recipes["Espresso"].WaterAmount);
    }

    [Fact]
    public async Task WhenPostingUnparsableCollectionIndex_ThenReturnsBadRequestWithUnknownPaths()
    {
        // Arrange
        var machine = CreateMachine();
        machine.Queue = [new Recipe()];
        await using var server = await SubjectWebApiTestServer<Machine>.StartAsync(machine);

        // Act
        var response = await server.Client.PostAsJsonAsync("api/subject", new Dictionary<string, object>
        {
            ["queue[first].waterAmount"] = 40
        });

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal("queue[first].waterAmount", problem?["unknownPaths"]?[0]?.GetValue<string>());
    }

    private static Machine CreateMachine(Func<IInterceptorSubjectContext, IInterceptorSubjectContext>? configure = null)
    {
        var context = InterceptorSubjectContext
            .Create()
            .WithFullPropertyTracking()
            .WithRegistry();

        return new Machine(configure?.Invoke(context) ?? context);
    }
}
