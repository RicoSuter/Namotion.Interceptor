using System.Collections.Concurrent;
using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Microsoft.Extensions.Hosting;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.Storage.Tests;

/// <summary>
/// A hosted subject with a data folder: it awaits the folder in <see cref="StartAsync"/>, reads <c>state.txt</c> from it,
/// and writes its name to <c>state.txt</c> in <see cref="StopAsync"/>. Records every instance.
/// </summary>
[InterceptorSubject]
public partial class DataOwnerDevice : BackgroundService, IConfigurable, IDataDirectoryOwner
{
    public const string StateFileName = "state.txt";

    private static readonly ConcurrentQueue<DataOwnerDevice> Instances = new();

    private readonly TaskCompletionSource<string> _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Read by the stop, which the host runs after the start.
    private string? _dataDirectory;

    [Configuration]
    public partial string Name { get; set; }

    [Configuration]
    public partial string? DataDirectoryId { get; set; }

    [Configuration]
    public partial DataOwnerDevice? Child { get; set; }

    public DataOwnerDevice()
    {
        Name = string.Empty;
        Instances.Enqueue(this);
    }

    /// <summary>Every instance created since the last <see cref="Reset"/>, in the order of creation.</summary>
    public static IReadOnlyList<DataOwnerDevice> Created => Instances.ToArray();

    public static void Reset() => Instances.Clear();

    /// <summary>The content of <c>state.txt</c> when the start read it, or null when there was none.</summary>
    public string? StateReadAtStart { get; private set; }

    public bool IsStopped => _stopped.Task.IsCompleted;

    /// <summary>Completes with the data folder once the start got it, and fails when the start failed to get it.</summary>
    public Task<string> WhenStartedAsync() => _started.Task.WaitAsync(TestTimeouts.Default);

    public Task WhenStoppedAsync() => _stopped.Task.WaitAsync(TestTimeouts.Default);

    public static string Serialize(string name, string? dataDirectoryId = null, string? childName = null)
        => Serialize(typeof(DataOwnerDevice), name, dataDirectoryId, childName);

    public static string Serialize(Type type, string name, string? dataDirectoryId = null, string? childName = null)
    {
        var child = childName is null ? "null" : Serialize(childName);
        return $$"""
            {
              "$type": "{{type.FullName}}",
              "name": {{JsonSerializer.Serialize(name)}},
              "dataDirectoryId": {{JsonSerializer.Serialize(dataDirectoryId)}},
              "child": {{child}}
            }
            """;
    }

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            var directory = await this.GetDataDirectoryAsync(cancellationToken) ??
                throw new InvalidOperationException("The context has no subject data directory provider.");

            var stateFile = Path.Combine(directory, StateFileName);
            StateReadAtStart = File.Exists(stateFile) ? await File.ReadAllTextAsync(stateFile, cancellationToken) : null;
            _dataDirectory = directory;
            _started.TrySetResult(directory);
        }
        catch (Exception exception)
        {
            _started.TrySetException(exception);
            throw;
        }

        await base.StartAsync(cancellationToken);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (_dataDirectory is { } directory)
            {
                await File.WriteAllTextAsync(Path.Combine(directory, StateFileName), Name, CancellationToken.None);
            }

            await base.StopAsync(cancellationToken);
        }
        finally
        {
            _stopped.TrySetResult();
        }
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
        => new TaskCompletionSource().Task.WaitAsync(stoppingToken);

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
