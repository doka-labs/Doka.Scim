namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed class MariaDbMembershipIndexTests
{
    private readonly ITestOutputHelper _output;
    private readonly MySqlServer _server;

    public MariaDbMembershipIndexTests(
        ITestOutputHelper output,
        MySqlServer server
    )
    {
        _output = output;
        _server = server;
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 3)]
    public async Task ExistingEdges_SparseIncomingAndOutgoingEdges_ReturnsOnlyTheSelectedInventoryEdges(
        bool deleting,
        int expectedRows
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var probe = await EdgeProbe.CreateAsync(_server, cancellationToken);

        // Act
        var rows = await probe
            .Query(deleting)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(expectedRows, rows.Count);
        Assert.All(rows, edge => Assert.Equal(probe.Inventory, edge.InventoryDigest));
        Assert.Single(rows, edge => edge.GroupKey == probe.Selected && edge.MemberKey == probe.Selected);
        Assert.Equal(deleting, rows.Any(edge => edge.GroupKey == Digest("9999") && edge.MemberKey == probe.Selected));
        Assert.Single(rows, edge => edge.GroupKey == probe.Selected && edge.MemberKey == Digest("10001"));
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 3)]
    public async Task ExistingEdges_SparseIncomingAndOutgoingEdges_ReadsOnlyAboutTheReturnedRows(
        bool deleting,
        int expectedRows
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var probe = await EdgeProbe.CreateAsync(_server, cancellationToken);
        await using var command = probe
            .Query(deleting)
            .CreateDbCommand();

        command.CommandText = "ANALYZE FORMAT=JSON " + command.CommandText;

        // Act
        var result = await command.ExecuteScalarAsync(cancellationToken);

        // Assert
        var plan = Assert.IsType<string>(result);
        _output.WriteLine(plan);
        using var document = JsonDocument.Parse(plan);
        var access = document
            .RootElement
            .GetProperty("query_block")
            .GetProperty("nested_loop")[0]
            .GetProperty("table");

        Assert.InRange(
            access
                .GetProperty("r_rows")
                .GetDouble(),
            expectedRows,
            expectedRows + 2);
    }

    private static string Digest(
        string input
    ) => Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(input)));

    // WHY: The rows come from the Sequence engine and the evidence is the r_rows of ANALYZE FORMAT=JSON; both exist
    // only in MariaDB.
    private sealed class EdgeProbe : IAsyncDisposable
    {
        private readonly IAsyncDisposable _container;
        private readonly DbContext _db;
        private readonly DbContext _schema;

        private EdgeProbe(
            IAsyncDisposable container,
            DbContext schema,
            DbContext db
        )
        {
            _container = container;
            _schema = schema;
            _db = db;
        }

        internal string Inventory { get; } = Digest("scope");
        internal string Selected { get; } = Digest("10000");

        public async ValueTask DisposeAsync()
        {
            await _db.DisposeAsync();
            await _schema.DisposeAsync();
            await _container.DisposeAsync();
        }

        internal static async Task<EdgeProbe> CreateAsync(
            MySqlServer server,
            CancellationToken cancellationToken
        )
        {
            var container = server.CreateMariaDbDatabase("edge_access");
            EdgeProbe? probe = null;
            try
            {
                await container.StartAsync(cancellationToken);
                var connection = container.GetConnectionString();
                probe = new EdgeProbe(
                    container,
                    new DbContext(
                        new DbContextOptionsBuilder().UseScimMySql(connection, "Base_", server.Version)
                            .Options),
                    new DbContext(
                        new DbContextOptionsBuilder().UseScimMySql(connection, "Probe_", server.Version)
                            .Options));

                await probe.PopulateAsync(cancellationToken);
            }
            catch
            {
                await (probe ?? (IAsyncDisposable)container).DisposeAsync();
                throw;
            }

            return probe;
        }

        private async Task PopulateAsync(
            CancellationToken cancellationToken
        )
        {
            var db = _db;
            await _schema.Database.EnsureCreatedAsync(cancellationToken);
            await db.Database.OpenConnectionAsync(cancellationToken);
            await db.Database.ExecuteSqlRawAsync(
                "CREATE TEMPORARY TABLE Probe_ScimGroupMembers LIKE Base_ScimGroupMembers",
                cancellationToken);

            await db.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO Probe_ScimGroupMembers (
                    InventoryDigest,
                    GroupKey,
                    MemberKey,
                    Position,
                    DisplayBucket,
                    TypeBucket,
                    ExactTypeBucket)
                SELECT SHA2('scope', 256), SHA2(seq, 256), SHA2(seq + 1, 256), 0, 0, 0, 0 FROM seq_1_to_20000
                """,
                cancellationToken);

            await db.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO Probe_ScimGroupMembers (
                    InventoryDigest,
                    GroupKey,
                    MemberKey,
                    Position,
                    DisplayBucket,
                    TypeBucket,
                    ExactTypeBucket)
                VALUES (SHA2('scope', 256), SHA2('10000', 256), SHA2('10000', 256), 1, 0, 0, 0),
                       (SHA2('other', 256), SHA2('10000', 256), SHA2('10000', 256), 0, 0, 0, 0)
                """,
                cancellationToken);

            await db.Database.ExecuteSqlRawAsync("ANALYZE TABLE Probe_ScimGroupMembers", cancellationToken);
        }

        internal IQueryable<ScimGroupMemberRecord> Query(
            bool deleting
        )
        {
            var inventory = Inventory;
            var edges = _db
                .Set<ScimGroupMemberRecord>()
                .Where(edge => edge.InventoryDigest == inventory);

            return ScimMembershipRepository.ExistingEdges(edges, Selected, deleting);
        }
    }
}
