using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Hosting;

namespace HomeBlaze.Storage.Tests.Pages;

/// <summary>A subject that has a hosted service, like a device whose poller runs only once it is activated.</summary>
[InterceptorSubject]
public partial class TestActivatable : IConfigurable, ISubjectHostedServiceFactory
{
    [Configuration]
    public partial int Level { get; set; }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    IHostedService ISubjectHostedServiceFactory.CreateHostedService(IServiceProvider serviceProvider)
    {
        serviceProvider.GetService<TestActivationLog>()?.Created(this);
        return new NoOpHostedService();
    }

    private sealed class NoOpHostedService : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
