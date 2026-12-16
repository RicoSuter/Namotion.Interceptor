using System.Buffers.Text;
using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Services.Clients;

/// <summary>
/// Tracks the open circuits of the application, independently of whether an installation subject exists.
/// </summary>
public sealed class ClientCircuitService
{
    private const string IdCharacters = "abcdefghijklmnopqrstuvwxyz234567";
    private const int IdLength = 12;
    private const int TokenByteCount = 32;
    private const int MaximumStackTokenByteCount = 256;

    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;
    private readonly Lock _lock = new();
    private ImmutableArray<ClientCircuit> _circuits = [];
    private Func<ClientCircuit, RegisteredSubjectProperty?>? _renameMemberResolver;

    public ClientCircuitService(TimeProvider timeProvider, ILogger<ClientCircuitService> logger)
    {
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>
    /// The open circuits, as a snapshot.
    /// </summary>
    public ImmutableArray<ClientCircuit> Circuits
    {
        get
        {
            lock (_lock)
            {
                return _circuits;
            }
        }
    }

    /// <summary>
    /// Raised after a circuit connected or disconnected, never while a lock is held. A subscriber that throws is
    /// logged and neither stops the other subscribers nor fails the connect or disconnect.
    /// </summary>
    public event Action? Changed;

    /// <summary>
    /// Creates a random client id of 12 lowercase base32 characters.
    /// </summary>
    public static string CreateClientId() => RandomNumberGenerator.GetString(IdCharacters, IdLength);

    /// <summary>
    /// Creates a secret client token of 32 random bytes, encoded as 43 base64url characters without padding.
    /// </summary>
    public static string CreateClientToken()
    {
        Span<byte> bytes = stackalloc byte[TokenByteCount];
        RandomNumberGenerator.Fill(bytes);
        return Base64Url.EncodeToString(bytes);
    }

    /// <summary>
    /// Returns the SHA-256 hash of the UTF-8 encoded token as 64 lowercase hexadecimal characters.
    /// </summary>
    public static string HashClientToken(string token)
    {
        ArgumentNullException.ThrowIfNull(token);

        // The token comes from a cookie, so its length is not trusted for the stack.
        var byteCount = Encoding.UTF8.GetByteCount(token);
        var bytes = byteCount <= MaximumStackTokenByteCount ? stackalloc byte[MaximumStackTokenByteCount] : new byte[byteCount];
        var written = Encoding.UTF8.GetBytes(token, bytes);

        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(bytes[..written], hash);
        return Convert.ToHexStringLower(hash);
    }

    /// <summary>
    /// Adds an open circuit with a new random circuit id and the hash of the client token its browser stores, if
    /// any, and raises <see cref="Changed"/>.
    /// </summary>
    public ClientCircuit Connect(string? cookieToken, ClientRequestDetails requestDetails, IClientCircuitCallbacks callbacks)
    {
        var cookieTokenHash = string.IsNullOrEmpty(cookieToken) ? null : HashClientToken(cookieToken);
        var circuit = new ClientCircuit(CreateClientId(), cookieTokenHash, _timeProvider.GetUtcNow(), requestDetails, callbacks);
        lock (_lock)
        {
            _circuits = _circuits.Add(circuit);
        }

        RaiseChanged();
        return circuit;
    }

    /// <summary>
    /// Removes the circuit and raises <see cref="Changed"/>; does nothing for a circuit that is not open.
    /// </summary>
    public void Disconnect(ClientCircuit circuit)
    {
        lock (_lock)
        {
            var circuits = _circuits.Remove(circuit);
            if (circuits.Length == _circuits.Length)
            {
                return;
            }

            _circuits = circuits;
        }

        RaiseChanged();
    }

    /// <summary>
    /// Sets what finds the member that holds the operation naming the browser of a circuit, until the returned
    /// registration is disposed.
    /// </summary>
    public IDisposable SetRenameMemberResolver(Func<ClientCircuit, RegisteredSubjectProperty?> resolver)
    {
        lock (_lock)
        {
            _renameMemberResolver = resolver;
        }

        return new RenameMemberResolverRegistration(this, resolver);
    }

    /// <summary>
    /// Gets the member that holds the operation naming the browser of the circuit, which a caller runs for the viewer
    /// with <c>UserPermissionsExtensions</c>; null when no installation runs or the installation does not know the circuit yet.
    /// </summary>
    public RegisteredSubjectProperty? TryGetRenameMember(ClientCircuit circuit)
    {
        Func<ClientCircuit, RegisteredSubjectProperty?>? resolver;
        lock (_lock)
        {
            resolver = _renameMemberResolver;
        }

        return resolver?.Invoke(circuit);
    }

    private void RaiseChanged()
    {
        // Connect runs in the initialization of a circuit, so an escaping exception would fail the circuit after
        // its circuit was added, and Disconnect would never remove it.
        foreach (var handler in Delegate.EnumerateInvocationList(Changed))
        {
            try
            {
                handler();
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Handling a change of the client circuits failed");
            }
        }
    }

    private void ClearRenameMemberResolver(Func<ClientCircuit, RegisteredSubjectProperty?> resolver)
    {
        lock (_lock)
        {
            if (_renameMemberResolver == resolver)
            {
                _renameMemberResolver = null;
            }
        }
    }

    private sealed class RenameMemberResolverRegistration(ClientCircuitService service, Func<ClientCircuit, RegisteredSubjectProperty?> resolver) : IDisposable
    {
        public void Dispose() => service.ClearRenameMemberResolver(resolver);
    }
}
