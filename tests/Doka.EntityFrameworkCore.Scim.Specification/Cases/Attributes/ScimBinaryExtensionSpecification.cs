using System.Security.Cryptography.X509Certificates;
using System.Text.Json.Nodes;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Binary extension attributes in base64url and standard base64: storage, search and validation.</summary>
public abstract class ScimBinaryExtensionSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimBinaryExtensionSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_CreatedBinaryValues_ReturnsTheUrlValueUnpaddedAndTheStandardValuePadded(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var id = await CreateSubjectsAsync(host, cancellationToken);
        await using var reading = host.CreateScope();
        var store = reading.ServiceProvider.GetRequiredService<IScimResourceService>();

        // Act
        var snapshot = await store.GetAsync(
            ScimBinaryExtensionValues.Scope,
            ScimBinaryExtensionValues.User,
            id,
            cancellationToken);

        // Assert
        Assert.NotNull(snapshot);
        var extension = snapshot.Resource.GetProperty(ScimBinaryExtensionValues.Schema);
        Assert.Equal(
            "-_8",
            extension
                .GetProperty("urlBytes")
                .GetString());

        Assert.Equal(
            "+/8=",
            extension
                .GetProperty("standardBytes")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_BinaryValues_StoresTheDecodedBytesWithoutText(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);

        // Act
        var id = await CreateSubjectsAsync(host, cancellationToken);

        // Assert
        var stored = await ReadBinaryRowsAsync(host, id, cancellationToken);
        Assert.Equal(2, stored.Count);
        Assert.Equal(new byte[] { 0xFB, 0xFF }, stored["urlBytes"].BinaryValue);
        Assert.Equal(new byte[] { 0xFB, 0xFF }, stored["standardBytes"].BinaryValue);
        Assert.All(stored.Values, row => Assert.Null(row.TextValue));
    }

    [Theory]
    [DatabaseLines("urlBytes", "-_8")]
    [DatabaseLines("urlBytes", "-_8=")]
    [DatabaseLines("standardBytes", "+/8=")]
    [DatabaseLines("standardBytes", "+/8")]
    public async Task SearchAsync_EqualityOnTheStoredBytes_FindsOnlyTheSubjectOfTheSource(
        int databaseLevel,
        int efLevel,
        string field,
        string literal
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var id = await CreateSubjectsAsync(host, cancellationToken);
        await using var reading = host.CreateScope();

        // Act
        var page = await SearchAsync(reading, field, literal, cancellationToken);

        // Assert
        Assert.Equal(1, page.TotalResults);
        Assert.Equal(
            id,
            Assert.Single(page.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines("urlBytes", "+/8")]
    [DatabaseLines("standardBytes", "-_8")]
    public async Task SearchAsync_LiteralInTheOtherAlphabet_Returns400InvalidFilter(
        int databaseLevel,
        int efLevel,
        string field,
        string literal
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await CreateSubjectsAsync(host, cancellationToken);
        await using var reading = host.CreateScope();

        // Act
        var error = await Record.ExceptionAsync(() => SearchAsync(reading, field, literal, cancellationToken));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, "invalidFilter"), (rejection.Status, rejection.ScimType));
    }

    [Fact]
    public void Parse_UserWithAStandardBase64Certificate_AcceptsTheCertificate()
    {
        // Arrange
        var der = CertificateDer();

        // Act
        var error = Record.Exception(() => CertificateInput(der));

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public void Parse_UserWithABase64UrlCertificate_Returns400InvalidValue()
    {
        // Arrange
        var urlDer = CertificateDer()
            .Replace('+', '-')
            .Replace('/', '_');

        // Act
        var error = Record.Exception(() => CertificateInput(urlDer));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, "invalidValue"), (rejection.Status, rejection.ScimType));
    }

    [Theory]
    [InlineData("+/8=", "+/8")]
    [InlineData("-_8", "-_8=")]
    public void Parse_ValueInTheOtherAlphabet_Returns400InvalidValue(
        string url,
        string standard
    )
    {
        // Act
        var error = Record.Exception(() => Input(url, standard));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, "invalidValue"), (rejection.Status, rejection.ScimType));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_NewUrlValue_StoresTheNewBytes(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var id = await CreateSubjectsAsync(host, cancellationToken);
        await using var writing = host.CreateScope();
        var store = writing.ServiceProvider.GetRequiredService<IScimResourceService>();

        // Act
        var replaced = await store.ReplaceAsync(
            ScimBinaryExtensionValues.Scope,
            ScimBinaryExtensionValues.User,
            id,
            Input("_w", "+/8="),
            null,
            cancellationToken);

        // Assert
        Assert.Equal(
            "_w",
            replaced
                .Resource
                .GetProperty(ScimBinaryExtensionValues.Schema)
                .GetProperty("urlBytes")
                .GetString());

        var stored = await ReadBinaryRowsAsync(host, id, cancellationToken);
        Assert.Equal(new byte[] { 0xFF }, stored["urlBytes"].BinaryValue);
        Assert.Equal(new byte[] { 0xFB, 0xFF }, stored["standardBytes"].BinaryValue);
    }

    [Theory]
    [DatabaseLines("-_8=", 0)]
    [DatabaseLines("_w==", 1)]
    public async Task SearchAsync_AfterTheReplacement_FindsTheSubjectOnlyByTheNewBytes(
        int databaseLevel,
        int efLevel,
        string literal,
        int matches
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var id = await CreateSubjectsAsync(host, cancellationToken);
        await using (var writing = host.CreateScope())
        {
            await writing
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .ReplaceAsync(
                    ScimBinaryExtensionValues.Scope,
                    ScimBinaryExtensionValues.User,
                    id,
                    Input("_w", "+/8="),
                    null,
                    cancellationToken);
        }

        await using var reading = host.CreateScope();

        // Act
        var page = await SearchAsync(reading, "urlBytes", literal, cancellationToken);

        // Assert
        Assert.Equal(
            Enumerable
                .Repeat(id, matches)
                .ToArray(),
            page
                .Resources
                .Select(row => row.Id)
                .ToArray());
    }

    /// <summary>Creates the subject and a subject with the same bytes in a separate source.</summary>
    private static async Task<string> CreateSubjectsAsync(
        ScimAdapterHost host,
        CancellationToken cancellationToken
    )
    {
        await using var creation = host.CreateScope();
        var store = creation.ServiceProvider.GetRequiredService<IScimResourceService>();
        var result = await store.CreateAsync(
            ScimBinaryExtensionValues.Scope,
            ScimBinaryExtensionValues.User,
            Input("-_8=", "+/8"),
            cancellationToken);

        var other = new ScimProvisioningScope(ScimBinaryExtensionValues.Scope.TenantId, "separate", "client");
        await store.CreateAsync(other, ScimBinaryExtensionValues.User, Input("-_8", "+/8="), cancellationToken);

        return result
                .Resource
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The subject has no id.");
    }

    private static async Task<Dictionary<string, ScimAttributeRecord>> ReadBinaryRowsAsync(
        ScimAdapterHost host,
        string id,
        CancellationToken cancellationToken
    )
    {
        await using var reading = host.CreateScope();
        var db = reading.ServiceProvider.GetRequiredService<ScimAdapterContext>();
        var resource = await db
            .Set<ScimResourceRecord>()
            .AsNoTracking()
            .SingleAsync(
                row => row.Id == id && row.SourceId == ScimBinaryExtensionValues.Scope.SourceId,
                cancellationToken);

        return await db
            .Set<ScimAttributeRecord>()
            .AsNoTracking()
            .Where(row => row.StorageKey == resource.StorageKey
                && row.SchemaId == ScimBinaryExtensionValues.Schema
                && row.DataType == ScimAttributeType.Binary)
            .ToDictionaryAsync(row => row.AttributePath, cancellationToken);
    }

    private static Task<ScimIdentityPage> SearchAsync(
        AsyncServiceScope reading,
        string field,
        string literal,
        CancellationToken cancellationToken
    )
    {
        var expression = ScimBinaryExtensionValues.Schema + ":" + field + " eq " + JsonSerializer.Serialize(literal);
        var filter = ScimFilterParser.TryParse(expression, out var parsed, out _)
            ? parsed
            : throw new InvalidOperationException("The filter of the case does not parse.");

        var request = new ScimIdentitySearchRequest(
            ScimBinaryExtensionValues.Scope,
            ScimBinaryExtensionValues.User,
            filter,
            null,
            false,
            1,
            10,
            true,
            null,
            (_, _) => true,
            null,
            CanReadSchema: _ => true);

        return reading
            .ServiceProvider
            .GetRequiredService<IScimIdentitySearch>()
            .SearchAsync(request, cancellationToken);
    }

    private static string CertificateDer()
    {
        using var signing = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var certificateRequest = new CertificateRequest("CN=Test", signing, HashAlgorithmName.SHA256);
        certificateRequest.CertificateExtensions.Add(
            new X509Extension("1.2.3.4", [4, 6, 255, 255, 255, 255, 255, 255], false));

        using var certificate = certificateRequest.CreateSelfSigned(
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UnixEpoch.AddDays(1));

        return Convert.ToBase64String(certificate.RawData);
    }

    private static ScimResourceInput CertificateInput(
        string value
    ) => ScimResourceInputValidator.Parse(
        JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = new[] { ScimBinaryExtensionValues.User.BaseSchema.Id },
                userName = "certificate-subject",
                x509Certificates = new[] { new { value } },
            }),
        ScimBinaryExtensionValues.User);

    private static ScimResourceInput Input(
        string url,
        string standard
    ) => ScimResourceInputValidator.Parse(
        JsonSerializer.SerializeToUtf8Bytes(
            new JsonObject
            {
                ["schemas"] =
                    new JsonArray(ScimBinaryExtensionValues.User.BaseSchema.Id, ScimBinaryExtensionValues.Schema),
                ["userName"] = "subject",
                [ScimBinaryExtensionValues.Schema] = new JsonObject
                {
                    ["urlBytes"] = url,
                    ["standardBytes"] = standard,
                },
            }),
        ScimBinaryExtensionValues.User);
}
