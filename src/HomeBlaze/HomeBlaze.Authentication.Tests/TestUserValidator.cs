using HomeBlaze.Authentication.Data;
using Microsoft.AspNetCore.Identity;

namespace HomeBlaze.Authentication.Tests;

/// <summary>A user validator that refuses the users a test selects, to make a store write fail.</summary>
internal sealed class TestUserValidator : IUserValidator<ApplicationUser>
{
    public Func<ApplicationUser, bool>? FailWhen { get; set; }

    public Task<IdentityResult> ValidateAsync(UserManager<ApplicationUser> manager, ApplicationUser user) =>
        Task.FromResult(FailWhen?.Invoke(user) == true
            ? IdentityResult.Failed(new IdentityError { Code = "TestFailure", Description = "The test refuses to store this user." })
            : IdentityResult.Success);
}
