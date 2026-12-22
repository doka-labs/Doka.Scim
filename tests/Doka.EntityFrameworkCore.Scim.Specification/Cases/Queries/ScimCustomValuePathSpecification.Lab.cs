using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimCustomValuePathSpecification<TServer>
{
    /// <summary>
    /// Users with multi-valued complex jobs of an extension, searched by a reader that may not read the internal code
    /// and the primary flag of a job. Roles name the users in theory data.
    /// </summary>
    private sealed class JobsLab : IAsyncDisposable
    {
        private readonly CancellationToken _cancellationToken;

        private readonly ScimAdapterHost _host;

        private JobsLab(
            ScimAdapterHost host,
            CancellationToken cancellationToken
        )
        {
            _host = host;
            _cancellationToken = cancellationToken;
            Db = host.CreateSearchContext(Observer);
            var names = new ScimUserNamePreparation();
            Store = new EfScimStore<ScimSearchContext>(Db, names, TimeProvider.System, []);
            Search = new EfScimIdentitySearch<ScimSearchContext>(Db, names);
        }

        internal ScimQueryObserver Observer { get; } = new();

        internal ScimSearchContext Db { get; }

        internal EfScimStore<ScimSearchContext> Store { get; }

        internal EfScimIdentitySearch<ScimSearchContext> Search { get; }

        internal Dictionary<string, string> Ids { get; } = new(StringComparer.Ordinal);

        /// <summary>Gets the request sorted by the team of the jobs over the reordered and the matched user.</summary>
        internal ScimIdentitySearchRequest Sort => Request(ScimCustomValuePathValues.JobsLab.SortingScope, null, 1) with
        {
            SortBy = ScimCustomValuePathValues.JobsLab.Schema.Id + ":jobs.team",
            AllowedIds = [Ids["matched"], Ids["visible-second"]],
        };

        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            await _host.DisposeAsync();
        }

        /// <summary>Starts the lab with the users of the job filter cases.</summary>
        internal static async Task<JobsLab> StartAsync(
            ScimTestDatabase database,
            CancellationToken cancellationToken
        )
        {
            var lab = new JobsLab(await ScimAdapterHost.StartAsync(database, cancellationToken), cancellationToken);
            await lab.AddAsync(
                ScimCustomValuePathValues.JobsLab.CurrentScope,
                "matched",
                """[{"team":"Core","level":4,"regions":["East","West"],"internalCode":"private"}]""");

            await lab.AddAsync(
                ScimCustomValuePathValues.JobsLab.CurrentScope,
                "split",
                """[{"team":"Core","level":1,"regions":["East"]},{"team":"Other","level":4,"regions":["West"]}]""");

            await lab.AddAsync(
                ScimCustomValuePathValues.JobsLab.CurrentScope,
                "private-only",
                """[{"internalCode":"private"}]""");

            await lab.AddAsync(
                new ScimProvisioningScope(ScimCustomValuePathValues.JobsLab.CurrentScope.TenantId, "other", "client"),
                "foreign-source",
                """[{"team":"Core","level":4,"regions":["East","West"]}]""");

            await lab.AddAsync(
                new ScimProvisioningScope("other", ScimCustomValuePathValues.JobsLab.CurrentScope.SourceId, "client"),
                "foreign-tenant",
                """[{"team":"Core","level":4,"regions":["East","West"]}]""");

            lab.Db.ChangeTracker.Clear();

            return lab;
        }

        /// <summary>
        ///     Adds a user whose primary job comes first and whose second job only carries the hidden code.
        /// </summary>
        internal Task ArrangeReorderedAsync() => AddAsync(
            ScimCustomValuePathValues.JobsLab.CurrentScope,
            "visible-second",
            """[{"primary":true,"team":"Alpha"},{"internalCode":"private"}]""");

        /// <summary>Adds a user whose only job carries the primary flag.</summary>
        internal Task ArrangePrimaryOnlyAsync() => AddAsync(
            ScimCustomValuePathValues.JobsLab.CurrentScope,
            "primary-only",
            """[{"primary":true,"team":"Lead"}]""");

        /// <summary>Adds the users of the missing-level cases.</summary>
        internal async Task ArrangeSupportAsync()
        {
            await AddAsync(
                ScimCustomValuePathValues.JobsLab.CurrentScope,
                "support",
                """[{"team":"Support"},{"team":"Support","level":0},"""
                + """{"team":"Other"},{"team":"Support","level":null}]""");

            await AddAsync(
                ScimCustomValuePathValues.JobsLab.CurrentScope,
                "assigned-support",
                """[{"team":"Support","level":2},{"team":"Other","level":null}]""");
        }

        private static ScimProvisioningScope ScopeOf(
            string name
        ) => ScimCustomValuePathValues.JobsLab.Scopes[name];

        internal static ScimFilter Parse(
            string text
        ) => ScimFilterParser.TryParse(text, out var filter, out _)
            ? filter
            : throw new InvalidOperationException("The filter of the case does not parse.");

        internal string[] IdsOf(
            string roles
        ) => roles
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(role => Ids[role])
            .Order(StringComparer.Ordinal)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        /// <summary>Searches the extension with a filter relative to the jobs schema.</summary>
        internal Task<ScimIdentityPage> FindAsync(
            string scope,
            string expression,
            int size
        ) => Search.SearchAsync(
            Request(ScopeOf(scope), Parse(ScimCustomValuePathValues.JobsLab.Schema.Id + ":" + expression), size),
            _cancellationToken);

        internal static ScimIdentitySearchRequest Request(
            ScimProvisioningScope scope,
            ScimFilter? filter,
            int size
        ) => new(
            scope,
            ScimCustomValuePathValues.JobsLab.Type,
            filter,
            null,
            false,
            1,
            size,
            true,
            null,
            (_, _) => true,
            null,
            CanReadSchema: _ => true);

        internal Task<ScimResourceSnapshot> PatchAsync(
            string path,
            string op,
            object value
        ) => Store.PatchAsync(
            ScimCustomValuePathValues.JobsLab.CurrentScope,
            ScimCustomValuePathValues.JobsLab.Type,
            Ids["support"],
            ScimPatchParser.Parse(
                JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        schemas = new[] { ScimMessageUris.PatchOp },
                        Operations = new[]
                        {
                            new
                            {
                                op,
                                path = ScimCustomValuePathValues.JobsLab.Schema.Id + ":" + path,
                                value,
                            },
                        },
                    }),
                ScimCustomValuePathValues.JobsLab.Type),
            null,
            _cancellationToken);

        internal static JsonElement Jobs(
            JsonElement resource
        ) => resource
            .GetProperty(ScimCustomValuePathValues.JobsLab.Schema.Id)
            .GetProperty("jobs");

        private async Task AddAsync(
            ScimProvisioningScope scope,
            string login,
            string jobsJson
        )
        {
            var data = new Dictionary<string, object>
            {
                ["schemas"] =
                    new[]
                    {
                        ScimCustomValuePathValues.JobsLab.Type.BaseSchema.Id,
                        ScimCustomValuePathValues.JobsLab.Schema.Id,
                    },
                ["userName"] = login,
                [ScimCustomValuePathValues.JobsLab.Schema.Id] =
                    new { jobs = JsonSerializer.Deserialize<JsonElement>(jobsJson) },
            };

            var input = ScimResourceInputValidator.Parse(
                JsonSerializer.SerializeToUtf8Bytes(data),
                ScimCustomValuePathValues.JobsLab.Type);

            var created = await Store.CreateAsync(
                scope,
                ScimCustomValuePathValues.JobsLab.Type,
                input,
                _cancellationToken);

            Ids[login] = created
                    .Resource
                    .GetProperty("id")
                    .GetString()
                ?? throw new InvalidOperationException("The created user has no id.");
        }
    }
}
