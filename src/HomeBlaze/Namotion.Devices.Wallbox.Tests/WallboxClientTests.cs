using System.Net;
using Namotion.Devices.Wallbox.Tests.Testing;
using Xunit;

namespace Namotion.Devices.Wallbox.Tests;

public class WallboxClientTests
{
    // The start of a status reply of a Pulsar MAX with firmware 6.14.7 during a session, which reports no added range.
    private const string StatusWithoutAddedRange =
        """
        {"user_id":1,"user_name":"default","car_id":1,"car_plate":"","depot_price":0.3,"last_sync":"2026-11-23 21:01:16",
        "power_sharing_status":1,"mid_status":1,"status_id":194,"name":"Pulsar MAX Bastelraum","charging_power":7.6951,
        "max_available_power":16,"depot_name":"Family","charging_speed":0,"added_range":null,"added_energy":21.757,
        "added_green_energy":0,"added_discharged_energy":0,"added_grid_energy":21.757,"charging_time":10257,"finished":false,
        "cost":0,"current_mode":3,"preventive_discharge":false,"state_of_charge":null,"grid":{"status":0},"pru":{"status":0},
        "ocpp_status":1}
        """;

    // A reply in which every value of the session and of the power is null.
    private const string StatusWithNullValues =
        """
        {"status_id":161,"name":"Pulsar MAX","charging_power":null,"max_available_power":null,"charging_speed":null,
        "added_range":null,"added_energy":null,"added_green_energy":null,"added_discharged_energy":null,
        "added_grid_energy":null,"charging_time":null,"finished":null,"cost":null,"current_mode":null,
        "state_of_charge":null,"depot_price":null}
        """;

    [Fact]
    public async Task WhenStatusHasNoAddedRange_ThenTheOtherValuesAreRead()
    {
        // Arrange
        var client = CreateClient(StatusWithoutAddedRange);

        // Act
        var status = await client.GetChargerStatusAsync("100001", CancellationToken.None);

        // Assert
        Assert.Null(status.AddedRange);
        Assert.Equal(194, status.StatusId);
        Assert.Equal(7.6951m, status.ChargingPowerInKw);
        Assert.Equal(21.757m, status.AddedEnergy);
        Assert.Equal(10257, status.ChargingTime);
        Assert.Equal(3, status.CurrentMode);
        Assert.Null(status.StateOfCharge);
    }

    [Fact]
    public async Task WhenStatusHasNullValues_ThenTheyAreReadAsMissing()
    {
        // Arrange
        var client = CreateClient(StatusWithNullValues);

        // Act
        var status = await client.GetChargerStatusAsync("100001", CancellationToken.None);

        // Assert
        Assert.Equal(161, status.StatusId);
        Assert.Null(status.ChargingPowerInKw);
        Assert.Null(status.MaxAvailablePower);
        Assert.Null(status.ChargingCurrent);
        Assert.Null(status.AddedEnergy);
        Assert.Null(status.AddedGreenEnergy);
        Assert.Null(status.AddedDischargedEnergy);
        Assert.Null(status.AddedGridEnergy);
        Assert.Null(status.ChargingTime);
        Assert.Null(status.IsFinished);
        Assert.Null(status.Cost);
        Assert.Null(status.CurrentMode);
        Assert.Null(status.DepotPrice);
    }

    [Fact]
    public async Task WhenRequestsAreSent_ThenEachHasAShortTimeout()
    {
        // Arrange
        var handler = new StubHandler(request => request.RequestUri!.AbsoluteUri.Contains("signin") ? TestCharger.SignIn : "{}");
        var clientFactory = new StubHttpClientFactory(handler);
        var client = new WallboxClient(clientFactory, "user@example.com", "password");

        // Act
        await client.PauseAsync(TestCharger.SerialNumber, CancellationToken.None);

        // Assert
        Assert.Equal(2, clientFactory.Clients.Count);
        Assert.All(clientFactory.Clients, created => Assert.Equal(TimeSpan.FromSeconds(20), created.Timeout));
    }

    [Fact]
    public async Task WhenTheSignInFailsHalfway_ThenNoTokenIsKeptAndTheNextRequestSignsInAgain()
    {
        // Arrange: the token is valid, but the expiry of the refresh token is not.
        var signIns = 0;
        var handler = new StubHandler(request => !IsSignIn(request)
            ? "{}"
            : Interlocked.Increment(ref signIns) == 1
                ? """{"data":{"attributes":{"token":"t1","ttl":4102444800000,"refresh_token":"r","refresh_token_ttl":"soon"}}}"""
                : TestCharger.CreateSignIn("t2"));
        var client = new WallboxClient(new StubHttpClientFactory(handler), "user@example.com", "password");

        // Act
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetChargerStatusAsync(TestCharger.SerialNumber, CancellationToken.None));
        await client.GetChargerStatusAsync(TestCharger.SerialNumber, CancellationToken.None);

        // Assert
        Assert.Equal(2, signIns);
    }

    [Fact]
    public async Task WhenAFailureArrivesAfterTheTokenWasRenewed_ThenTheNewerTokenIsKept()
    {
        // Arrange: the cloud has revoked t1, so the status read gets t2 while the sessions read still waits for its answer with t1.
        var signIns = 0;
        string? lastAuthorization = null;
        var sessionsSent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sessionsAnswer = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new StubHandler(request =>
        {
            if (IsSignIn(request))
            {
                return Task.FromResult(StubHandler.Ok(TestCharger.CreateSignIn("t" + Interlocked.Increment(ref signIns))));
            }

            lastAuthorization = request.Headers.Authorization?.ToString();
            if (request.RequestUri!.AbsoluteUri.Contains("/charger-charging-sessions"))
            {
                sessionsSent.SetResult();
                return sessionsAnswer.Task;
            }

            return Task.FromResult(request.Headers.Authorization?.Parameter == "t1"
                ? new HttpResponseMessage(HttpStatusCode.Unauthorized)
                : StubHandler.Ok("{}"));
        });
        var client = new WallboxClient(new StubHttpClientFactory(handler), "user@example.com", "password");
        var sessions = client.GetChargingSessionsAsync(1, 2, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow, CancellationToken.None);
        await sessionsSent.Task;
        await client.GetChargerStatusAsync(TestCharger.SerialNumber, CancellationToken.None);

        // Act
        sessionsAnswer.SetResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
        await Assert.ThrowsAsync<HttpRequestException>(() => sessions);
        await client.GetChargerStatusAsync(TestCharger.SerialNumber, CancellationToken.None);

        // Assert
        Assert.Equal(2, signIns);
        Assert.Equal("Bearer t2", lastAuthorization);
    }

    [Fact]
    public async Task WhenTwoRequestsNeedASignIn_ThenOnlyOneIsSent()
    {
        // Arrange
        var signIns = 0;
        var signInAnswer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new StubHandler(async request =>
        {
            if (!IsSignIn(request))
            {
                return "{}";
            }

            Interlocked.Increment(ref signIns);
            await signInAnswer.Task;
            return TestCharger.SignIn;
        });
        var client = new WallboxClient(new StubHttpClientFactory(handler), "user@example.com", "password");

        // Act
        var first = client.GetChargerStatusAsync(TestCharger.SerialNumber, CancellationToken.None);
        var second = client.GetChargerStatusAsync(TestCharger.SerialNumber, CancellationToken.None);
        signInAnswer.SetResult();
        await Task.WhenAll(first, second);

        // Assert
        Assert.Equal(1, signIns);
    }

    private static bool IsSignIn(HttpRequestMessage request) => request.RequestUri!.AbsoluteUri == "https://user-api.wall-box.com/users/signin";

    private static WallboxClient CreateClient(string statusJson)
    {
        var tokenExpiration = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeMilliseconds();
        var signInJson = """{"data":{"attributes":{"token":"test-token","ttl":""" + tokenExpiration + "}}}";
        var handler = new StubHandler(request => request.RequestUri!.AbsoluteUri switch
        {
            "https://user-api.wall-box.com/users/signin" => signInJson,
            "https://api.wall-box.com/chargers/status/100001" => statusJson,
            var uri => throw new InvalidOperationException($"Unexpected request to {uri}.")
        });

        return new WallboxClient(new StubHttpClientFactory(handler), "user@example.com", "password");
    }
}
