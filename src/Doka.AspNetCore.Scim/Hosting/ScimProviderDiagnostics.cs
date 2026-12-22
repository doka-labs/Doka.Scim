namespace Doka.AspNetCore.Scim.Hosting;

/// <summary>Reports which optional provider capabilities the registrations of the host activate.</summary>
[PublicAPI]
public static class ScimProviderDiagnostics
{
    /// <summary>
    ///     Describes asynchronous requests and each part of security event handling as active, explicitly disabled
    ///     or missing a prerequisite, with the reason and the remedy. Resolves no host contract.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     Registered options hold a value the provider cannot honor.
    /// </exception>
    public static IReadOnlyList<ScimFeatureDiagnostic> Inspect(
        IServiceProvider services
    )
    {
        ArgumentNullException.ThrowIfNull(services);

        return ScimFeatureActivation
            .For(services)
            .Describe();
    }
}
