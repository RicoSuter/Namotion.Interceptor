using HomeBlaze.Abstractions.Networking;
using Microsoft.Extensions.Logging;

namespace Namotion.Devices.UniFi.KnownClients;

/// <summary>
/// Keeps the clients of a <see cref="UniFiConsole"/> in its <see cref="UniFiConsole.KnownClientStore"/>: restores those
/// of the file and saves them when they or the site change, and at least once a day. Called by the polling loop only.
/// </summary>
internal sealed class UniFiKnownClientTracker
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromHours(24);

    private readonly UniFiConsole _console;
    private readonly ILogger _logger;

    private string? _siteId;
    private bool _isDirty;
    private bool _isSaveFailureLogged;
    private DateTimeOffset? _lastSave;

    public UniFiKnownClientTracker(UniFiConsole console, ILogger logger)
    {
        _console = console;
        _logger = logger;
    }

    /// <summary>
    /// The id of the site the console resolved, saved with the known clients. Changing it saves them again.
    /// </summary>
    internal string? SiteId
    {
        get => _siteId;
        set
        {
            if (!string.Equals(_siteId, value, StringComparison.Ordinal))
            {
                _siteId = value;
                _isDirty = true;
            }
        }
    }

    /// <summary>
    /// Adds the clients of the known client file that the console does not hold yet, each with unknown presence until
    /// the next applied poll. Called once, by the polling loop, when the store is created or set.
    /// </summary>
    internal void Restore(KnownClientFile file)
    {
        Dictionary<string, UniFiClient>? next = null;
        foreach (var known in file.Clients)
        {
            if (known is null || MacAddresses.Normalize(known.MacAddress) is not { } macAddress || _console.Clients.ContainsKey(macAddress) || next?.ContainsKey(macAddress) == true)
            {
                continue;
            }

            next ??= new Dictionary<string, UniFiClient>(_console.Clients, StringComparer.Ordinal);
            next[macAddress] = new UniFiClient(macAddress) { Name = known.Name, LastSeen = known.LastSeen };
        }

        if (next is not null)
        {
            _console.Clients = next;
        }

        _lastSave = _console.TimeProvider.GetUtcNow();
    }

    /// <summary>
    /// Saves the known clients when <paramref name="isChanged"/> or an earlier change or failed save is pending, when none
    /// were saved or restored yet, or when the last save is a day older than <paramref name="now"/>. Called after every
    /// applied poll.
    /// </summary>
    internal void SaveIfDue(bool isChanged, DateTimeOffset now)
    {
        _isDirty |= isChanged;
        if (_isDirty || _lastSave is not { } lastSave || now - lastSave >= RefreshInterval)
        {
            Save();
        }
    }

    /// <summary>
    /// Writes the known client file now. Does nothing without a <see cref="UniFiConsole.KnownClientStore"/>. A write that
    /// fails is logged once per run of failures and retried by the next snapshot; it never fails the caller.
    /// </summary>
    internal void Save()
    {
        if (_console.KnownClientStore is not { } store)
        {
            return;
        }

        var known = new List<KnownClient>(_console.Clients.Count);
        foreach (var (macAddress, client) in _console.Clients)
        {
            if (client.LastSeen is { } lastSeen)
            {
                known.Add(new KnownClient(macAddress, client.Name, lastSeen));
            }
        }

        try
        {
            store.Save(new KnownClientFile(SiteId, known));
        }
        catch (Exception exception)
        {
            // The clients are only remembered for the next start, so a store failure must not fail the poll.
            _isDirty = true;
            if (!_isSaveFailureLogged)
            {
                _isSaveFailureLogged = true;
                LogSaveFailure(exception);
            }

            return;
        }

        _isDirty = false;
        _isSaveFailureLogged = false;
        _lastSave = _console.TimeProvider.GetUtcNow();
    }

    private void LogSaveFailure(Exception exception)
    {
        if (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(exception, "UniFi console {HostAddress}: saving the known clients failed; retrying with the next poll.", _console.HostAddress);
        }
        else
        {
            _logger.LogError(exception, "UniFi console {HostAddress}: the known client store failed; retrying with the next poll.", _console.HostAddress);
        }
    }
}
