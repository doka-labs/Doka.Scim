namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimCustomValuePathSpecification<TServer>
{
    private const string WorkPostalCode = """addresses[type eq "work" and postalCode eq "123"]""";
    private const string BerlinWithoutStreet = """addresses[locality eq "Berlin" and not (streetAddress pr)]""";
    private const string HomeStreet = """addresses[type eq "home" and streetAddress eq "House"]""";

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_SelectedAddressWithoutTheRightToWriteItsStreet_Returns403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ReplacementLab.StartAsync(database, cancellationToken);

        // Act
        var error = await lab.PatchWithoutStreetRightAsync();

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines(false, 0, 1, 2)]
    [DatabaseLines(true, 1, 0, 1)]
    public async Task PatchAsync_SelectedAddressReplacement_StoresTheExpectedRevisionAndValueRows(
        int databaseLevel,
        int efLevel,
        bool allowed,
        int revisions,
        int postalCodes,
        int streets
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ReplacementLab.StartAsync(database, cancellationToken);

        // Act
        await lab.PatchAsync(allowed);

        // Assert
        var state = await lab.ReadStateAsync();
        Assert.Equal(lab.OriginalRevision + revisions, state.Snapshot.Revision);
        Assert.Equal(allowed, state.Snapshot.Resource.TryGetProperty("displayName", out _));
        Assert.Equal(postalCodes, state.PostalCodes);
        Assert.Equal(streets, state.Streets);
    }

    [Theory]
    [DatabaseLines(false, WorkPostalCode, 1)]
    [DatabaseLines(false, BerlinWithoutStreet, 0)]
    [DatabaseLines(false, HomeStreet, 1)]
    [DatabaseLines(true, WorkPostalCode, 0)]
    [DatabaseLines(true, BerlinWithoutStreet, 1)]
    [DatabaseLines(true, HomeStreet, 1)]
    public async Task SearchAsync_AddressFilterAfterTheReplacementAttempt_CountsTheStoredAddresses(
        int databaseLevel,
        int efLevel,
        bool allowed,
        string expression,
        int total
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ReplacementLab.StartAsync(database, cancellationToken);
        await lab.PatchAsync(allowed);

        // Act
        var result = await lab.CountAsync(expression);

        // Assert
        Assert.Equal(total, result.TotalResults);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_AddressFilter_CountsThroughTheValueRows(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ReplacementLab.StartAsync(database, cancellationToken);
        lab.Observer.Reads.Clear();

        // Act
        await lab.CountAsync(HomeStreet);

        // Assert
        Assert.Contains(
            lab.Observer.Reads,
            sql => sql.Contains("COUNT", StringComparison.OrdinalIgnoreCase)
                && sql.Contains("ScimAttributeValues", StringComparison.Ordinal));
    }

    private sealed record ReplacementState(
        ScimResourceSnapshot Snapshot,
        int PostalCodes,
        int Streets
    );

    /// <summary>
    /// A user with a work and a home address; a patch replaces the work address selected by its type, once by a
    /// writer that may not write street addresses and once by one that may.
    /// </summary>
    private sealed class ReplacementLab : IAsyncDisposable
    {
        private readonly CancellationToken _cancellationToken;

        private readonly ScimAdapterHost _host;
        private readonly DbContextOptions<ScimSearchContext> _options;
        private string _id = string.Empty;

        private ReplacementLab(
            ScimAdapterHost host,
            CancellationToken cancellationToken
        )
        {
            _host = host;
            _cancellationToken = cancellationToken;
            _options = host
                .CreateOptions<ScimSearchContext>()
                .AddInterceptors(Observer)
                .Options;
        }

        internal ScimQueryObserver Observer { get; } = new();

        internal long OriginalRevision { get; private set; }

        public ValueTask DisposeAsync() => _host.DisposeAsync();

        internal static async Task<ReplacementLab> StartAsync(
            ScimTestDatabase database,
            CancellationToken cancellationToken
        )
        {
            var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
            var lab = new ReplacementLab(host, cancellationToken);
            await using var creation = new ScimSearchContext(lab._options);
            var body = ScimResourceInputValidator.Parse(
                ("""{"schemas":"""u8
                    + """["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"replace-selected","addresses":"""u8
                    + """[{"type":"work","streetAddress":"Office","postalCode":"123"},"""u8
                    + """{"type":"home","streetAddress":"House"}]}"""u8).ToArray(),
                ScimCustomValuePathValues.ReplacementLab.Type);

            var created = await Writer(creation)
                .CreateAsync(
                    ScimCustomValuePathValues.ReplacementLab.Scope,
                    ScimCustomValuePathValues.ReplacementLab.Type,
                    body,
                    cancellationToken);

            lab._id = created
                    .Resource
                    .GetProperty("id")
                    .GetString()
                ?? throw new InvalidOperationException("The created user has no id.");

            lab.OriginalRevision = created.Revision;

            return lab;
        }

        /// <summary>Patches as the writer of the case; a writer without the street right is rejected.</summary>
        internal async Task<Exception?> PatchAsync(
            bool allowed
        )
        {
            await using var context = new ScimSearchContext(_options);

            return await Record.ExceptionAsync(() => Writer(context)
                .PatchAsync(
                    ScimCustomValuePathValues.ReplacementLab.Writers[allowed],
                    ScimCustomValuePathValues.ReplacementLab.Type,
                    _id,
                    ScimCustomValuePathValues.ReplacementLab.Operations,
                    null,
                    _cancellationToken));
        }

        internal Task<Exception?> PatchWithoutStreetRightAsync() => PatchAsync(false);

        internal async Task<ReplacementState> ReadStateAsync()
        {
            await using var verify = new ScimSearchContext(_options);
            var snapshot = await Writer(verify)
                    .GetAsync(
                        ScimCustomValuePathValues.ReplacementLab.Scope,
                        ScimCustomValuePathValues.ReplacementLab.Type,
                        _id,
                        _cancellationToken)
                ?? throw new InvalidOperationException("The user of the case is missing.");

            var resourceKey = await verify
                .Set<ScimResourceRecord>()
                .Where(row => row.Id == _id
                    && row.SourceId == ScimCustomValuePathValues.ReplacementLab.Scope.SourceId
                    && row.TenantId == ScimCustomValuePathValues.ReplacementLab.Scope.TenantId)
                .Select(row => row.StorageKey)
                .SingleAsync(_cancellationToken);

            var rows = verify
                .Set<ScimAttributeRecord>()
                .AsNoTracking()
                .Where(row => row.StorageKey == resourceKey);

            return new ReplacementState(
                snapshot,
                await rows.CountAsync(row => row.AttributePath == "addresses.postalCode", _cancellationToken),
                await rows.CountAsync(row => row.AttributePath == "addresses.streetAddress", _cancellationToken));
        }

        internal async Task<ScimIdentityPage> CountAsync(
            string expression
        )
        {
            await using var verify = new ScimSearchContext(_options);
            var search = new EfScimIdentitySearch<ScimSearchContext>(verify, new ScimUserNamePreparation());

            return await search.SearchAsync(
                new ScimIdentitySearchRequest(
                    ScimCustomValuePathValues.ReplacementLab.Scope,
                    ScimCustomValuePathValues.ReplacementLab.Type,
                    JobsLab.Parse(expression),
                    null,
                    false,
                    1,
                    0,
                    true,
                    null,
                    (_, _) => true,
                    null,
                    CanReadSchema: _ => true),
                _cancellationToken);
        }

        private static EfScimStore<ScimSearchContext> Writer(
            ScimSearchContext context
        ) => new(context, new ScimUserNamePreparation(), TimeProvider.System, []);
    }
}
