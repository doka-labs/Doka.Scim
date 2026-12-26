namespace Doka.Scim.Accounts.Integrations;

/// <summary>Runnable examples for SCIM mapping integration and custom attributes.</summary>
public static partial class DirectoryExamples
{
    /// <summary>
    ///     Validates an ordinary mapping and demonstrates rejection of an undeclared extension field before any
    ///     database connection.
    /// </summary>
    public static void CheckConfiguration()
    {
        _ = IntegrationModels.Profile;
        try
        {
            _ = IntegrationModels.BuildProfile(IntegrationModels.Extension + ":unknown");
        }
        catch (ArgumentException)
        {
            return;
        }

        throw new InvalidOperationException("The invalid extension field was accepted.");
    }

    /// <summary>Enlists a second EF context using the same physical connection and the SCIM transaction.</summary>
    public static async Task SharedAsync(
        DemoEngine engine,
        string database,
        CancellationToken cancellationToken
    )
    {
        var services = Store(engine, database);
        services.AddDbContextFactory<ApplicationDirectory>(options
            => DemoAdapter.UseApplication(options, engine, database));

        services.AddScimSharedProfileMapping<DemoStore, ApplicationDirectory, DirectoryProfile>(
            IntegrationModels.Profile,
            (_, connection, options) => DemoAdapter.UseApplication(options, engine, connection),
            async (target, scope, id, resolveCancellationToken) =>
            {
                if (scope.TenantId != AccountQuickstart.Tenant
                    || scope.SourceId != AccountQuickstart.Source)
                {
                    return null;
                }

                var entry = await IntegrationModels
                    .ResolveAsync(target, id, resolveCancellationToken)
                    .ConfigureAwait(false);

                return new ScimProfileTarget<DirectoryProfile>(entry.Profile, _ => !entry.LocalLabelOverride);
            });

        await using var host = services.BuildServiceProvider(
            new ServiceProviderOptions
            {
                ValidateScopes = true,
                ValidateOnBuild = true,
            });

        await PrepareAsync(host, false, cancellationToken)
            .ConfigureAwait(false);

        var id = await CreateUserAsync(host, "casey", " Field Team ", cancellationToken)
            .ConfigureAwait(false);

        await VerifyLabelAsync(host, id, "FIELD TEAM", cancellationToken)
            .ConfigureAwait(false);

        try
        {
            await CreateUserAsync(host, "rejected", new string('X', 33), cancellationToken)
                .ConfigureAwait(false);

            throw new InvalidOperationException("The invalid application label was accepted.");
        }
        catch (ScimProtocolException error) when (error is
            { Status: ScimHttpStatusCodes.BadRequest, ScimType: ScimErrorKeywords.InvalidValue })
        {
            await using var verify = host.CreateAsyncScope();
            if (!ScimFilterParser.TryParse("userName eq \"rejected\"", out var filter, out _))
            {
                throw new InvalidOperationException("Invalid example filter.");
            }

            var empty = await verify
                .ServiceProvider
                .GetRequiredService<IScimIdentitySearch>()
                .SearchAsync(
                    new ScimIdentitySearchRequest(
                        IntegrationModels.Subject(),
                        IntegrationModels.User,
                        filter,
                        null,
                        false,
                        1,
                        1,
                        true,
                        null,
                        (_, _) => true,
                        null),
                    cancellationToken)
                .ConfigureAwait(false);

            await using var target = await TargetAsync(host, cancellationToken)
                .ConfigureAwait(false);

            if (empty.TotalResults != 0
                || await target
                    .Entries
                    .CountAsync(cancellationToken)
                    .ConfigureAwait(false)
                != 1)
            {
                throw new InvalidOperationException("A rejected shared-context write left a durable effect.");
            }
        }
    }

    /// <summary>Commits the SCIM write before a recipient consumes the approved fields in another database.</summary>
    public static async Task OutboxAsync(
        DemoEngine engine,
        string database,
        string recipientDatabase,
        bool loseFirstAcknowledgement,
        CancellationToken cancellationToken
    )
    {
        var services = OutboxServices(engine, database, recipientDatabase, loseFirstAcknowledgement);
        await using var host = services.BuildServiceProvider(
            new ServiceProviderOptions
            {
                ValidateScopes = true,
                ValidateOnBuild = true,
            });

        await PrepareAsync(host, true, cancellationToken)
            .ConfigureAwait(false);

        var id = await CreateUserAsync(host, "casey", " Field Team ", cancellationToken)
            .ConfigureAwait(false);

        await using (var before = await TargetAsync(host, cancellationToken)
            .ConfigureAwait(false))
        {
            if (await before
                .Entries
                .AnyAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw new InvalidOperationException("Unexpected synchronous recipient effect.");
            }
        }

        async Task<ScimDeliveryProgress> DispatchAsync(
            CancellationToken dispatchCancellationToken
        )
        {
            // WHY: The local function DispatchAsync runs only inside this method, before host is disposed.
            // ReSharper disable once AccessToDisposedClosure
            await using var delivery = host.CreateAsyncScope();
            var dispatcher = delivery
                .ServiceProvider
                .GetRequiredService<IScimDeliveryRegistration>()
                .Resolve(delivery.ServiceProvider);

            return await dispatcher
                .DispatchAsync(dispatchCancellationToken)
                .ConfigureAwait(false);
        }

        var outcome = await DispatchAsync(cancellationToken)
            .ConfigureAwait(false);

        if (loseFirstAcknowledgement)
        {
            if (outcome != ScimDeliveryProgress.Retrying)
            {
                throw new InvalidOperationException("Expected retry after the lost acknowledgement.");
            }

            await VerifyLabelAsync(host, id, "FIELD TEAM", cancellationToken)
                .ConfigureAwait(false);

            var until = TimeProvider.System.GetTimestamp();
            do
            {
                await Task
                    .Delay(TimeSpan.FromMilliseconds(100), cancellationToken)
                    .ConfigureAwait(false);

                outcome = await DispatchAsync(cancellationToken)
                    .ConfigureAwait(false);
            } while (outcome == ScimDeliveryProgress.Idle
                && TimeProvider.System.GetElapsedTime(until) < TimeSpan.FromSeconds(15));
        }

        if (outcome != ScimDeliveryProgress.Confirmed)
        {
            throw new InvalidOperationException("Expected confirmed directory delivery: " + outcome);
        }

        await VerifyLabelAsync(host, id, "FIELD TEAM", cancellationToken)
            .ConfigureAwait(false);
    }

    private static ServiceCollection OutboxServices(
        DemoEngine engine,
        string database,
        string recipientDatabase,
        bool loseFirstAcknowledgement
    )
    {
        var services = Store(engine, database);
        services.AddDbContextFactory<ApplicationDirectory>(options
            => DemoAdapter.UseApplication(options, engine, recipientDatabase));

        services.AddScoped<IScimFencedTargetProjection<ApplicationDirectory>, DirectoryReceiver>();
        services.AddScoped<EfScimFencedTarget<ApplicationDirectory>>();
        services.AddSingleton(new DemoTransportState(loseFirstAcknowledgement));
        services.AddScimTargetDelivery<DemoStore, DirectoryTransport>(
            new ScimDeliveryProfile(
                AccountQuickstart.Tenant,
                AccountQuickstart.Source,
                IntegrationModels.Recipient,
                IntegrationModels.Mapping,
                1,
                IntegrationModels.User,
                [new ScimFilterPath(IntegrationModels.Extension, IntegrationModels.LocalLabel, null)]));

        return services;
    }

    private static ServiceCollection Store(
        DemoEngine engine,
        string database
    )
    {
        var services = new ServiceCollection();
        services.AddDbContext<DemoStore>(options => DemoAdapter.UseStore(options, engine, database, "Demo_"));
        services.AddScimResourceStore<DemoStore>();

        return services;
    }

    private static async Task PrepareAsync(
        ServiceProvider host,
        bool independent,
        CancellationToken cancellationToken
    )
    {
        await using var setup = host.CreateAsyncScope();
        await using var target = await TargetAsync(host, cancellationToken)
            .ConfigureAwait(false);

        await IntegrationModels
            .CreateTablesAsync(setup.ServiceProvider.GetRequiredService<DemoStore>(), true, cancellationToken)
            .ConfigureAwait(false);

        await IntegrationModels
            .CreateTablesAsync(target, independent, cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task<string> CreateUserAsync(
        ServiceProvider host,
        string login,
        string label,
        CancellationToken cancellationToken
    )
    {
        await using var operation = host.CreateAsyncScope();
        var service = operation.ServiceProvider.GetRequiredService<IScimResourceService>();
        var resource = new JsonObject
        {
            ["schemas"] = new JsonArray(IntegrationModels.User.BaseSchema.Id, IntegrationModels.Extension),
            ["userName"] = login,
            [IntegrationModels.Extension] = new JsonObject { [IntegrationModels.LocalLabel] = label },
        };

        var user = await service
            .CreateAsync(
                IntegrationModels.Subject(),
                IntegrationModels.User,
                ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(resource), IntegrationModels.User),
                cancellationToken)
            .ConfigureAwait(false);

        return user
                .Resource
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The created user has no id.");
    }

    private static Task<ApplicationDirectory> TargetAsync(
        IServiceProvider host,
        CancellationToken cancellationToken
    ) => host
        .GetRequiredService<IDbContextFactory<ApplicationDirectory>>()
        .CreateDbContextAsync(cancellationToken);

    private static async Task VerifyLabelAsync(
        IServiceProvider host,
        string id,
        string expected,
        CancellationToken cancellationToken
    )
    {
        await using var target = await TargetAsync(host, cancellationToken)
            .ConfigureAwait(false);

        var entry = await target
            .Entries
            .AsNoTracking()
            .SingleAsync(row => row.Subject == id, cancellationToken)
            .ConfigureAwait(false);

        if (entry.Profile.Label != expected)
        {
            throw new InvalidOperationException("The approved profile value was not applied.");
        }
    }
}
