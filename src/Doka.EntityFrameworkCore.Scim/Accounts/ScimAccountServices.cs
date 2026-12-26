namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Registers a versioned account projection and its explicit host integration.</summary>
[PublicAPI]
public static partial class ScimAccountServices
{
    extension(
        IServiceCollection services
    )
    {
        /// <summary>Adds account effects to all central user and membership writes for the selected tenant and
        /// target.</summary>
        public IServiceCollection AddScimAccountProjection<TContext, THost>(
            ScimAccountPolicy policy
        )
            where TContext : DbContext
            where THost : class, IScimAccountHost<TContext>
        {
            ArgumentNullException.ThrowIfNull(services);
            ArgumentNullException.ThrowIfNull(policy);
            services.TryAddScoped<THost>();

            return Register(
                services,
                policy,
                sp => sp.GetRequiredService<THost>(),
                () => CanBe<THost, IScimAccountOwnershipHost<TContext>>(services));
        }

        /// <summary>Projects into a second host context on the same connection and physical transaction as
        /// SCIM.</summary>
        public IServiceCollection AddScimSharedAccountProjection<TStore, TTarget, THost>(
            ScimAccountPolicy policy,
            Action<IServiceProvider, DbConnection, DbContextOptionsBuilder<TTarget>> configureTarget
        )
            where TStore : DbContext
            where TTarget : DbContext
            where THost : class, IScimAccountHost<TTarget>
        {
            ArgumentNullException.ThrowIfNull(services);
            ArgumentNullException.ThrowIfNull(policy);
            ArgumentNullException.ThrowIfNull(configureTarget);
            services.TryAddScoped<THost>();

            return Register(
                services,
                policy,
                sp => new SharedAccountHost<TStore, TTarget>(
                    ScimSharedTransactionMapping.CreateContextFactory(sp, configureTarget),
                    ScimSharedTransactionMapping.CreateContextFactory(sp, configureTarget, true),
                    sp.GetRequiredService<THost>()),
                () => CanBe<THost, IScimAccountOwnershipHost<TTarget>>(services));
        }

        /// <summary>Stages ordered account effects for a separate system in the same commit as the SCIM
        /// change.</summary>
        /// <remarks>The binding uses locally available authorized account identity and state. Before applying each
        /// delivery the receiver must
        /// check the current target incarnation, generation, local security state, ownership and sequencing at the
        /// target. An optional deletion
        /// or ownership transfer request requires an additional positive target-side proof before confirmation. Account
        /// recovery uses
        /// <see cref="IScimAccountDeliveryProof" /> on the receiver to verify the remote incarnation, sequence and
        /// committed effect.</remarks>
        public IServiceCollection AddScimDurableAccountProjection<TStore, TBinding, TReceiver>(
            ScimAccountPolicy policy,
            string administrationSource,
            bool releaseContributionOrigins = false,
            ScimDeliveryOptions? options = null
        )
            where TStore : DbContext
            where TBinding : class, IScimAccountBinding<TStore>
            where TReceiver : class, IScimTargetReceiver
        {
            ArgumentNullException.ThrowIfNull(services);
            ArgumentNullException.ThrowIfNull(policy);
            ArgumentException.ThrowIfNullOrWhiteSpace(administrationSource);
            var delivery = options ?? new ScimDeliveryOptions();
            delivery.Validate();
            var route = new ScimDeliveryRoute(
                policy.Tenant,
                administrationSource,
                policy.Target,
                "account-projection",
                policy.Generation,
                "AccountProjection",
                AccountProjection: true);

            services.TryAddScoped<TBinding>();
            services.TryAddScoped<TReceiver>();
            services.AddSingleton<IScimDeliveryRegistration>(new AccountDispatcher<TStore, TReceiver>(route, delivery));

            return Register(
                services,
                policy,
                sp => new DurableAccountHost<TStore>(
                    sp.GetRequiredService<TBinding>(),
                    route,
                    policy,
                    releaseContributionOrigins,
                    sp.GetRequiredService<TReceiver>() as IScimAccountDeliveryProof,
                    sp.GetService<TimeProvider>() ?? TimeProvider.System),

                // WHY: A durable projection sends the deletion or transfer to its receiver, which proves the ownership.
                static () => true);
        }
    }

    /// <summary>
    ///     Checks whether the registered host can implement a contract, without creating the host. A registration
    ///     that hides the type of the host, such as a factory for an interface, counts as able.
    /// </summary>
    private static bool CanBe<THost, TContract>(
        IServiceCollection services
    )
    {
        var descriptor = services.Last(item => item.ServiceType == typeof(THost));
        if ((descriptor.ImplementationType ?? descriptor.ImplementationInstance?.GetType()) is { } type)
        {
            return type.IsAssignableTo(typeof(TContract));
        }

        return !typeof(THost).IsSealed || typeof(THost).IsAssignableTo(typeof(TContract));
    }

    private static IServiceCollection Register<TContext>(
        IServiceCollection services,
        ScimAccountPolicy policy,
        Func<IServiceProvider, IScimAccountHost<TContext>> create,
        Func<bool> ownsAccounts
    )
        where TContext : DbContext
    {
        ScimAccountRegistrations<TContext>
            .Register(services)
            .Configure(registrations =>
            {
                registrations.Accounts.Add(policy);
                if (!ownsAccounts())
                {
                    registrations.WithoutOwnership.Add(policy);
                }
            });

        var groupRights = new ScimGroupRightIndex(policy);
        services.AddScoped(sp =>
        {
            var registrations = sp.GetRequiredService<IOptions<ScimAccountRegistrations<TContext>>>()
                .Value;

            return new ScimAccountMapping<TContext>(
                policy,
                create(sp),
                sp.GetService<TimeProvider>() ?? TimeProvider.System,
                groupRights)
            {
                ManagerAccess = sp.GetService<IScimProfileManagerAccess>(),
                Search = policy.Takeover is null
                    ? null
                    : sp.GetRequiredService<EfScimIdentitySearch<TContext>>(),
                Profile = registrations.Profiles.SingleOrDefault(profile
                    => profile.Tenant == policy.Tenant && profile.Target == policy.Target),
            };
        });

        services.AddScoped<IScimResourceMapping<TContext>>(Select);
        services.AddScoped<IScimMembershipMapping<TContext>>(Select);
        services.TryAddScoped<ScimAccountAdministration<TContext>>();
        services.AddScoped<IScimAccountOverrideMaintenance>(sp => new ScimAccountOverrideMaintenance<TContext>(
            sp.GetRequiredService<EfScimStore<TContext>>(),
            Select(sp),
            sp.GetService<TimeProvider>() ?? TimeProvider.System));

        services.AddScoped<IScimAccountDataMaintenance>(sp => new ScimAccountDataMaintenance<TContext>(
            sp.GetRequiredService<EfScimStore<TContext>>(),
            Select(sp),
            sp.GetService<TimeProvider>() ?? TimeProvider.System));

        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IScimRecoveryArea<TContext>, ScimAccountRecovery<TContext>>());

        return services;

        ScimAccountMapping<TContext> Select(
            IServiceProvider sp
        ) => sp
            .GetServices<ScimAccountMapping<TContext>>()
            .Single(mapping => mapping.Policy.Tenant == policy.Tenant && mapping.Policy.Target == policy.Target);
    }
}
