using System.Collections.Concurrent;
using Namotion.Interceptor.OpcUa.Server;
using Opc.Ua;
using Opc.Ua.Configuration;

namespace Namotion.Interceptor.OpcUa.Tests.Server;

/// <summary>
/// Records the tokens that the callback was asked about.
/// </summary>
internal sealed class RecordingUserConfiguration : OpcUaServerConfiguration
{
    public RecordingUserConfiguration(Func<UserIdentityToken, IUserIdentity?> authenticateUser)
    {
        AuthenticateUser = token =>
        {
            Tokens.Enqueue(token);
            return authenticateUser(token);
        };
    }

    public ConcurrentQueue<UserIdentityToken> Tokens { get; } = [];

    public UserTokenPolicyCollection? UserTokenPolicies { get; init; }

    public override async Task<ApplicationInstance> CreateApplicationInstanceAsync()
    {
        var application = await base.CreateApplicationInstanceAsync();
        if (UserTokenPolicies is not null)
        {
            application.ApplicationConfiguration.ServerConfiguration.UserTokenPolicies = UserTokenPolicies;
        }

        return application;
    }
}
