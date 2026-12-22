using Doka.Scim.Protocol.Bulk;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Paging by id when the session sorts only a short prefix: ids that share long prefixes keep their full order.
/// The case needs the <c>max_sort_length</c> session variable, so only MySQL and MariaDB register it.
/// </summary>
public abstract class ScimIdOrderSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const int PageSize = 11;

    protected ScimIdOrderSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task SearchAsync_FirstPageOfLongSharedPrefixIds_ReturnsTheFirstIdsInOrder(
        int databaseLevel,
        int efLevel,
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await IdOrderLab.StartAsync(database, cancellationToken);
        var ordered = lab.Ordered[descending];

        // Act
        var first = await lab.Search.SearchAsync(lab.Baseline with { Descending = descending }, cancellationToken);

        // Assert
        Assert.Equal(
            ordered
                .Take(PageSize)
                .ToArray(),
            first
                .Resources
                .Select(row => row.Id)
                .ToArray());
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task SearchAsync_PageAfterTheFirst_ReturnsTheNextIdsInOrder(
        int databaseLevel,
        int efLevel,
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await IdOrderLab.StartAsync(database, cancellationToken);
        var ordered = lab.Ordered[descending];
        var first = await lab.Search.SearchAsync(lab.Baseline with { Descending = descending }, cancellationToken);

        // Act
        var second = await lab.Search.SearchAsync(
            lab.Baseline with
            {
                Descending = descending,
                After = first.Next,
            },
            cancellationToken);

        // Assert
        Assert.Equal(
            ordered
                .Skip(PageSize)
                .Take(PageSize)
                .ToArray(),
            second
                .Resources
                .Select(row => row.Id)
                .ToArray());
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task SearchAsync_AfterTheSortKeyOfTheFourthLastId_ReturnsTheLastThreeIds(
        int databaseLevel,
        int efLevel,
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await IdOrderLab.StartAsync(database, cancellationToken);
        var ordered = lab.Ordered[descending];
        var key = Convert.ToHexString(ScimStringComparison.GetSortKey(ordered[^4], ScimTextOrder.CodePoint));

        // Act
        var tail = await lab.Search.SearchAsync(
            lab.Baseline with
            {
                Descending = descending,
                After = new ScimSearchPosition(key, key),
            },
            cancellationToken);

        // Assert
        Assert.Equal(
            ordered[^3..],
            tail
                .Resources
                .Select(row => row.Id)
                .ToArray());
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task SearchAsync_BackwardFromTheSecondPage_ReturnsTheFirstPage(
        int databaseLevel,
        int efLevel,
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await IdOrderLab.StartAsync(database, cancellationToken);
        var ordered = lab.Ordered[descending];
        var first = await lab.Search.SearchAsync(lab.Baseline with { Descending = descending }, cancellationToken);
        var second = await lab.Search.SearchAsync(
            lab.Baseline with
            {
                Descending = descending,
                After = first.Next,
            },
            cancellationToken);

        // Act
        var back = await lab.Search.SearchAsync(
            lab.Baseline with
            {
                Descending = descending,
                After = second.Previous,
                Backward = true,
            },
            cancellationToken);

        // Assert
        Assert.Equal(
            ordered
                .Take(PageSize)
                .ToArray(),
            back
                .Resources
                .Select(row => row.Id)
                .ToArray());
    }

    /// <summary>
    /// 178 users whose ids share a 160 character prefix or are short, created in reverse order on a session that
    /// sorts only the first four bytes.
    /// </summary>
    private sealed class IdOrderLab : IAsyncDisposable
    {
        private readonly ScimAdapterHost _host;
        private readonly AsyncServiceScope _lifetime;

        private IdOrderLab(
            ScimAdapterHost host,
            string[] ids
        )
        {
            _host = host;
            _lifetime = host.CreateScope();
            Db = _lifetime.ServiceProvider.GetRequiredService<ScimAdapterContext>();
            Search = new EfScimIdentitySearch<ScimAdapterContext>(Db, new ScimUserNamePreparation());
            Ordered = new Dictionary<bool, string[]>
            {
                [false] = ids,
                [true] = ids
                    .Reverse()

                    // WHY: The fluent chain stays an explicit materialization instead of a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray(),
            };
        }

        private ScimAdapterContext Db { get; }

        internal EfScimIdentitySearch<ScimAdapterContext> Search { get; }

        internal Dictionary<bool, string[]> Ordered { get; }

        internal ScimIdentitySearchRequest Baseline { get; } = new(
            ScimIdOrderValues.IdOrderLab.Scope,
            ScimIdentityResourceTypes.User,
            null,
            null,
            false,
            1,
            PageSize,
            false,
            null,
            (_, _) => true,
            null);

        public async ValueTask DisposeAsync()
        {
            await _lifetime.DisposeAsync();
            await _host.DisposeAsync();
        }

        internal static async Task<IdOrderLab> StartAsync(
            ScimTestDatabase database,
            CancellationToken cancellationToken
        )
        {
            var longPart = new string('z', 160);
            var suffix = new string('q', 40);
            var ids = Enumerable
                .Range(0, 170)
                .Select(i => FormattableString.Invariant($"{longPart}-{(i < 85 ? "a" : "b")}{suffix}-{i:D3}"))
                .Concat(
                    Enumerable
                        .Range(0, 8)
                        .Select(i => FormattableString.Invariant($"{new string('a', 31)}-{i:D3}")))
                .Order(StringComparer.Ordinal)
                .ToArray();

            var lab = new IdOrderLab(await ScimAdapterHost.StartAsync(database, cancellationToken), ids);
            await lab.Db.Database.OpenConnectionAsync(cancellationToken);
            await lab.Db.Database.ExecuteSqlRawAsync("SET SESSION max_sort_length = 4", cancellationToken);
            var store = lab._lifetime.ServiceProvider.GetRequiredService<EfScimStore<ScimAdapterContext>>();
            foreach (var group in ids
                .Reverse()
                .Chunk(20))
            {
                await store.CreateCycleAsync(
                    group
                        .Select(id => new ScimBulkCreate(
                            id,
                            ScimIdOrderValues.IdOrderLab.Scope,
                            ScimIdentityResourceTypes.User,
                            UserInput(id)))
                        .ToArray(),
                    cancellationToken);
            }

            return lab;
        }

        private static ScimResourceInput UserInput(
            string id
        ) => ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { ScimIdentityResourceTypes.User.BaseSchema.Id },
                    userName = id,
                }),
            ScimIdentityResourceTypes.User);
    }
}
