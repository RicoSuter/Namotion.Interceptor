namespace HomeBlaze.Authentication.Components.Accounts;

/// <summary>How a <see cref="PasswordChange"/> ended.</summary>
internal enum PasswordChangeOutcome
{
    /// <summary>The password is stored, and the session is signed in again with the new security stamp.</summary>
    Changed,

    /// <summary>The password is not stored; the errors say why.</summary>
    Refused,

    /// <summary>The session was ended, or ended now: it is signed out and nothing is stored.</summary>
    SignedOut
}
