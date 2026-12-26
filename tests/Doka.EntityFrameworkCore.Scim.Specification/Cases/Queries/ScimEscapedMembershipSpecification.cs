namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Membership references below percent-encoded endpoints: the database search agrees with the filter evaluator and
/// sorts and pages in the database.
/// </summary>
public abstract class ScimEscapedMembershipSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string Wire = "wire";
    private const string Canonical = "canonical";
    private const string RawEscape = "raw";
    private const string UpperColon = "%3A";

    protected ScimEscapedMembershipSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines(ScimEscapedMembershipValues.Members, "/Staff%3APeople/")]
    [DatabaseLines(ScimEscapedMembershipValues.Groups, "/%54eams%3aUnits/")]
    public async Task GetAsync_ReferenceBelowAnEscapedEndpoint_NormalizesOnlyTheValueOfTheClient(
        int databaseLevel,
        int efLevel,
        string field,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await EscapedLab.StartAsync(database, cancellationToken);

        // Act
        var stored = await lab.ReadAsync(field, 0, cancellationToken);

        // Assert
        Assert.Contains(expected, EscapedLab.Reference(stored, field), StringComparison.Ordinal);
    }

    [Theory]
    [DatabaseLines(ScimEscapedMembershipValues.Members, "eq", Wire)]
    [DatabaseLines(ScimEscapedMembershipValues.Members, "eq", Canonical)]
    [DatabaseLines(ScimEscapedMembershipValues.Members, "co", RawEscape)]
    [DatabaseLines(ScimEscapedMembershipValues.Members, "co", UpperColon)]
    [DatabaseLines(ScimEscapedMembershipValues.Members, "lt", Wire)]
    [DatabaseLines(ScimEscapedMembershipValues.Members, "gt", Wire)]
    [DatabaseLines(ScimEscapedMembershipValues.Groups, "eq", Wire)]
    [DatabaseLines(ScimEscapedMembershipValues.Groups, "eq", Canonical)]
    [DatabaseLines(ScimEscapedMembershipValues.Groups, "co", RawEscape)]
    [DatabaseLines(ScimEscapedMembershipValues.Groups, "co", UpperColon)]
    [DatabaseLines(ScimEscapedMembershipValues.Groups, "lt", Wire)]
    [DatabaseLines(ScimEscapedMembershipValues.Groups, "gt", Wire)]
    public async Task SearchAsync_EscapedReferenceFilter_SelectsWhatTheFilterEvaluatorSelects(
        int databaseLevel,
        int efLevel,
        string field,
        string op,
        string argument
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await EscapedLab.StartAsync(database, cancellationToken);
        var rows = await lab.ReadAllAsync(field, cancellationToken);
        var filter = EscapedLab.Filter(field, op, argument, rows);

        // Act
        var result = await lab.Search.SearchAsync(EscapedLab.Query(field) with { Filter = filter }, cancellationToken);

        // Assert
        var expected = lab.Evaluate(field, filter, rows);
        Assert.Equal(
            expected,
            result
                .Resources
                .Select(item => item.Id)
                .Order(StringComparer.Ordinal)
                .ToArray());

        Assert.Equal(expected.Length, result.TotalResults);
    }

    [Theory]
    [DatabaseLines(ScimEscapedMembershipValues.Members, "ScimGroupMembers")]
    [DatabaseLines(ScimEscapedMembershipValues.Groups, "ScimGroupAffiliations")]
    public async Task SearchAsync_EscapedReferenceFilter_CountsThroughTheMembershipTable(
        int databaseLevel,
        int efLevel,
        string field,
        string table
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await EscapedLab.StartAsync(database, cancellationToken);
        var rows = await lab.ReadAllAsync(field, cancellationToken);
        var filter = EscapedLab.Filter(field, "eq", Wire, rows);
        lab.Observer.Reads.Clear();

        // Act
        await lab.Search.SearchAsync(EscapedLab.Query(field) with { Filter = filter }, cancellationToken);

        // Assert
        Assert.Contains(
            lab.Observer.Reads,
            sql => sql.Contains("COUNT", StringComparison.OrdinalIgnoreCase)
                && sql.Contains(table, StringComparison.Ordinal));
    }

    [Theory]
    [DatabaseLines(ScimEscapedMembershipValues.Members, false)]
    [DatabaseLines(ScimEscapedMembershipValues.Members, true)]
    [DatabaseLines(ScimEscapedMembershipValues.Groups, false)]
    [DatabaseLines(ScimEscapedMembershipValues.Groups, true)]
    public async Task SearchAsync_FirstPageSortedByAnEscapedReference_ReturnsTheFirstOwnerInOrder(
        int databaseLevel,
        int efLevel,
        string field,
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await EscapedLab.StartAsync(database, cancellationToken);
        var wanted = lab
            .Ordered(field, await lab.ReadAllAsync(field, cancellationToken))[descending];

        // Act
        var page = await lab.Search.SearchAsync(EscapedLab.SortedPage(field, descending), cancellationToken);

        // Assert
        Assert.Equal(
            wanted[0],
            Assert.Single(page.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines(ScimEscapedMembershipValues.Members, false)]
    [DatabaseLines(ScimEscapedMembershipValues.Members, true)]
    [DatabaseLines(ScimEscapedMembershipValues.Groups, false)]
    [DatabaseLines(ScimEscapedMembershipValues.Groups, true)]
    public async Task SearchAsync_SecondPageSortedByAnEscapedReference_ReturnsTheOtherOwner(
        int databaseLevel,
        int efLevel,
        string field,
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await EscapedLab.StartAsync(database, cancellationToken);
        var wanted = lab
            .Ordered(field, await lab.ReadAllAsync(field, cancellationToken))[descending];

        var request = EscapedLab.SortedPage(field, descending);
        var first = await lab.Search.SearchAsync(request, cancellationToken);
        var next = first.Next ?? throw new InvalidOperationException("The first page has no next position.");

        // Act
        var page = await lab.Search.SearchAsync(request with { After = next }, cancellationToken);

        // Assert
        Assert.Equal(
            wanted[1],
            Assert.Single(page.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines(ScimEscapedMembershipValues.Members, "ScimGroupMembers")]
    [DatabaseLines(ScimEscapedMembershipValues.Groups, "ScimGroupAffiliations")]
    public async Task SearchAsync_PageSortedByAnEscapedReference_SortsAndLimitsInTheDatabase(
        int databaseLevel,
        int efLevel,
        string field,
        string table
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await EscapedLab.StartAsync(database, cancellationToken);
        lab.Observer.Reads.Clear();

        // Act
        await lab.Search.SearchAsync(EscapedLab.SortedPage(field, false), cancellationToken);

        // Assert
        Assert.Contains(
            lab.Observer.Reads,
            sql => sql.Contains("ORDER BY", StringComparison.OrdinalIgnoreCase)
                && sql.Contains(table, StringComparison.Ordinal)
                && (sql.Contains("LIMIT", StringComparison.OrdinalIgnoreCase)
                    || sql.Contains("FETCH NEXT", StringComparison.OrdinalIgnoreCase)
                    || sql.Contains("TOP(", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// Two users below <c>/v2/%53taff%3aPeople</c>, each the member of a group below <c>/v2/%54eams%3aUnits</c>
    /// with an absolute, escaped member address.
    /// </summary>
    private sealed class EscapedLab : IAsyncDisposable
    {
        private readonly ScimSearchContext _db;

        private readonly ScimFilterEvaluator _evaluator = new(
            serviceBase: ScimEscapedMembershipValues.EscapedLab.Root,
            referenceTypes:
            [ScimEscapedMembershipValues.EscapedLab.Staff, ScimEscapedMembershipValues.EscapedLab.Teams]);

        private readonly ScimAdapterHost _host;

        private readonly Dictionary<string, List<string>> _ids = new(StringComparer.Ordinal)
        {
            [ScimEscapedMembershipValues.Members] = [],
            [ScimEscapedMembershipValues.Groups] = [],
        };

        private readonly EfScimStore<ScimSearchContext> _store;

        private EscapedLab(
            ScimAdapterHost host
        )
        {
            _host = host;
            _db = host.CreateSearchContext(Observer);
            var preparation = new ScimUserNamePreparation();
            _store = new EfScimStore<ScimSearchContext>(_db, preparation, TimeProvider.System, []);
            Search = new EfScimIdentitySearch<ScimSearchContext>(_db, preparation);
        }

        internal ScimQueryObserver Observer { get; } = new();

        internal EfScimIdentitySearch<ScimSearchContext> Search { get; }

        public async ValueTask DisposeAsync()
        {
            await _db.DisposeAsync();
            await _host.DisposeAsync();
        }

        internal static async Task<EscapedLab> StartAsync(
            ScimTestDatabase database,
            CancellationToken cancellationToken
        )
        {
            var lab = new EscapedLab(await ScimAdapterHost.StartAsync(database, cancellationToken));
            foreach (var name in new[] { "zebra", "alpha" })
            {
                await lab.CreatePairAsync(name, cancellationToken);
            }

            return lab;
        }

        internal static string Reference(
            ScimResourceSnapshot row,
            string field
        ) => row
                .Resource
                .GetProperty(field)[0]
                .GetProperty("$ref")
                .GetString()
            ?? throw new InvalidOperationException("The reference of the case has no value.");

        internal async Task<ScimResourceSnapshot> ReadAsync(
            string field,
            int index,
            CancellationToken cancellationToken
        ) => await _store.GetAsync(
                ScimEscapedMembershipValues.EscapedLab.Scope,
                ScimEscapedMembershipValues.EscapedLab.Types[field],
                _ids[field][index],
                cancellationToken)
            ?? throw new InvalidOperationException("The owner of the case is missing.");

        internal async Task<ScimResourceSnapshot[]> ReadAllAsync(
            string field,
            CancellationToken cancellationToken
        ) => [await ReadAsync(field, 0, cancellationToken), await ReadAsync(field, 1, cancellationToken)];

        internal static ScimIdentitySearchRequest Query(
            string field
        ) => new(
            ScimEscapedMembershipValues.EscapedLab.Scope,
            ScimEscapedMembershipValues.EscapedLab.Types[field],
            null,
            null,
            false,
            1,
            10,
            true,
            null,
            (_, _) => true,
            null);

        internal static ScimIdentitySearchRequest SortedPage(
            string field,
            bool descending
        ) => Query(field) with
        {
            SortBy = field + ".$ref",
            Descending = descending,
            Count = 1,
        };

        /// <summary>Builds the filter of an argument kind from the reference of the first owner.</summary>
        internal static ScimFilter Filter(
            string field,
            string op,
            string argument,
            ScimResourceSnapshot[] rows
        )
        {
            var first = Reference(rows[0], field);
            var (raw, letter) = ScimEscapedMembershipValues.EscapedLab.Escapes[field];
            var arguments = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [Wire] = first.Replace("/Staff%3APeople/", "/%53taff%3aPeople/", StringComparison.Ordinal),
                [Canonical] = first
                    .Replace(raw, letter, StringComparison.Ordinal)
                    .Replace("%3a", "%3A", StringComparison.Ordinal),
                [RawEscape] = raw,
                [UpperColon] = UpperColon,
            };

            return Parse(field + ".$ref " + op + " " + JsonSerializer.Serialize(arguments[argument]));
        }

        /// <summary>Returns the ids the filter evaluator selects, in ordinal order.</summary>
        internal string[] Evaluate(
            string field,
            ScimFilter filter,
            ScimResourceSnapshot[] rows
        )
        {
            var match = _evaluator.Bind(filter, ScimEscapedMembershipValues.EscapedLab.Types[field]);

            return rows
                .Where(row => match(row.Resource))
                .Select(IdOf)
                .Order(StringComparer.Ordinal)

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();
        }

        /// <summary>Orders the two owners by their reference as the filter evaluator compares them.</summary>
        internal Dictionary<bool, string[]> Ordered(
            string field,
            ScimResourceSnapshot[] rows
        )
        {
            var lowest = rows
                .Where(row => rows
                    .Where(other => !ReferenceEquals(other, row))
                    .All(other => _evaluator
                        .Bind(
                            Parse(field + ".$ref lt " + JsonSerializer.Serialize(Reference(other, field))),
                            ScimEscapedMembershipValues.EscapedLab.Types[field])(row.Resource)))
                .Select(IdOf)
                .Single();

            var highest = rows
                .Select(IdOf)
                .Single(id => id != lowest);

            return new Dictionary<bool, string[]>
            {
                [false] = [lowest, highest],
                [true] = [highest, lowest],
            };
        }

        private static ScimFilter Parse(
            string text
        ) => ScimFilterParser.TryParse(text, out var filter, out _)
            ? filter
            : throw new InvalidOperationException("The filter of the case does not parse.");

        private static string IdOf(
            ScimResourceSnapshot row
        ) => row
                .Resource
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The owner of the case has no id.");

        private async Task CreatePairAsync(
            string name,
            CancellationToken cancellationToken
        )
        {
            var user = await _store.CreateAsync(
                ScimEscapedMembershipValues.EscapedLab.Scope,
                ScimEscapedMembershipValues.EscapedLab.Staff,
                ScimResourceInputValidator.Parse(
                    JsonSerializer.SerializeToUtf8Bytes(
                        new
                        {
                            schemas = new[] { ScimEscapedMembershipValues.EscapedLab.Staff.BaseSchema.Id },
                            userName = name,
                        }),
                    ScimEscapedMembershipValues.EscapedLab.Staff),
                cancellationToken);

            var userId = IdOf(user);
            var memberAddress = ScimEscapedMembershipValues.EscapedLab.Root.AbsoluteUri
                + ScimEscapedMembershipValues.EscapedLab.Staff.Endpoint.Trim('/')
                + "/"
                + Uri.EscapeDataString(userId);

            var group = await _store.CreateAsync(
                ScimEscapedMembershipValues.EscapedLab.Scope,
                ScimEscapedMembershipValues.EscapedLab.Teams,
                ScimResourceInputValidator.Parse(
                    JsonSerializer.SerializeToUtf8Bytes(
                        new
                        {
                            schemas = new[] { ScimEscapedMembershipValues.EscapedLab.Teams.BaseSchema.Id },
                            displayName = name,
                            members = new[] { new Dictionary<string, string> { ["$ref"] = memberAddress } },
                        }),
                    ScimEscapedMembershipValues.EscapedLab.Teams),
                cancellationToken);

            _ids[ScimEscapedMembershipValues.Groups]
                .Add(userId);

            _ids[ScimEscapedMembershipValues.Members]
                .Add(IdOf(group));
        }
    }
}
