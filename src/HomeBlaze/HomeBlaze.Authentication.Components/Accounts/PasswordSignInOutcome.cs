namespace HomeBlaze.Authentication.Components.Accounts;

/// <summary>How a <see cref="PasswordSignIn"/> ended.</summary>
internal enum PasswordSignInOutcome
{
    /// <summary>The person is signed in.</summary>
    SignedIn,

    /// <summary>The person is signed in, but may do nothing but set a password until they set one.</summary>
    SignedInToSetPassword,

    /// <summary>The attempt is refused, see <see cref="PasswordSignIn.RefusalMessage"/>.</summary>
    Refused,

    /// <summary>The password is right, but it is an initial password that expired, see <see cref="PasswordSignIn.InitialPasswordExpiredMessage"/>.</summary>
    InitialPasswordExpired
}
