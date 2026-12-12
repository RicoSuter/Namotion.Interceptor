namespace HomeBlaze.Authentication.Tests.Roles;

/// <summary>The refusals of a change that would take the last full administrator away.</summary>
internal static class FullAdministratorRefusals
{
    /// <summary>The refusal while an unlocked full administrator exists.</summary>
    public const string NoUnlockedAdministrator =
        "This change would leave no unlocked user with everything and no deny rule on administer; give another user everything without a role that denies administer first.";

    /// <summary>The refusal while only full administrators an administrator locked exist.</summary>
    public const string NoAdministrator =
        "This change would leave no user with everything and no deny rule on administer; give another user everything without a role that denies administer first.";
}
