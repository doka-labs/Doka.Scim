namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    [Fact]
    public async Task PostEndpointApp_DualProvisioning_ReturnsTheCertificateAndAClientToken()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.Dual = true;

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            "EndpointApps",
            CertificateEndpointApp(),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var app = await ReadAsync(created, cancellationToken);
        Assert.Equal(
            "host.example",
            app
                .GetProperty("certificateInfo")
                .GetProperty("subjectName")
                .GetString());

        Assert.Equal(
            32,
            TokenOf(app)
                .Length);
    }

    [Fact]
    public async Task PostEndpointApp_DualProvisioningWithoutACertificate_Returns503AndStoresNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.Dual = true;

        // Act
        using var refused = await SendAsync(HttpMethod.Post, "EndpointApps", ControlsEndpointApp(), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        await AssertNoAppsAsync(cancellationToken);
    }

    [Fact]
    public async Task PatchEndpointApp_NameAfterThePolicyChangedToExternalAuthentication_KeepsTheToken()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, before) = await CreateAppAsync(ControlsEndpointApp(), cancellationToken);
        _authority.Prearranged = true;

        // Act
        using var changed = await SendAsync(
            HttpMethod.Patch,
            target,
            EndpointPatch("""{"op":"replace","path":"applicationName","value":"renamed"}"""),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(TokenOf(before), TokenOf(await ReadAppAsync(target, cancellationToken)));
    }

    [Fact]
    public async Task PatchEndpointApp_CertificateAddedToATokenApp_Returns400AndKeepsTheApp()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, before) = await CreateAppAsync(ControlsEndpointApp(), cancellationToken);

        // Act
        using var refused = await SendAsync(
            HttpMethod.Patch,
            target,
            EndpointPatch("""{"op":"add","path":"certificateInfo","value":{"subjectName":"host.example"}}"""),
            cancellationToken);

        // Assert
        await AssertInvalidValueAsync(refused, cancellationToken);
        await AssertUnchangedAppAsync(target, before, cancellationToken);
    }

    [Fact]
    public async Task PatchEndpointApp_CertificateRemovedFromAnAppWithoutAToken_Returns400AndKeepsTheApp()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, before) = await CreateAppAsync(CertificateEndpointApp(), cancellationToken);

        // Act
        using var refused = await SendAsync(
            HttpMethod.Patch,
            target,
            EndpointPatch("""{"op":"remove","path":"certificateInfo"}"""),
            cancellationToken);

        // Assert
        await AssertInvalidValueAsync(refused, cancellationToken);
        await AssertUnchangedAppAsync(target, before, cancellationToken);
    }

    [Fact]
    public async Task PatchEndpointApp_CertificateRemovedUnderExternalAuthentication_RemovesItWithoutAToken()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, _) = await CreateAppAsync(CertificateEndpointApp(), cancellationToken);
        _authority.Prearranged = true;

        // Act
        using var changed = await SendAsync(
            HttpMethod.Patch,
            target,
            EndpointPatch("""{"op":"remove","path":"certificateInfo"}"""),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        AssertNoCredentials(await ReadAppAsync(target, cancellationToken));
    }

    [Fact]
    public async Task PatchEndpointApp_CertificateRemovedFromADualApp_KeepsTheIssuedToken()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.Dual = true;
        var (target, before) = await CreateAppAsync(CertificateEndpointApp(), cancellationToken);
        _authority.Dual = false;

        // Act
        using var changed = await SendAsync(
            HttpMethod.Patch,
            target,
            EndpointPatch("""{"op":"remove","path":"certificateInfo"}"""),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var after = await ReadAppAsync(target, cancellationToken);
        Assert.False(after.TryGetProperty("certificateInfo", out _));
        Assert.Equal(TokenOf(before), TokenOf(after));
    }

    [Fact]
    public async Task PatchEndpointApp_SubjectNameRemoved_KeepsTheTrustAnchor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var anchor = NewTrustAnchor();
        var (target, _) = await CreateAppAsync(CollectorEndpointApp(anchor), cancellationToken);

        // Act
        using var changed = await SendAsync(
            HttpMethod.Patch,
            target,
            EndpointPatch("""{"op":"remove","path":"certificateInfo.subjectName"}"""),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var info = (await ReadAppAsync(target, cancellationToken)).GetProperty("certificateInfo");
        Assert.False(info.TryGetProperty("subjectName", out _));
        Assert.Equal(
            anchor,
            info
                .GetProperty("rootCA")
                .GetString());
    }

    [Theory]
    [InlineData("add")]
    [InlineData("replace")]
    public async Task PatchEndpointApp_ObjectWithOnlyATrustAnchor_KeepsOneObjectWithTheSubjectName(
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, _) = await CreateAppAsync(CollectorEndpointApp(NewTrustAnchor()), cancellationToken);
        var next = NewTrustAnchor();

        // Act
        using var changed = await SendAsync(
            HttpMethod.Patch,
            target,
            EndpointPatch($$"""{"op":"{{operation}}","path":"certificateInfo","value":{"rootCA":"{{next}}"} }"""),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        AssertAcknowledgedCertificate(await ReadAppAsync(target, cancellationToken), next);
    }

    [Fact]
    public async Task PatchEndpointApp_ValueFilterOnTheSingleCertificateObject_Returns400AndKeepsTheApp()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, before) = await CreateAppAsync(CertificateEndpointApp(), cancellationToken);

        // Act
        using var refused = await SendAsync(
            HttpMethod.Patch,
            target,
            EndpointPatch(
                """
                {"op":"replace","path":"certificateInfo[subjectName eq \"host.example\"].subjectName",
                 "value":"next.example"}
                """),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal(
            "invalidPath",
            (await ReadAsync(refused, cancellationToken))
            .GetProperty("scimType")
            .GetString());

        await AssertUnchangedAppAsync(target, before, cancellationToken);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""[{"subjectName":"host.example"}]""")]
    [InlineData("""[{"subjectName":"host.example"},{"subjectName":"next.example"}]""")]
    public async Task PostEndpointApp_CertificateInfoAsAnArray_Returns400AndStoresNothing(
        string value
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var refused = await SendAsync(
            HttpMethod.Post,
            "EndpointApps",
            AppWithCertificateInfo(value),
            cancellationToken);

        // Assert
        await AssertInvalidValueAsync(refused, cancellationToken);
        await AssertNoAppsAsync(cancellationToken);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""[{"subjectName":"host.example"}]""")]
    [InlineData("""[{"subjectName":"host.example"},{"subjectName":"next.example"}]""")]
    public async Task PutEndpointApp_CertificateInfoAsAnArray_Returns400AndKeepsTheApp(
        string value
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, before) = await CreateAppAsync(CertificateEndpointApp(), cancellationToken);

        // Act
        using var refused = await SendAsync(HttpMethod.Put, target, AppWithCertificateInfo(value), cancellationToken);

        // Assert
        await AssertInvalidValueAsync(refused, cancellationToken);
        await AssertUnchangedAppAsync(target, before, cancellationToken);
    }

    [Fact]
    public async Task PostEndpointApp_NullCertificateInfoUnderExternalAuthentication_CreatesTheAppWithoutCredentials()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.Prearranged = true;

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            "EndpointApps",
            AppWithCertificateInfo("null"),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        AssertNoCredentials(await ReadAsync(created, cancellationToken));
    }

    [Fact]
    public async Task PutEndpointApp_NullCertificateInfoUnderExternalAuthentication_RemovesItWithoutAToken()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, _) = await CreateAppAsync(CertificateEndpointApp(), cancellationToken);
        _authority.Prearranged = true;

        // Act
        using var changed = await SendAsync(HttpMethod.Put, target, AppWithCertificateInfo("null"), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        AssertNoCredentials(await ReadAppAsync(target, cancellationToken));
    }

    [Fact]
    public async Task PatchEndpointApp_NullCertificateInfoUnderExternalAuthentication_RemovesItWithoutAToken()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, _) = await CreateAppAsync(CertificateEndpointApp(), cancellationToken);
        _authority.Prearranged = true;

        // Act
        using var changed = await SendAsync(
            HttpMethod.Patch,
            target,
            EndpointPatch("""{"op":"replace","path":"certificateInfo","value":null}"""),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        AssertNoCredentials(await ReadAppAsync(target, cancellationToken));
    }

    [Fact]
    public async Task GetEndpointApps_CertificateSubjectFilterInAnotherCase_ReturnsTheStoredSpelling()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateAppAsync(CertificateEndpointApp(), cancellationToken);

        // Act
        using var found = await SendAsync(
            HttpMethod.Get,
            "EndpointApps?filter=" + Uri.EscapeDataString("certificateInfo.subjectName eq \"HOST.example\""),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, found.StatusCode);
        var app = Assert.Single(
            (await ReadAsync(found, cancellationToken))
            .GetProperty("Resources")
            .EnumerateArray());

        Assert.Equal(
            "host.example",
            app
                .GetProperty("certificateInfo")
                .GetProperty("subjectName")
                .GetString());
    }

    [Fact]
    public async Task PostBulk_EndpointAppWithACertificate_ReturnsTheCertificateAsOneObject()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.CanRun = true;
        var body = EndpointAppBulk(CertificateEndpointApp());

        // Act
        using var batch = await SendAsync(HttpMethod.Post, "Bulk", body, cancellationToken);

        // Assert
        var part = Assert.Single(BulkParts(await ReadAsync(batch, cancellationToken)));
        Assert.Equal("201", PartStatus(part));
        var app = part.GetProperty("response");
        Assert.Equal(
            "host.example",
            app
                .GetProperty("certificateInfo")
                .GetProperty("subjectName")
                .GetString());

        Assert.False(app.TryGetProperty("clientToken", out _));
    }

    private static string EndpointPatch(
        string operation
    ) => $$"""{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{{operation}}]}""";

    private static string AppWithCertificateInfo(
        string value
    ) => $$"""
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:EndpointApp"],"applicationName":"certificate",
         "applicationType":"telemetry","certificateInfo":{{value}} }
        """;

    private static byte[] TokenOf(
        JsonElement app
    ) => app
        .GetProperty("clientToken")
        .GetBytesFromBase64();

    private static void AssertNoCredentials(
        JsonElement app
    )
    {
        Assert.False(app.TryGetProperty("certificateInfo", out _));
        Assert.False(app.TryGetProperty("clientToken", out _));
    }

    private async Task AssertNoAppsAsync(
        CancellationToken cancellationToken
    )
    {
        using var list = await SendAsync(HttpMethod.Get, "EndpointApps", cancellationToken);
        Assert.Equal(
            0,
            (await ReadAsync(list, cancellationToken))
            .GetProperty("totalResults")
            .GetInt32());

        await using var scope = App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Host>();
        Assert.Equal(
            0,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            0,
            await db
                .Set<ScimDeliveryMessage>()
                .CountAsync(cancellationToken));
    }

    /// <summary>Compares the whole stored app, including its version and token, with the earlier read.</summary>
    private async Task AssertUnchangedAppAsync(
        string target,
        JsonElement before,
        CancellationToken cancellationToken
    ) => Assert.Equal(before.GetRawText(), (await ReadAppAsync(target, cancellationToken)).GetRawText());

    private async Task<JsonElement> ReadAppAsync(
        string target,
        CancellationToken cancellationToken
    )
    {
        using var read = await SendAsync(HttpMethod.Get, target, cancellationToken);
        RequireOutcome(HttpStatusCode.OK, read.StatusCode);

        return await ReadAsync(read, cancellationToken);
    }

    /// <summary>Creates an app and returns its route with its first read representation.</summary>
    private async Task<(string Target, JsonElement Before)> CreateAppAsync(
        string body,
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(HttpMethod.Post, "EndpointApps", body, cancellationToken);
        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        var target = EndpointAppRoute(await ReadAsync(created, cancellationToken));

        return (target, await ReadAppAsync(target, cancellationToken));
    }
}
