namespace Doka.AspNetCore.Scim.Tests.Scenarios;

public sealed partial class ScimCrossDomainJourneyTests
{
    [Fact]
    public async Task GetUser_RegionAReadsTheOriginUser_Returns200()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var origin = await StartPeerAsync(cancellationToken);
        var originPath = await CreateUserPathAsync(origin, cancellationToken);

        // Act
        using var exported = await origin.GetAsync("region-a", originPath, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, exported.StatusCode);
    }

    [Fact]
    public async Task PostUser_RepresentationReleasedToRegionA_Returns201UnderAPathOfThePartner()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var origin = await StartPeerAsync(cancellationToken);
        await using var partner = await StartPeerAsync(cancellationToken);
        var originPath = await CreateUserPathAsync(origin, cancellationToken);
        var released = await ExportAsync(origin, "region-a", originPath, cancellationToken);

        // Act
        using var imported = await PostUserAsync(partner, released, cancellationToken);
        var partnerPath = PathOf(await BodyAsync(imported, cancellationToken));

        // Assert
        Assert.Equal(HttpStatusCode.Created, imported.StatusCode);
        Assert.NotEqual(originPath, partnerPath);
    }

    [Fact]
    public async Task PatchUser_PartnerCorrectsItsCopy_Returns200AndLeavesTheOriginUserUnchanged()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var transfer = await ReturnTransfer.StartAsync(cancellationToken);

        // Act
        using var changed = await PatchNameAsync(
            transfer.Partner,
            transfer.PartnerPath,
            "Partner correction",
            cancellationToken);

        var before = await ReadJsonAsync(transfer.Origin, "owner", transfer.OriginPath, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(
            "First",
            Assert
                .IsType<JsonNode>(before["displayName"], exactMatch: false)
                .GetValue<string>());
    }

    [Fact]
    public async Task GetUser_RegionBReadsThePartnerCopy_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var transfer = await ReturnTransfer.StartAsync(cancellationToken);
        await transfer.CorrectAtPartnerAsync(cancellationToken);

        // Act
        using var denied = await transfer.Partner.GetAsync("region-b", transfer.PartnerPath, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
    }

    [Fact]
    public async Task GetUser_RegionAReadsTheCorrectedPartnerCopy_Returns200WithoutTheFamilyName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var transfer = await ReturnTransfer.StartAsync(cancellationToken);
        await transfer.CorrectAtPartnerAsync(cancellationToken);

        // Act
        using var returned = await transfer.Partner.GetAsync("region-a", transfer.PartnerPath, cancellationToken);
        var authorized = await BodyAsync(returned, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, returned.StatusCode);
        Assert.False(
            Assert
                .IsType<JsonNode>(authorized["name"], exactMatch: false)
                .AsObject()
                .ContainsKey("familyName"));
    }

    [Fact]
    public async Task PatchUser_OriginAppliesTheNameReturnedByThePartner_KeepsItsOwnFamilyName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var transfer = await ReturnTransfer.StartAsync(cancellationToken);
        await transfer.CorrectAtPartnerAsync(cancellationToken);
        var authorized = await ReadJsonAsync(transfer.Partner, "region-a", transfer.PartnerPath, cancellationToken);

        // Act
        using var changed = await PatchNameAsync(
            transfer.Origin,
            transfer.OriginPath,
            Assert
                .IsType<JsonNode>(authorized["displayName"], exactMatch: false)
                .GetValue<string>(),
            cancellationToken);

        var stored = await ReadJsonAsync(transfer.Origin, "owner", transfer.OriginPath, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(
            "Partner correction",
            Assert
                .IsType<JsonNode>(stored["displayName"], exactMatch: false)
                .GetValue<string>());

        Assert.Equal(
            "Private-Family",
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(stored["name"], exactMatch: false)["familyName"],
                    exactMatch: false)
                .GetValue<string>());
    }

    [Fact]
    public async Task PatchUser_OriginCorrectsLocallyAfterTheReturn_LeavesThePartnerCopyUnchanged()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var transfer = await ReturnTransfer.StartAsync(cancellationToken);
        await transfer.CorrectAtPartnerAsync(cancellationToken);
        await RenameAsync(transfer.Origin, transfer.OriginPath, "Partner correction", cancellationToken);

        // Act
        using var changed = await PatchNameAsync(
            transfer.Origin,
            transfer.OriginPath,
            "Local correction",
            cancellationToken);

        var independent = await ReadJsonAsync(transfer.Partner, "owner", transfer.PartnerPath, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(
            "Partner correction",
            Assert
                .IsType<JsonNode>(independent["displayName"], exactMatch: false)
                .GetValue<string>());
    }

    [Fact]
    public async Task Transfer_RegionWithoutAccessToTheSource_ImportsNothingIntoItsDestination()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var source = await StartRegionalSourceAsync(cancellationToken);
        await using var blocked = await StartPeerAsync(cancellationToken);
        var path = await CreateUserPathAsync(source, cancellationToken);

        // Act
        var transfer = await TransferAsync(source, "region-b", path, blocked, cancellationToken);
        var stored = await blocked.StoredUsersAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, transfer.Fetched);
        Assert.Null(transfer.ImportedId);
        Assert.Equal(0, stored);
    }

    [Fact]
    public async Task Transfer_RegionWithAccessToTheSource_ImportsExactlyOneUserIntoItsDestination()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var source = await StartRegionalSourceAsync(cancellationToken);
        await using var approved = await StartPeerAsync(cancellationToken);
        var path = await CreateUserPathAsync(source, cancellationToken);

        // Act
        var transfer = await TransferAsync(source, "region-a", path, approved, cancellationToken);
        var stored = await approved.StoredUsersAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, transfer.Fetched);
        Assert.Equal(HttpStatusCode.Created, transfer.Imported);
        Assert.IsType<string>(transfer.ImportedId);
        Assert.Equal(1, stored);
    }

    [Fact]
    public async Task GetUser_UserTransferredForRegionA_HoldsOnlyTheFieldsAuthorizedForTheRegion()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var source = await StartRegionalSourceAsync(cancellationToken);
        await using var approved = await StartPeerAsync(cancellationToken);
        var path = await CreateUserPathAsync(source, cancellationToken);
        var transfer = await TransferAsync(source, "region-a", path, approved, cancellationToken);

        // Act
        using var lookup = await approved.GetAsync("owner", "Users/" + transfer.ImportedId, cancellationToken);
        var stored = await BodyAsync(lookup, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, lookup.StatusCode);
        Assert.Equal(
            "Ada",
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(stored["name"], exactMatch: false)["givenName"],
                    exactMatch: false)
                .GetValue<string>());

        Assert.False(
            Assert
                .IsType<JsonNode>(stored["name"], exactMatch: false)
                .AsObject()
                .ContainsKey("familyName"));

        Assert.Equal(
            "Engineering",
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(stored[ScimRegionalPeer.Enterprise], exactMatch: false)["department"],
                    exactMatch: false)
                .GetValue<string>());

        Assert.False(
            Assert
                .IsType<JsonNode>(stored[ScimRegionalPeer.Enterprise], exactMatch: false)
                .AsObject()
                .ContainsKey("employeeNumber"));
    }

    [Fact]
    public async Task GetUser_OwnerReadsTheSourceAfterTheTransfers_StillReturnsThePrivateFields()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var transfers = await RegionalTransfers.CompleteAsync(cancellationToken);

        // Act
        using var ownerView = await transfers.Source.GetAsync("owner", transfers.Path, cancellationToken);
        var sourceRecord = await BodyAsync(ownerView, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, ownerView.StatusCode);
        Assert.Equal(
            "Private-Family",
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(sourceRecord["name"], exactMatch: false)["familyName"],
                    exactMatch: false)
                .GetValue<string>());

        Assert.Equal(
            "Private-Identifier",
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(sourceRecord[ScimRegionalPeer.Enterprise], exactMatch: false)[
                            "employeeNumber"],
                    exactMatch: false)
                .GetValue<string>());
    }

    [Fact]
    public async Task Poll_SourceDoesNotPermitNoticesDuringTheTransfers_Returns200WithoutASet()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var transfers = await RegionalTransfers.CompleteAsync(cancellationToken);

        // Act
        using var poll = await PollAsync(transfers.Source, "region-a", cancellationToken);
        var body = await BodyAsync(poll, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, poll.StatusCode);
        Assert.Empty(
            Assert
                .IsType<JsonNode>(body["sets"], exactMatch: false)
                .AsObject());
    }

    private static async Task<ScimRegionalPeer> StartRegionalSourceAsync(
        CancellationToken cancellationToken
    )
    {
        var source = await StartPeerAsync(cancellationToken);
        source.PermitDepartment = true;
        source.PermitNotice = false;

        return source;
    }

    private static async Task<TransferResult> TransferAsync(
        ScimRegionalPeer source,
        string actor,
        string path,
        ScimRegionalPeer recipient,
        CancellationToken cancellationToken
    )
    {
        using var fetched = await source.GetAsync(actor, path, cancellationToken);
        if (fetched.StatusCode != HttpStatusCode.OK)
        {
            return new TransferResult(fetched.StatusCode, null, null);
        }

        var body = await BodyAsync(fetched, cancellationToken);
        body.Remove("id");
        body.Remove("meta");
        using var imported = await PostUserAsync(recipient, body, cancellationToken);

        return new TransferResult(
            fetched.StatusCode,
            imported.StatusCode,
            Assert
                .IsType<JsonNode>((await BodyAsync(imported, cancellationToken))["id"], exactMatch: false)
                .GetValue<string>());
    }

    private sealed record TransferResult(
        HttpStatusCode Fetched,
        HttpStatusCode? Imported,
        string? ImportedId
    );

    private sealed class ReturnTransfer : IAsyncDisposable
    {
        private ReturnTransfer(
            ScimRegionalPeer origin,
            ScimRegionalPeer partner,
            string originPath,
            string partnerPath
        )
        {
            Origin = origin;
            Partner = partner;
            OriginPath = originPath;
            PartnerPath = partnerPath;
        }

        internal ScimRegionalPeer Origin { get; }
        internal ScimRegionalPeer Partner { get; }
        internal string OriginPath { get; }
        internal string PartnerPath { get; }

        public async ValueTask DisposeAsync()
        {
            await Partner.DisposeAsync();
            await Origin.DisposeAsync();
        }

        internal static async Task<ReturnTransfer> StartAsync(
            CancellationToken cancellationToken
        )
        {
            var origin = await StartPeerAsync(cancellationToken);
            var partner = await StartPeerAsync(cancellationToken);
            var originPath = await CreateUserPathAsync(origin, cancellationToken);
            var released = await ExportAsync(origin, "region-a", originPath, cancellationToken);
            var partnerPath = PathOf(await CreateUserAsync(partner, released, cancellationToken));

            return new ReturnTransfer(origin, partner, originPath, partnerPath);
        }

        internal Task CorrectAtPartnerAsync(
            CancellationToken cancellationToken
        ) => RenameAsync(Partner, PartnerPath, "Partner correction", cancellationToken);
    }

    private sealed class RegionalTransfers : IAsyncDisposable
    {
        private readonly ScimRegionalPeer _approved;
        private readonly ScimRegionalPeer _blocked;

        private RegionalTransfers(
            ScimRegionalPeer source,
            ScimRegionalPeer approved,
            ScimRegionalPeer blocked,
            string path
        )
        {
            Source = source;
            _approved = approved;
            _blocked = blocked;
            Path = path;
        }

        internal ScimRegionalPeer Source { get; }
        internal string Path { get; }

        public async ValueTask DisposeAsync()
        {
            await _blocked.DisposeAsync();
            await _approved.DisposeAsync();
            await Source.DisposeAsync();
        }

        internal static async Task<RegionalTransfers> CompleteAsync(
            CancellationToken cancellationToken
        )
        {
            var source = await StartRegionalSourceAsync(cancellationToken);
            var approved = await StartPeerAsync(cancellationToken);
            var blocked = await StartPeerAsync(cancellationToken);
            var path = await CreateUserPathAsync(source, cancellationToken);
            await TransferAsync(source, "region-b", path, blocked, cancellationToken);
            await TransferAsync(source, "region-a", path, approved, cancellationToken);

            return new RegionalTransfers(source, approved, blocked, path);
        }
    }
}
