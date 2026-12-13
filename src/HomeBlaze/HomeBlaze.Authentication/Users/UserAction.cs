namespace HomeBlaze.Authentication.Users;

/// <summary>A change of a user that the <see cref="UserChangeRules"/> check.</summary>
internal enum UserAction
{
    /// <summary>Changing the roles of the user.</summary>
    SetRoles,

    /// <summary>Removing the user.</summary>
    Remove,

    /// <summary>Locking the user.</summary>
    Lock,

    /// <summary>Resetting the password of the user.</summary>
    Reset,

    /// <summary>Unlocking the user.</summary>
    Unlock,

    /// <summary>Setting the display name of the user.</summary>
    SetDisplayName,

    /// <summary>Making the user an administrator.</summary>
    SetAdministrator,

    /// <summary>Making the user no longer an administrator.</summary>
    ClearAdministrator
}
