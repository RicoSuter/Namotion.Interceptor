using HomeBlaze.Authentication.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HomeBlaze.Authentication.Internal;

/// <summary>Identity's user manager, which also counts wrong passwords that arrive at the same time towards the lockout.</summary>
internal sealed class ApplicationUserManager(
    IUserStore<ApplicationUser> store,
    IOptions<IdentityOptions> options,
    IPasswordHasher<ApplicationUser> passwordHasher,
    IEnumerable<IUserValidator<ApplicationUser>> userValidators,
    IEnumerable<IPasswordValidator<ApplicationUser>> passwordValidators,
    ILookupNormalizer keyNormalizer,
    IdentityErrorDescriber errors,
    IServiceProvider services,
    ILogger<ApplicationUserManager> logger,
    AuthenticationDbContext context)
    : UserManager<ApplicationUser>(store, options, passwordHasher, userValidators, passwordValidators, keyNormalizer, errors, services, logger)
{
    /// <inheritdoc />
    public override async Task<IdentityResult> AccessFailedAsync(ApplicationUser user)
    {
        // Identity stores the count only when the user did not change since it was loaded, so of attempts that overlap only
        // one would count. The others count again on the stored user, until one of them starts the lockout.
        while (true)
        {
            var result = await base.AccessFailedAsync(user);
            if (result.Errors.All(error => error.Code != nameof(IdentityErrorDescriber.ConcurrencyFailure)))
            {
                return result;
            }

            var entry = context.Entry(user);
            await entry.ReloadAsync(CancellationToken);
            if (entry.State == EntityState.Detached)
            {
                // The user was removed.
                return result;
            }

            if (await IsLockedOutAsync(user))
            {
                return IdentityResult.Success;
            }
        }
    }
}
