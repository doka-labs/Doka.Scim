namespace Doka.AspNetCore.Scim.Tests.Scenarios;

public sealed partial class ScimCrossDomainJourneyTests
{
    [Fact]
    public async Task GetResourceType_UserType_AdvertisesTheEnterpriseExtension()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var peer = await StartPeerAsync(cancellationToken);

        // Act
        using var types = await peer.GetAsync("owner", "ResourceTypes/User", cancellationToken);
        var body = await BodyAsync(types, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, types.StatusCode);
        Assert.Contains(
            Assert
                .IsType<JsonNode>(body["schemaExtensions"], exactMatch: false)
                .AsArray(),
            item => Assert
                    .IsType<JsonNode>(
                        Assert
                            .IsType<JsonNode>(item, exactMatch: false)["schema"],
                        exactMatch: false)
                    .GetValue<string>()
                == ScimRegionalPeer.Enterprise);
    }

    [Fact]
    public async Task GetSchema_CoreUserSchema_DescribesEmailsAsMultiValuedComplex()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var peer = await StartPeerAsync(cancellationToken);

        // Act
        var core = await ReadJsonAsync(peer, "owner", "Schemas/" + ScimIdentitySchemas.User.Id, cancellationToken);

        // Assert
        var emails = Assert.IsType<JsonNode>(
            Assert
                .IsType<JsonNode>(core["attributes"], exactMatch: false)
                .AsArray()
                .Single(item => Assert
                        .IsType<JsonNode>(
                            Assert
                                .IsType<JsonNode>(item, exactMatch: false)["name"],
                            exactMatch: false)
                        .GetValue<string>()
                    == "emails"),
            exactMatch: false);

        Assert.True(
            Assert
                .IsType<JsonNode>(emails["multiValued"], exactMatch: false)
                .GetValue<bool>());

        Assert.Equal(
            "complex",
            Assert
                .IsType<JsonNode>(emails["type"], exactMatch: false)
                .GetValue<string>());
    }

    [Fact]
    public async Task GetSchema_EnterpriseSchema_DescribesTheDepartment()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var peer = await StartPeerAsync(cancellationToken);

        // Act
        var enterprise = await ReadJsonAsync(
            peer,
            "owner",
            "Schemas/" + ScimRegionalPeer.Enterprise,
            cancellationToken);

        // Assert
        Assert.Contains(
            Assert
                .IsType<JsonNode>(enterprise["attributes"], exactMatch: false)
                .AsArray(),
            item => Assert
                    .IsType<JsonNode>(
                        Assert
                            .IsType<JsonNode>(item, exactMatch: false)["name"],
                        exactMatch: false)
                    .GetValue<string>()
                == "department");
    }

    [Fact]
    public async Task PostUser_ComplexEnterpriseUser_Returns201WithALocationOnTheReceivingPeer()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var source = await StartPeerAsync(cancellationToken);

        // Act
        using var created = await PostUserAsync(source, Fixture(), cancellationToken);
        var original = await BodyAsync(created, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(
            source.Address.Authority,
            new Uri(
                Assert
                    .IsType<JsonNode>(
                        Assert
                            .IsType<JsonNode>(original["meta"], exactMatch: false)["location"],
                        exactMatch: false)
                    .GetValue<string>()).Authority);
    }

    [Fact]
    public async Task PostUser_RepresentationExportedFromAnotherPeer_Returns201WithItsOwnIdAndLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var source = await StartPeerAsync(cancellationToken);
        await using var destination = await StartPeerAsync(cancellationToken);
        var original = await CreateUserAsync(source, Fixture(), cancellationToken);
        var portable = await ExportAsync(source, "owner", PathOf(original), cancellationToken);

        // Act
        using var imported = await PostUserAsync(destination, portable, cancellationToken);
        var local = await BodyAsync(imported, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, imported.StatusCode);
        Assert.NotEqual(
            Assert
                .IsType<JsonNode>(original["id"], exactMatch: false)
                .GetValue<string>(),
            Assert
                .IsType<JsonNode>(local["id"], exactMatch: false)
                .GetValue<string>());

        Assert.Equal(
            destination.Address.Authority,
            new Uri(
                Assert
                    .IsType<JsonNode>(
                        Assert
                            .IsType<JsonNode>(local["meta"], exactMatch: false)["location"],
                        exactMatch: false)
                    .GetValue<string>()).Authority);
    }

    [Fact]
    public async Task GetUser_UserImportedFromAnotherPeer_ReturnsTheExportedRepresentation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var source = await StartPeerAsync(cancellationToken);
        await using var destination = await StartPeerAsync(cancellationToken);
        var originalPath = await CreateUserPathAsync(source, cancellationToken);
        var portable = await ExportAsync(source, "owner", originalPath, cancellationToken);
        var local = await CreateUserAsync(destination, portable, cancellationToken);

        // Act
        var roundTrip = await ExportAsync(destination, "owner", PathOf(local), cancellationToken);

        // Assert
        Assert.True(JsonNode.DeepEquals(portable, roundTrip));
        Assert.Equal(
            2,
            Assert
                .IsType<JsonNode>(roundTrip["emails"], exactMatch: false)
                .AsArray()
                .Count);

        Assert.Equal(
            "Private-Family",
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(roundTrip["name"], exactMatch: false)["familyName"],
                    exactMatch: false)
                .GetValue<string>());

        Assert.Equal(
            "Private-Identifier",
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(roundTrip[ScimRegionalPeer.Enterprise], exactMatch: false)["employeeNumber"],
                    exactMatch: false)
                .GetValue<string>());
    }
}
