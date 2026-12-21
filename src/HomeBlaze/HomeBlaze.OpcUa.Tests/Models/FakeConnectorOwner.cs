using HomeBlaze.Abstractions;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Connectors.Diagnostics;

namespace HomeBlaze.OpcUa.Tests.Models;

/// <summary>An owner that lets a test act at the points where the connector host calls into it.</summary>
[InterceptorSubject]
internal partial class FakeConnectorOwner : IConnectorOwner<FakeConnector>
{
    private int _appliedDiagnosticsCount;
    private Action? _enabledRead;

    public ServiceStatus Status { get; set; }

    public string? StatusMessage { get; set; }

    public bool Enabled { get; set; } = true;

    /// <summary>How often the diagnostics were published, counted before <see cref="ApplyingDiagnostics"/> runs.</summary>
    public int AppliedDiagnosticsCount => Volatile.Read(ref _appliedDiagnosticsCount);

    /// <summary>Runs inside every publish of the diagnostics.</summary>
    public Action? ApplyingDiagnostics { get; set; }

    public string LogName => "Fake connector";

    public string LogTarget => "nowhere";

    bool IConnectorOwner<FakeConnector>.IsEnabled
    {
        get
        {
            var isEnabled = Enabled;
            Interlocked.Exchange(ref _enabledRead, null)?.Invoke();
            return isEnabled;
        }
    }

    /// <summary>Runs <paramref name="action"/> once, right after the host read whether a start is wanted.</summary>
    public void AfterNextEnabledRead(Action action) => _enabledRead = action;

    public string? GetConfigurationError() => null;

    public FakeConnector CreateInstance() => new();

    public ConnectorDiagnostics GetDiagnostics(FakeConnector instance) => instance.Diagnostics;

    public void ApplyDiagnostics(FakeConnector instance)
    {
        Interlocked.Increment(ref _appliedDiagnosticsCount);
        ApplyingDiagnostics?.Invoke();
    }

    public void ResetDiagnostics()
    {
    }
}
