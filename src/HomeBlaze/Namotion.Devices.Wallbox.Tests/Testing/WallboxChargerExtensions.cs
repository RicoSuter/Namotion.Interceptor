namespace Namotion.Devices.Wallbox.Tests.Testing;

internal static class WallboxChargerExtensions
{
    /// <summary>
    /// Lets the charger answer once, because it accepts no command before, and then uses a client that has not seen this request.
    /// </summary>
    public static async Task AnswerOnceAsync(this WallboxCharger charger, WallboxClient client)
    {
        var signIn = """{"data":{"attributes":{"token":"test-token","ttl":""" + DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeMilliseconds() + "}}}";
        var handler = new StubHandler(request => request.RequestUri!.AbsoluteUri.Contains("signin") ? signIn : """{"status_id":194}""");
        charger.SetClient(new WallboxClient(new StubHttpClientFactory(handler), "user@example.com", "password"));
        await charger.PollAsync(CancellationToken.None);
        charger.SetClient(client);
    }
}
