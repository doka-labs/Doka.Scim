namespace Doka.Scim.Protocol.Credentials;

/// <summary>Creates protectors for values that stay stored longer than the process runs.</summary>
internal static class ScimRetainedProtection
{
    // WHY: This package references only the Data Protection abstractions, and the type is part of the implementation.
    // It is sealed, so its name identifies it.
    private const string EphemeralProvider = "Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider";

    /// <summary>
    ///     Creates the protector, or refuses a provider whose keys end with the process and leave the stored values
    ///     unreadable.
    /// </summary>
    internal static IDataProtector CreateRetainedProtector(
        this IDataProtectionProvider provider,
        string purpose,
        params string[] subPurposes
    )
    {
        if (provider.GetType()
                .FullName
            == EphemeralProvider)
        {
            throw new InvalidOperationException(
                "Values that stay stored require a retained host protection provider, not an ephemeral one.");
        }

        return provider.CreateProtector(purpose, subPurposes);
    }
}
