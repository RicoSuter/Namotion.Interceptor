using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Namotion.Interceptor.AspNetCore.Tests;

/// <summary>
/// Hosts the subject web APIs of a subject in an in-memory test server.
/// </summary>
public sealed class SubjectWebApiTestServer<TSubject> : IAsyncDisposable
    where TSubject : class, IInterceptorSubject
{
    private readonly WebApplication _application;

    private SubjectWebApiTestServer(WebApplication application)
    {
        _application = application;
        Client = application.GetTestClient();
    }

    public HttpClient Client { get; }

    public IServiceProvider Services => _application.Services;

    public static async Task<SubjectWebApiTestServer<TSubject>> StartAsync(
        TSubject subject, Action<IServiceCollection>? configureServices = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(subject);
        builder.Services.AddEndpointsApiExplorer();
        configureServices?.Invoke(builder.Services);

        var application = builder.Build();
        application.MapSubjectWebApis<TSubject>("api/subject");
        await application.StartAsync();

        return new SubjectWebApiTestServer<TSubject>(application);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _application.DisposeAsync();
    }
}
