using Microsoft.AspNetCore.Identity;
using Namotion.Interceptor.Authorization;

namespace HomeBlaze.Authentication.Data;

/// <summary>A role of the authentication database.</summary>
public class ApplicationRole : IdentityRole
{
    /// <summary>A custom role as the JSON of its <see cref="AuthorizationRole"/>, in which <see cref="IdentityRole{TKey}.Name"/> wins over the name; empty for a built-in role.</summary>
    public string Definition { get; set; } = "{}";

    /// <summary>Whether this row stands for a built-in role, whose definition is in code.</summary>
    public bool IsBuiltIn { get; set; }
}
