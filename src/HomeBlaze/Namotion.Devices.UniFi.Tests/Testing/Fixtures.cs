using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.UniFi.Client;
using Namotion.Devices.UniFi.Model;

namespace Namotion.Devices.UniFi.Tests.Testing;

internal static class Fixtures
{
    /// <summary>The path of the hand-written internal stat/device response of the fixture site, which Record.ps1 does not record.</summary>
    internal const string InternalDevicesPath = "/proxy/network/api/s/default/stat/device";

    /// <summary>The path of the hand-written internal stat/sta response of the fixture site, which Record.ps1 does not record.</summary>
    internal const string InternalClientsPath = "/proxy/network/api/s/default/stat/sta";

    /// <summary>The fixture site with its internal reference.</summary>
    internal static UniFiSite Site => new(GetId("siteId"), "default");

    internal static string Read(string name) => File.ReadAllText(GetPath(name));

    /// <summary>Resolves a role (gateway, switch, accessPoint, defaultNetwork, iotNetwork, guestNetwork, siteId) to its anonymized id from fixture-index.json.</summary>
    internal static Guid GetId(string role) => Guid.Parse(JsonNode.Parse(Read("fixture-index.json"))![role]!.GetValue<string>());

    /// <summary>Creates a handler that serves the recorded fixtures by request path and query. Nothing leaves the process.</summary>
    /// <param name="maxPageSize">Caps the page size of list responses below the requested limit.</param>
    internal static FixtureHandler CreateHandler(int? maxPageSize = null) => new() { MaxPageSize = maxPageSize };

    internal static UniFiConnection CreateConnection(HttpMessageHandler handler, ILogger? logger = null, TimeSpan? requestTimeout = null) =>
        new(handler, "unifi.test", "test-key", logger ?? NullLogger.Instance, requestTimeout: requestTimeout);

    /// <summary>Polls the fixture site through <paramref name="handler"/>.</summary>
    internal static async Task<UniFiSnapshot> PollAsync(FixtureHandler handler)
    {
        using var connection = CreateConnection(handler);
        return await UniFiPoller.PollAsync(connection, Site, CancellationToken.None);
    }

    private static string GetPath(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);
}
