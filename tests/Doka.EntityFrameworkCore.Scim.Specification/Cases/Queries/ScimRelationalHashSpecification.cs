namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract class ScimRelationalHashSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimRelationalHashSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task Sha256Ascii_LongParameterWithAHostOwnedServiceProvider_HashesInTheDatabase(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var options = database
            .UseHost(new DbContextOptionsBuilder())
            .UseScimStore("Host_");

        await using var services = new ServiceCollection()
            .AddScimStoreServicesFromOptions(options.Options)
            .BuildServiceProvider();

        await using var db = new DbContext(
            options.UseInternalServiceProvider(services)
                .Options);

        const string prefix = "document:";
        var material = prefix + new string('x', 8192) + " ";
        var expected = Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(material)));
        var selection = "SELECT {0} AS " + database.QuoteIdentifier("Value");
        var query = db.Database.SqlQueryRaw<string>(selection, material);

        // Act
        var matched = await query
            .Where(value => ScimRelationalHash.Sha256Ascii(value) == expected)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(material, matched);
    }
}
