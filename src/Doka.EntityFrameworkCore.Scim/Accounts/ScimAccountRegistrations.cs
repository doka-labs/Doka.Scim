namespace Doka.EntityFrameworkCore.Scim;

internal sealed class ScimAccountRegistrations<TContext>
    where TContext : DbContext
{
    internal List<ScimAccountPolicy> Accounts { get; } = [];
    internal List<IScimManagedProfile<TContext>> Profiles { get; } = [];

    /// <summary>Gets the policies whose host cannot delete an owned account or take over withdrawn rights.</summary>
    internal List<ScimAccountPolicy> WithoutOwnership { get; } = [];

    internal static OptionsBuilder<ScimAccountRegistrations<TContext>> Register(
        IServiceCollection services
    )
    {
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<ScimAccountRegistrations<TContext>>, Validator>());

        return services
            .AddOptions<ScimAccountRegistrations<TContext>>()
            .ValidateOnStart();
    }

    /// <summary>
    ///     Reports a tenant that reaches the accounts of one target through more than one policy, and group mappings
    ///     or takeover inventories in tenants the policy does not cover.
    /// </summary>
    private static IEnumerable<string> LinkErrors(
        List<ScimAccountPolicy> accounts
    )
    {
        foreach (var target in accounts.GroupBy(account => account.Target, StringComparer.Ordinal))
        {
            // WHY: Two registrations of one home tenant are already reported as duplicate projections.
            foreach (var tenant in target
                .SelectMany(account => account
                    .LinkedTenants
                    .Add(account.Tenant)
                    .Select(tenant => (Tenant: tenant, Home: account.Tenant)))
                .GroupBy(item => item.Tenant, StringComparer.Ordinal)
                .Where(group => group
                        .Select(item => item.Home)
                        .Distinct(StringComparer.Ordinal)
                        .Count()
                    > 1))
            {
                yield return $"Tenant '{tenant.Key}' links to target '{target.Key}' through more than one account "
                    + $"projection of {typeof(TContext).FullName}. Register the tenant in one projection.";
            }
        }

        foreach (var account in accounts)
        {
            var at = $"{typeof(TContext).FullName}, tenant '{account.Tenant}', target '{account.Target}'";
            if (account.Rights.Any(rule => !account.Covers(account.TenantOf(rule))))
            {
                yield return $"A group mapping names a tenant outside the account projection ({at}). Add the "
                    + "tenant to LinkedTenants.";
            }

            if (account.Takeover?.Inventories.Any(inventory => !account.Covers(inventory.Tenant)) == true)
            {
                yield return $"A takeover inventory names a tenant outside the account projection ({at}). Add the "
                    + "tenant to LinkedTenants.";
            }
        }
    }

    /// <summary>Reports each ownership setting of a policy whose host does not implement the contract for it.</summary>
    private static IEnumerable<string> OwnershipErrors(
        List<ScimAccountPolicy> accounts
    )
    {
        foreach (var account in accounts)
        {
            string?[] selected =
            [
                account.DeleteOwnedAccountOnLastSource
                    ? nameof(ScimAccountPolicy.DeleteOwnedAccountOnLastSource)
                    : null,
                account.TransferWithdrawnRightsOnDetach
                    ? nameof(ScimAccountPolicy.TransferWithdrawnRightsOnDetach)
                    : null,
            ];

            foreach (var setting in selected.OfType<string>())
            {
                yield return $"{setting} needs an account host that implements IScimAccountOwnershipHost "
                    + $"({typeof(TContext).FullName}, tenant '{account.Tenant}', target '{account.Target}'). "
                    + "Implement it or leave the setting off.";
            }
        }
    }

    private sealed class Validator : IValidateOptions<ScimAccountRegistrations<TContext>>
    {
        public ValidateOptionsResult Validate(
            string? name,
            ScimAccountRegistrations<TContext> options
        )
        {
            var accounts = options.Accounts.ToLookup(account => (account.Tenant, account.Target));
            var profiles = options.Profiles.ToLookup(profile => (profile.Tenant, profile.Target));
            List<string> errors = [];
            foreach (var key in accounts
                .Select(group => group.Key)
                .Union(profiles.Select(group => group.Key)))
            {
                var policy = accounts[key]
                    .ToArray();

                var mapped = profiles[key]
                    .ToArray();

                var at = $"{typeof(TContext).FullName}, tenant '{key.Tenant}', target '{key.Target}'";
                if (policy.Length == 0)
                {
                    errors.Add(
                        $"Missing account projection for managed profile '{mapped[0].MappingId}' ({at}). Register "
                        + "its matching account projection.");
                }
                else if (policy.Length > 1)
                {
                    errors.Add(
                        $"Duplicate account projections ({at}). Register exactly one "
                        + "account integration for this target.");
                }

                if (mapped.Length > 1)
                {
                    var mappingIds = string.Join(", ", mapped.Select(profile => profile.MappingId));
                    errors.Add(
                        $"Duplicate profile registrations ({at}): {mappingIds}. Register one managed profile for this "
                        + "target.");
                }

                if (policy.Length == 1
                    && mapped.Length == 1
                    && policy[0].Generation != mapped[0].Generation)
                {
                    errors.Add(
                        $"Managed profile '{mapped[0].MappingId}' generation {mapped[0].Generation} differs from "
                        + $"account projection generation {policy[0].Generation} ({at}). "
                        + "Register matching generations.");
                }
            }

            errors.AddRange(LinkErrors(options.Accounts));
            errors.AddRange(OwnershipErrors(options.WithoutOwnership));

            return errors.Count == 0
                ? ValidateOptionsResult.Success
                : ValidateOptionsResult.Fail(errors);
        }
    }
}
