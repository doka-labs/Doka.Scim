namespace Doka.AspNetCore.Scim.Search;

/// <summary>Registers a validated temporal search policy with the ASP.NET Core SCIM host.</summary>
[PublicAPI]
public static class ScimSearchRateHosting
{
    /// <param name="services">The service collection of the host.</param>
    extension(
        IServiceCollection services
    )
    {
        /// <summary>Validates trusted rate settings before the host begins accepting search requests.</summary>
        public IServiceCollection AddScimSearchRate(
            ScimSearchRateOptions options
        )
        {
            ArgumentNullException.ThrowIfNull(services);
            ArgumentNullException.ThrowIfNull(options);
            options.Validate();
            services.AddSingleton(options);
            services.AddScoped<IScimPasswordCandidateAdmission>(provider => new ScimPasswordCandidateAdmission(
                provider,
                ScimSearchLogCategory.Logger(provider, typeof(ScimPasswordCandidateAdmission))));

            return services;
        }
    }
}
