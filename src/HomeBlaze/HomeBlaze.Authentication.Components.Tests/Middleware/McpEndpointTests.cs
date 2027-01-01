using System.Net;
using System.Net.Http.Headers;
using System.Text;
using HomeBlaze.Authorization;
using Xunit;

namespace HomeBlaze.Authentication.Components.Tests.Middleware;

/// <summary>The answers of the external MCP endpoint and the paths below it, for every method and visitor.</summary>
public class McpEndpointTests
{
    private const string NoKeyMessage =
        "This MCP endpoint is closed until it has a key. An administrator creates the key with the operation \"Create Key\" on the user \"mcp\".";

    private const string OtherPath = AuthenticationTestHost.McpPath + "/other";

    /// <summary>Who sends the requests, by their session cookie or the roles of <c>anonymous</c>.</summary>
    public enum Visitor
    {
        SignedOut,
        SignedOutWithAnonymousRoles,
        SignedIn,
        MustChangePassword
    }

    // The requests of the tests, each with the answer to a client with the key.
    private static readonly (HttpMethod Method, string Path, string? ContentType, HttpStatusCode WithKey)[] Requests =
    [
        (HttpMethod.Post, AuthenticationTestHost.McpPath, "application/json", HttpStatusCode.OK),
        (HttpMethod.Post, AuthenticationTestHost.McpPath, "text/plain", HttpStatusCode.UnsupportedMediaType),
        (HttpMethod.Get, AuthenticationTestHost.McpPath, null, HttpStatusCode.MethodNotAllowed),
        (HttpMethod.Head, AuthenticationTestHost.McpPath, null, HttpStatusCode.MethodNotAllowed),
        (HttpMethod.Delete, AuthenticationTestHost.McpPath, null, HttpStatusCode.MethodNotAllowed),
        (HttpMethod.Options, AuthenticationTestHost.McpPath, null, HttpStatusCode.MethodNotAllowed),
        (HttpMethod.Put, AuthenticationTestHost.McpPath, "application/json", HttpStatusCode.MethodNotAllowed),
        (HttpMethod.Get, OtherPath, null, HttpStatusCode.NotFound),
        (HttpMethod.Post, OtherPath, "application/json", HttpStatusCode.NotFound),
        (HttpMethod.Options, OtherPath, null, HttpStatusCode.NotFound),
        (HttpMethod.Get, AuthenticationTestHost.McpPath + "/other.js", null, HttpStatusCode.NotFound),
        (HttpMethod.Get, AuthenticationTestHost.McpPath + "/", null, HttpStatusCode.MethodNotAllowed)
    ];

    [Theory]
    [InlineData(Visitor.SignedOut, "hb_any-key")]
    [InlineData(Visitor.SignedOut, null)]
    [InlineData(Visitor.SignedOut, "")]
    [InlineData(Visitor.SignedOutWithAnonymousRoles, "hb_any-key")]
    [InlineData(Visitor.SignedIn, "hb_any-key")]
    [InlineData(Visitor.MustChangePassword, "hb_any-key")]
    public async Task WhenNoKeyExists_ThenEveryRequestIsRefusedWithHowToCreateOne(Visitor visitor, string? presentedKey)
    {
        // Arrange
        await using var host = await StartAsync(visitor);
        var cookie = await GetCookieAsync(host, visitor);

        // Act
        var answers = await SendAllAsync(host, cookie, presentedKey);

        // Assert
        Assert.Equal(Requests.Select(request => Describe(request.Method, request.Path, request.ContentType, HttpStatusCode.Unauthorized, NoKeyMessage)), answers);
    }

    [Theory]
    [InlineData(Visitor.SignedOut, null)]
    [InlineData(Visitor.SignedOut, "wrong-key")]
    [InlineData(Visitor.SignedOutWithAnonymousRoles, null)]
    [InlineData(Visitor.SignedIn, null)]
    [InlineData(Visitor.SignedIn, "wrong-key")]
    [InlineData(Visitor.MustChangePassword, null)]
    public async Task WhenAKeyExists_ThenEveryRequestWithoutItIsRefused(Visitor visitor, string? presentedKey)
    {
        // Arrange
        await using var host = await StartAsync(visitor);
        await CreateKeyAsync(host);
        var cookie = await GetCookieAsync(host, visitor);

        // Act
        var answers = await SendAllAsync(host, cookie, presentedKey);

        // Assert
        Assert.Equal(Requests.Select(request => Describe(request.Method, request.Path, request.ContentType, HttpStatusCode.Unauthorized)), answers);
    }

    [Theory]
    [InlineData(Visitor.SignedOut)]
    [InlineData(Visitor.SignedOutWithAnonymousRoles)]
    [InlineData(Visitor.SignedIn)]
    [InlineData(Visitor.MustChangePassword)]
    public async Task WhenTheKeyIsSent_ThenOnlyPostWithJsonReachesTheEndpoint(Visitor visitor)
    {
        // Arrange
        await using var host = await StartAsync(visitor);
        var key = await CreateKeyAsync(host);
        var cookie = await GetCookieAsync(host, visitor);

        // Act
        var answers = await SendAllAsync(host, cookie, key);

        // Assert
        // The session of a person who must change their password opens no endpoint but those that change it.
        var endpointStatus = visitor == Visitor.MustChangePassword ? HttpStatusCode.Forbidden : HttpStatusCode.OK;
        Assert.Equal(
            Requests.Select(request => Describe(
                request.Method,
                request.Path,
                request.ContentType,
                request.WithKey == HttpStatusCode.OK ? endpointStatus : request.WithKey,
                request.WithKey == endpointStatus ? "mcp" : string.Empty)),
            answers);
    }

    [Theory]
    [InlineData(Visitor.SignedOut, "http://evil.example")]
    [InlineData(Visitor.SignedOut, "http://localhost")]
    [InlineData(Visitor.SignedOutWithAnonymousRoles, "http://localhost")]
    [InlineData(Visitor.SignedIn, "http://localhost")]
    [InlineData(Visitor.MustChangePassword, "http://localhost")]
    public async Task WhenARequestHasAnOrigin_ThenItIsForbiddenEvenWithTheKey(Visitor visitor, string origin)
    {
        // Arrange
        await using var host = await StartAsync(visitor);
        var key = await CreateKeyAsync(host);
        var cookie = await GetCookieAsync(host, visitor);

        // Act
        var withKey = await SendAllAsync(host, cookie, key, origin);
        var withoutKey = await SendAllAsync(host, cookie, presentedKey: null, origin);

        // Assert
        var expected = Requests.Select(request => Describe(request.Method, request.Path, request.ContentType, HttpStatusCode.Forbidden)).ToList();
        Assert.Equal(expected, withKey);
        Assert.Equal(expected, withoutKey);
    }

    [Theory]
    [InlineData(null, "localhost")]
    [InlineData("Bearer", "localhost")]
    [InlineData("bearer ", "192.168.1.20:5400")]
    [InlineData(null, "[fd00::20]:5400")]
    public async Task WhenEveryVisitorIsSignedInAndNoKeyIsSent_ThenTheAnswersAreThoseWithTheKey(string? authorization, string hostName)
    {
        // Arrange
        await using var host = await StartWithAutoSignInAsync();

        // Act
        var answers = new List<HttpStatusCode>();
        foreach (var (method, path, contentType, _) in Requests)
        {
            using var response = await SendWithAuthorizationAsync(host, method, path, contentType, authorization, hostName);
            answers.Add(response.StatusCode);
        }

        // Assert
        Assert.Equal(Requests.Select(request => request.WithKey), answers);
    }

    [Theory]
    [InlineData("Bearer wrong-key", "localhost", null, HttpStatusCode.Unauthorized)]
    [InlineData("Basic YWRtaW46", "localhost", null, HttpStatusCode.Unauthorized)]
    [InlineData(null, "evil.example", null, HttpStatusCode.Unauthorized)]
    [InlineData("Bearer", "evil.example", null, HttpStatusCode.Unauthorized)]
    [InlineData(null, "localhost", "http://localhost", HttpStatusCode.Forbidden)]
    [InlineData(null, "evil.example", "http://evil.example", HttpStatusCode.Forbidden)]
    public async Task WhenEveryVisitorIsSignedIn_ThenAWrongKeyAnotherHostNameAndAnOriginAreStillRefused(
        string? authorization, string hostName, string? origin, HttpStatusCode expected)
    {
        // Arrange
        await using var host = await StartWithAutoSignInAsync();
        await CreateKeyAsync(host);

        // Act
        using var response = await SendWithAuthorizationAsync(
            host, HttpMethod.Post, AuthenticationTestHost.McpPath, "application/json", authorization, hostName, origin);

        // Assert
        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData("nobody")]
    [InlineData("false")]
    [InlineData(BuiltInUsers.McpName)]
    public async Task WhenTheSettingNamesNoPerson_ThenTheKeyIsRequired(string userName)
    {
        // Arrange
        await using var host = await StartWithAutoSignInAsync(userName);

        // Act
        using var response = await SendWithAuthorizationAsync(
            host, HttpMethod.Post, AuthenticationTestHost.McpPath, "application/json", authorization: null, "localhost");

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task WhenTheUserOfTheSettingIsLocked_ThenTheKeyIsRequired()
    {
        // Arrange
        await using var host = await StartWithAutoSignInAsync("kid");
        using var browser = await host.AddSignedInPersonAsync("kid", BuiltInRoles.ReaderName);
        using var beforeLock = await SendWithAuthorizationAsync(
            host, HttpMethod.Post, AuthenticationTestHost.McpPath, "application/json", authorization: null, "localhost");
        Assert.True((await host.AdministrationAsAdmin.SetLockedAsync("kid", true, CancellationToken.None)).Succeeded);

        // Act
        using var response = await SendWithAuthorizationAsync(
            host, HttpMethod.Post, AuthenticationTestHost.McpPath, "application/json", authorization: null, "localhost");

        // Assert
        Assert.Equal(HttpStatusCode.OK, beforeLock.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task WhenTheUserOfTheSettingMustChangeTheirPassword_ThenTheKeyIsRequired()
    {
        // Arrange
        await using var host = await StartWithAutoSignInAsync("kid");
        Assert.True((await host.AdministrationAsAdmin.AddUserAsync("kid", null, [], CancellationToken.None)).Succeeded);

        // Act
        using var response = await SendWithAuthorizationAsync(
            host, HttpMethod.Post, AuthenticationTestHost.McpPath, "application/json", authorization: null, "localhost");

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task WhenEveryVisitorIsSignedIn_ThenTheKeyIsStillAcceptedUnderAnyHostName()
    {
        // Arrange
        await using var host = await StartWithAutoSignInAsync();
        var key = await CreateKeyAsync(host);

        // Act
        using var response = await SendWithAuthorizationAsync(
            host, HttpMethod.Post, AuthenticationTestHost.McpPath, "application/json", $"Bearer {key}", "homeblaze.example");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("/mcpx")]
    [InlineData("/x/mcp")]
    public async Task WhenAnotherPathIsRequested_ThenTheFallbackPolicyDecides(string path)
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync();
        var key = await CreateKeyAsync(host);

        // Act
        using var withKey = await SendAsync(host, HttpMethod.Get, path, contentType: null, cookie: null, key, origin: null);
        using var withOrigin = await SendAsync(host, HttpMethod.Get, path, contentType: null, cookie: null, presentedKey: null, "http://evil.example");

        // Assert
        Assert.Equal(HttpStatusCode.Redirect, withKey.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, withOrigin.StatusCode);
    }

    [Fact]
    public async Task WhenTheDatabaseIsUnavailable_ThenEveryRequestIsAnsweredWithAuthenticationUnavailable()
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync(databaseUnavailable: true);
        var answers = new List<HttpStatusCode>();

        // Act
        foreach (var (method, path, contentType, _) in Requests)
        {
            using var response = await SendAsync(host, method, path, contentType, cookie: null, presentedKey: null, "http://localhost");
            answers.Add(response.StatusCode);
        }

        // Assert
        Assert.All(answers, answer => Assert.Equal(HttpStatusCode.ServiceUnavailable, answer));
    }

    private static Task<AuthenticationTestHost> StartAsync(Visitor visitor) =>
        AuthenticationTestHost.StartAsync(anonymousRoles: visitor == Visitor.SignedOutWithAnonymousRoles ? [BuiltInRoles.ReaderName] : null);

    private static Task<AuthenticationTestHost> StartWithAutoSignInAsync(string userName = AdminSeeding.AdminUserName) =>
        AuthenticationTestHost.StartAsync(settings: new Dictionary<string, string> { ["AutoSignIn"] = userName });

    private static async Task<HttpResponseMessage> SendWithAuthorizationAsync(
        AuthenticationTestHost host, HttpMethod method, string path, string? contentType, string? authorization, string hostName, string? origin = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Host = hostName;
        if (contentType is not null)
        {
            request.Content = new StringContent("{}", Encoding.UTF8, contentType);
        }

        if (authorization is not null)
        {
            Assert.True(request.Headers.TryAddWithoutValidation("Authorization", authorization));
        }

        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        return await host.CreateClient().SendAsync(request);
    }

    private static async Task<string> CreateKeyAsync(AuthenticationTestHost host)
    {
        var created = await host.AdministrationAsAdmin.CreateMcpKeyAsync(CancellationToken.None);
        Assert.True(created.Succeeded, created.Error);
        return created.McpKey!;
    }

    // The session cookie of the visitor as a Cookie header value, or null without one.
    private static async Task<string?> GetCookieAsync(AuthenticationTestHost host, Visitor visitor)
    {
        switch (visitor)
        {
            case Visitor.SignedIn:
                return await host.SignInAsAdminAsync();

            case Visitor.MustChangePassword:
                await host.SetAdministratorClaimedAsync(false);
                using (var browser = host.CreateBrowser())
                {
                    await AccountTestForms.SignInAsync(browser, AdminSeeding.AdminUserName, string.Empty);
                    return $"{TestBrowser.SessionCookieName}={browser.SessionCookieValue}";
                }

            default:
                return null;
        }
    }

    private static async Task<List<string>> SendAllAsync(AuthenticationTestHost host, string? cookie, string? presentedKey, string? origin = null)
    {
        var answers = new List<string>();
        foreach (var (method, path, contentType, _) in Requests)
        {
            using var response = await SendAsync(host, method, path, contentType, cookie, presentedKey, origin);
            var body = await response.Content.ReadAsStringAsync();
            var bodyType = body.Length > 0 ? response.Content.Headers.ContentType?.MediaType : null;
            answers.Add($"{method} {path} {contentType}: {(int)response.StatusCode}, location '{response.Headers.Location}', " +
                $"authenticate '{response.Headers.WwwAuthenticate}', allow '{string.Join(", ", response.Content.Headers.Allow)}', " +
                $"body '{bodyType}' '{body}'");
        }

        return answers;
    }

    private static string Describe(HttpMethod method, string path, string? contentType, HttpStatusCode status, string body = "") =>
        $"{method} {path} {contentType}: {(int)status}, location '', " +
        $"authenticate '{(status == HttpStatusCode.Unauthorized ? "Bearer" : string.Empty)}', " +
        $"allow '{(status == HttpStatusCode.MethodNotAllowed ? "POST" : string.Empty)}', " +
        $"body '{(body.Length > 0 ? "text/plain" : string.Empty)}' '{body}'";

    // Follows no redirect. It accepts what a client that opens the event stream of the endpoint does and no JSON, so a
    // challenge of the session cookie would answer with a redirect.
    private static async Task<HttpResponseMessage> SendAsync(
        AuthenticationTestHost host, HttpMethod method, string path, string? contentType, string? cookie, string? presentedKey, string? origin)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        if (contentType is not null)
        {
            request.Content = new StringContent("{}", Encoding.UTF8, contentType);
        }

        if (cookie is not null)
        {
            request.Headers.Add("Cookie", cookie);
        }

        if (presentedKey is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", presentedKey);
        }

        if (origin is not null)
        {
            // With this header, a request with OPTIONS is a preflight, which routing matches in its own way.
            request.Headers.Add("Origin", origin);
            request.Headers.Add("Access-Control-Request-Method", "POST");
        }

        return await host.CreateClient().SendAsync(request);
    }
}
