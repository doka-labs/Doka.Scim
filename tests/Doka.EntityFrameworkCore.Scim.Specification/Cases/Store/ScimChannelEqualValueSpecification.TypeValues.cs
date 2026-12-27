namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimChannelEqualValueSpecification<TServer>
{
    private const string Cafe = """{"type":"Caf\u00e9","value":"1"}""";

    // WHY: The home element makes the list differ, so that a replacement writes the list instead of ending as one
    // that repeats the stored value.
    [Theory]
    [DatabaseLines("Cafe\u0301", "put")]
    [DatabaseLines("Cafe\u0301", "replace")]
    [DatabaseLines("CAFE\u0301", "put")]
    [DatabaseLines("CAFE\u0301", "replace")]
    public async Task WriteAsync_LowerRankSendsAnotherSpellingOfATypeValue_KeepsTheElementAndItsOrigin(
        int databaseLevel,
        int efLevel,
        string spelling,
        string form
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Ranked(OfType("sites", "Caf\u00e9"));
        var scim = ScimChannelHarness.Scope(fields, "scim");
        var id = await CreateSitesAsync(host, scim, "sites", cancellationToken);

        // Act
        await WriteAsync(
            host,
            ScimChannelHarness.Scope(fields, "file"),
            id,
            form,
            "sites",
            Sites("""{"type":"home","value":"2"}""", Site(spelling, "1")),
            cancellationToken);

        // Assert
        Assert.Equal(["home=2", "Caf\u00e9=1"], await SitesAsync(host, scim, id, "sites", cancellationToken));
        var origins = await ScimChannelHarness.OriginsAsync(host, scim, id, cancellationToken);
        Assert.Equal(
            ["""sites[type eq "cafe\u0301"]=scim""", """sites[type eq "home"]=file"""],
            origins
                .Where(origin => origin.StartsWith("sites", StringComparison.Ordinal))
                .ToList());
    }

    [Theory]
    [DatabaseLines("put")]
    [DatabaseLines("replace")]
    public async Task WriteAsync_ReadOnlyTypeValueInAnotherSpelling_KeepsTheStoredElement(
        int databaseLevel,
        int efLevel,
        string form
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Granted(Note, ScimEqualValueResource.Extension + ":" + OfType("sites", "home"));
        var scim = ScimChannelHarness.Scope(fields, "scim");
        var id = await CreateSitesAsync(host, scim, "sites", cancellationToken);

        // Act
        await WriteAsync(
            host,
            File(fields, ScimEqualValueResource.Type),
            id,
            form,
            "sites",
            Sites("""{"type":"home","value":"2"}""", Site("Cafe\u0301", "1")),
            cancellationToken);

        // Assert
        Assert.Equal(["home=2", "Caf\u00e9=1"], await SitesAsync(host, scim, id, "sites", cancellationToken));
    }

    [Theory]
    [DatabaseLines("put")]
    [DatabaseLines("replace")]
    public async Task WriteAsync_GrantInAnotherSpellingOfTheTypeValue_WritesTheElement(
        int databaseLevel,
        int efLevel,
        string form
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Granted(Note, ScimEqualValueResource.Extension + ":" + OfType("sites", "CAFE\u0301"));
        var scim = ScimChannelHarness.Scope(fields, "scim");
        var id = await CreateSitesAsync(host, scim, "sites", cancellationToken);

        // Act
        await WriteAsync(
            host,
            File(fields, ScimEqualValueResource.Type),
            id,
            form,
            "sites",
            Sites(Site("Caf\u00e9", "3")),
            cancellationToken);

        // Assert
        Assert.Equal(["Caf\u00e9=3"], await SitesAsync(host, scim, id, "sites", cancellationToken));
        Assert.Contains(
            """sites[type eq "cafe\u0301"]=file""",
            await ScimChannelHarness.OriginsAsync(host, scim, id, cancellationToken));
    }

    [Theory]
    [DatabaseLines("CAF\u00c9", "put")]
    [DatabaseLines("CAF\u00c9", "replace")]
    [DatabaseLines("Cafe\u0301", "put")]
    [DatabaseLines("Cafe\u0301", "replace")]
    public async Task WriteAsync_LowerRankSendsAnotherCaseExactTypeValue_RejectsWith403AndKeepsTheElement(
        int databaseLevel,
        int efLevel,
        string typeValue,
        string form
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Ranked(OfType("exactSites", "Caf\u00e9"));
        var scim = ScimChannelHarness.Scope(fields, "scim");
        var id = await CreateSitesAsync(host, scim, "exactSites", cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => WriteAsync(
            host,
            ScimChannelHarness.Scope(fields, "file"),
            id,
            form,
            "exactSites",
            Sites(Site(typeValue, "1")),
            cancellationToken));

        // Assert
        Assert.IsType<ScimChannelRankRefusal>(failure);
        Assert.Equal(["Caf\u00e9=1"], await SitesAsync(host, scim, id, "exactSites", cancellationToken));
    }

    private static string OfType(
        string attribute,
        string typeValue
    ) => attribute + "[type eq " + JsonSerializer.Serialize(typeValue) + "]";

    private static string Site(
        string type,
        string value
    ) => JsonSerializer.Serialize(
        new
        {
            type,
            value,
        });

    private static string Sites(
        params string[] sites
    ) => "[" + string.Join(',', sites) + "]";

    private static async Task<string> CreateSitesAsync(
        ScimAdapterHost host,
        ScimProvisioningScope scope,
        string attribute,
        CancellationToken cancellationToken
    ) => ScimChannelHarness.Id(
        await ScimChannelHarness.CreateAsync(
            host,
            scope,
            User(attribute, Sites(Cafe)),
            cancellationToken,
            ScimEqualValueResource.Type));

    /// <summary>Reads the stored elements as type and value in their stored order.</summary>
    private static async Task<List<string>> SitesAsync(
        ScimAdapterHost host,
        ScimProvisioningScope scope,
        string id,
        string attribute,
        CancellationToken cancellationToken
    ) => (await ScimChannelHarness.GetAsync(host, scope, id, cancellationToken, ScimEqualValueResource.Type))
        .Resource
        .GetProperty(ScimEqualValueResource.Extension)
        .GetProperty(attribute)
        .EnumerateArray()
        .Select(site => site
                .GetProperty("type")
                .GetString()
            + "="
            + site
                .GetProperty("value")
                .GetString())
        .ToList();
}
