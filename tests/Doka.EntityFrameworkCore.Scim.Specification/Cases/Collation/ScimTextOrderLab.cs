using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Doka.Scim.Protocol.Bulk;
using Doka.Scim.Protocol.Events;
using Doka.Scim.Protocol.Patch;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>One database that hosts of either text order open; every host shares the internal EF services.</summary>
internal sealed class ScimTextOrderLab : IAsyncDisposable
{
    private readonly ScimAdapterHost _host;
    private readonly List<Host> _hosts = [];

    private ScimTextOrderLab(
        ScimAdapterHost host
    )
    {
        _host = host;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var host in _hosts)
        {
            await host.DisposeAsync();
        }

        await _host.DisposeAsync();
    }

    internal static async Task<ScimTextOrderLab> StartAsync(
        ScimTestDatabase database,
        CancellationToken cancellationToken
    ) => new(await ScimAdapterHost.StartAsync(database, cancellationToken));

    /// <summary>Starts a lab whose hosts repeat a unit that failed with a transient error.</summary>
    internal static async Task<ScimTextOrderLab> StartRetryingAsync(
        ScimTestDatabase database,
        CancellationToken cancellationToken
    ) => new(
        await ScimAdapterHost.StartAsync(
            database,
            services => services.AddScoped<IExecutionStrategyFactory, ScimRetryingExecutionStrategyFactory>(),
            _ => { },
            cancellationToken));

    /// <summary>Opens a host of the given order.</summary>
    internal Host Open(
        ScimTextOrder order,
        params IInterceptor[] interceptors
    ) => Open(order, null, interceptors);

    /// <summary>Opens a host of the given order that hands its changes to a publication preparer.</summary>
    internal Host Open(
        ScimTextOrder order,
        IScimPublicationPreparer? publisher,
        params IInterceptor[] interceptors
    )
    {
        var services = new ServiceCollection();
        services.AddDbContext<ScimAdapterContext>(builder =>
        {
            _host.ConfigureFixture(builder);
            builder
                .UseScimTextOrder(order)
                .AddInterceptors(interceptors);
        });

        services.AddSingleton<IDataProtectionProvider>(new ScimRetainedKeyRing());
        services.AddScimResourceStore<ScimAdapterContext>();
        if (publisher is not null)
        {
            services.AddSingleton(publisher);
        }

        ScimHostAllocation.Configure(services);
        var host = new Host(services.BuildServiceProvider());
        _hosts.Add(host);

        return host;
    }

    internal sealed class Host : IAsyncDisposable
    {
        private readonly ServiceProvider _provider;
        private readonly AsyncServiceScope _scope;

        internal Host(
            ServiceProvider provider
        )
        {
            _provider = provider;
            _scope = provider.CreateAsyncScope();
            Db = _scope.ServiceProvider.GetRequiredService<ScimAdapterContext>();
            Store = _scope.ServiceProvider.GetRequiredService<EfScimStore<ScimAdapterContext>>();
            Search = new EfScimIdentitySearch<ScimAdapterContext>(Db, new ScimUserNamePreparation());
        }

        internal ScimAdapterContext Db { get; }

        internal EfScimStore<ScimAdapterContext> Store { get; }

        private EfScimIdentitySearch<ScimAdapterContext> Search { get; }

        public async ValueTask DisposeAsync()
        {
            await _scope.DisposeAsync();
            await _provider.DisposeAsync();
        }

        /// <summary>Creates one label per code; an ASCII code is also its ID.</summary>
        internal async Task CreateLabelsAsync(
            CancellationToken cancellationToken
        )
        {
            foreach (var code in ScimTextOrderValues.Codes)
            {
                await CreateLabelAsync(code, cancellationToken);
            }
        }

        internal Task CreateLabelAsync(
            string code,
            CancellationToken cancellationToken
        ) => CreateAsync(
            ScimTextOrderValues.Label,
            code switch
            {
                ScimTextOrderValues.Wide => "wide",
                ScimTextOrderValues.Supplementary => "supplementary",
                _ => code,
            },
            new
            {
                schemas = new[] { ScimTextOrderValues.Label.BaseSchema.Id },
                externalId = code,
                code,
                note = code,
                link = "https://links.example/" + Uri.EscapeDataString(code),
            },
            cancellationToken);

        /// <summary>Creates one label with a generated ID on the path that repeats a rolled-back create.</summary>
        internal Task<ScimResourceSnapshot> CreateRepeatedlyAsync(
            string code,
            CancellationToken cancellationToken
        )
        {
            var type = ScimTextOrderValues.Label;

            return Store.CreateAsync(
                ScimTextOrderValues.Scope,
                type,
                ScimResourceInputValidator.Parse(
                    JsonSerializer.SerializeToUtf8Bytes(
                        new
                        {
                            schemas = new[] { type.BaseSchema.Id },
                            code,
                        }),
                    type),
                cancellationToken);
        }

        /// <summary>Creates two people whose IDs and types differ only in case, each in a group of its own.</summary>
        internal async Task CreateGroupsAsync(
            CancellationToken cancellationToken
        )
        {
            ScimResourceTypeDefinition[] people =
            [
                ScimMembershipValues.MemberTypeLab.Upper,
                ScimMembershipValues.MemberTypeLab.Lower,
            ];

            foreach (var type in people)
            {
                await CreateAsync(
                    type,
                    type.Name + "-1",
                    new
                    {
                        schemas = new[] { type.BaseSchema.Id },
                        userName = type.Endpoint.Trim('/'),
                    },
                    cancellationToken);

                await CreateAsync(
                    ScimTextOrderValues.Group,
                    "of-" + type.Name,
                    new
                    {
                        schemas = new[] { ScimTextOrderValues.Group.BaseSchema.Id },
                        displayName = "Group",
                        members = new[]
                        {
                            new
                            {
                                value = type.Name + "-1",
                                type = type.Name,
                            },
                        },
                    },
                    cancellationToken);
            }
        }

        /// <summary>Applies one operation to the group of the upper-case person.</summary>
        internal Task<ScimResourceSnapshot> PatchGroupAsync(
            object operation,
            CancellationToken cancellationToken
        ) => Store.PatchAsync(
            ScimTextOrderValues.Scope,
            ScimTextOrderValues.Group,
            "of-Badge",
            ScimPatchParser.Parse(
                JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        schemas = new[] { ScimMessageUris.PatchOp },
                        Operations = new[] { operation },
                    }),
                ScimTextOrderValues.Group),
            null,
            cancellationToken);

        internal async Task<string[]> FindAsync(
            ScimIdentitySearchRequest request,
            CancellationToken cancellationToken
        ) => (await Search.SearchAsync(request, cancellationToken))
            .Resources
            .Select(resource => resource.Id switch
            {
                "wide" => ScimTextOrderValues.Wide,
                "supplementary" => ScimTextOrderValues.Supplementary,
                _ => resource.Id,
            })

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        internal Task<ScimIdentityPage> SearchAsync(
            ScimIdentitySearchRequest request,
            CancellationToken cancellationToken
        ) => Search.SearchAsync(request, cancellationToken);

        internal Task<long> RebuildAsync(
            CancellationToken cancellationToken
        ) => Store.RebuildTextOrderAsync(ScimTextOrderValues.Catalog, cancellationToken);

        /// <summary>Asserts that every stored ID key follows the given order.</summary>
        internal async Task AssertIdKeysAsync(
            ScimTextOrder order,
            CancellationToken cancellationToken
        )
        {
            var rows = await Db
                .Set<ScimResourceRecord>()
                .AsNoTracking()
                .Select(row => new
                {
                    row.Id,
                    row.IdSort,
                })
                .ToListAsync(cancellationToken);

            Assert.NotEmpty(rows);
            Assert.All(
                rows,
                row => Assert.Equal(Convert.ToHexString(ScimStringComparison.GetSortKey(row.Id, order)), row.IdSort));
        }

        /// <summary>Reads every stored order key together with the row it belongs to.</summary>
        internal async Task<string[]> ReadKeysAsync(
            CancellationToken cancellationToken
        )
        {
            var resources = await Db
                .Set<ScimResourceRecord>()
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            var attributes = await Db
                .Set<ScimAttributeRecord>()
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            var members = await Db
                .Set<ScimGroupMemberRecord>()
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            return resources
                .Select(row => string.Join(
                    '|',
                    row.StorageKey,
                    row.IdSort,
                    row.IdBucket,
                    row.IdOrderPrefix,
                    row.ExternalSort,
                    row.ExternalBucket,
                    row.MembershipPathBucket,
                    row.MembershipValueSort,
                    row.DisplaySort))
                .Concat(
                    attributes.Select(row => string.Join(
                        '|',
                        row.StorageKey,
                        row.NodeNumber,
                        row.ScalarSortKey,
                        row.ScalarSortBucket)))
                .Concat(
                    members.Select(row => string.Join(
                        '|',
                        row.GroupKey,
                        row.ExactTypeSort,
                        row.ExactTypeBucket,
                        row.TypeSort)))
                .Order(StringComparer.Ordinal)

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();
        }

        private Task<IReadOnlyList<ScimResourceSnapshot>> CreateAsync(
            ScimResourceTypeDefinition type,
            string id,
            object body,
            CancellationToken cancellationToken
        ) => Store.CreateCycleAsync(
            [
                new ScimBulkCreate(
                    id,
                    ScimTextOrderValues.Scope,
                    type,
                    ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(body), type)),
            ],
            cancellationToken);
    }
}
