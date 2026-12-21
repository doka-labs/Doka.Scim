namespace Doka.AspNetCore.Scim.Journal;

/// <summary>Registers automatic bounded journal retention for the SCIM provider host.</summary>
[PublicAPI]
public static class ScimJournalHostExtensions
{
    /// <param name="services">The service collection of the host.</param>
    extension(
        IServiceCollection services
    )
    {
        /// <summary>
        ///     Runs journal expiry every minute in batches of 128, continuing immediately while entries are removed.
        /// </summary>
        public IServiceCollection AddScimJournalMaintenance()
        {
            ArgumentNullException.ThrowIfNull(services);
            services.AddHostedService<ScimJournalWorker>();

            return services;
        }
    }
}
