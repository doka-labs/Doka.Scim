using Doka.Scim.Protocol.Discovery;

namespace Doka.Scim.Protocol.Tests.Discovery;

public sealed partial class ScimServiceCapabilitiesTests
{
    private static readonly Uri s_location = new("https://example.test/scim/ServiceProviderConfig");

    private static readonly ScimServiceCapabilities s_config = new(
        [
            new ScimAuthenticationScheme(
                "example",
                "Example",
                "Description",
                new Uri("spec", UriKind.Relative),
                new Uri("usage", UriKind.Relative),
                true),
        ],
        pagination: new ScimPaginationCapabilities(true, true, "cursor", 10, 1000, 60),
        asyncRequest: "request",
        eventUris: ["urn:example:event"],
        documentation: new Uri("guide", UriKind.Relative));

    private static readonly ScimAuthenticationScheme s_bearer = new(
        "oauthbearertoken",
        "Bearer",
        "Use a bearer token.",
        new Uri("https://example.test/bearer-spec"));

    private static readonly ScimAuthenticationScheme s_basic = new(
        "httpbasic",
        "Basic",
        "Use an account credential.",
        Documentation: new Uri("basic/help", UriKind.Relative),
        Primary: true);

    [Theory]
    [InlineData("schemas")]
    [InlineData("patch")]
    [InlineData("patch.supported")]
    [InlineData("bulk")]
    [InlineData("bulk.supported")]
    [InlineData("bulk.maxOperations")]
    [InlineData("bulk.maxPayloadSize")]
    [InlineData("filter")]
    [InlineData("filter.supported")]
    [InlineData("filter.maxResults")]
    [InlineData("changePassword")]
    [InlineData("changePassword.supported")]
    [InlineData("sort")]
    [InlineData("sort.supported")]
    [InlineData("etag")]
    [InlineData("etag.supported")]
    [InlineData("authenticationSchemes")]
    [InlineData("authenticationSchemes.type")]
    [InlineData("authenticationSchemes.name")]
    [InlineData("authenticationSchemes.description")]
    public void ToAuthorizedDocument_CoreRequirementDenied_ReturnsNull(
        string blocked
    )
    {
        // Act
        var document = s_config.ToAuthorizedDocument(s_location, path => path != blocked);

        // Assert
        Assert.Null(document);
    }

    [Theory]
    [InlineData("pagination")]
    [InlineData("pagination.cursor")]
    [InlineData("pagination.index")]
    public void ToAuthorizedDocument_RequiredPaginationPartDenied_OmitsOnlyThePaginationContainer(
        string blocked
    )
    {
        // Act
        var document = s_config.ToAuthorizedDocument(s_location, path => path != blocked);

        // Assert
        Assert.NotNull(document);
        Assert.False(document.ContainsKey("pagination"));
        Assert.NotNull(
            Assert
                .IsType<JsonNode>(document["filter"], exactMatch: false)["maxResults"]);
    }

    [Fact]
    public void ToAuthorizedDocument_OptionalDetailsDenied_ReleasesOnlyAuthorizedDetailsAndMetadata()
    {
        // Arrange
        var blocked = new HashSet<string>(StringComparer.Ordinal)
        {
            "pagination.cursorTimeout",
            "authenticationSchemes.primary",
            "authenticationSchemes.specUri",
            "documentationUri",
            "meta.location",
            "securityEvents.eventUris",
        };

        // Act
        var document = s_config.ToAuthorizedDocument(s_location, path => !blocked.Contains(path));

        // Assert
        Assert.NotNull(document);
        Assert.False(document.ContainsKey("documentationUri"));
        var auth = Assert
            .IsType<JsonNode>(
                Assert
                    .IsType<JsonNode>(document["authenticationSchemes"], exactMatch: false)[0],
                exactMatch: false)
            .AsObject();

        Assert.False(auth.ContainsKey("primary"));
        Assert.False(auth.ContainsKey("specUri"));
        Assert.NotNull(auth["documentationUri"]);
        Assert.False(
            Assert
                .IsType<JsonNode>(document["pagination"], exactMatch: false)
                .AsObject()
                .ContainsKey("cursorTimeout"));

        Assert.True(
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(document["pagination"], exactMatch: false)["cursor"],
                    exactMatch: false)
                .GetValue<bool>());

        Assert.False(
            Assert
                .IsType<JsonNode>(document["meta"], exactMatch: false)
                .AsObject()
                .ContainsKey("location"));

        Assert.Equal(
            "ServiceProviderConfig",
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(document["meta"], exactMatch: false)["resourceType"],
                    exactMatch: false)
                .GetValue<string>());

        Assert.Single(
            Assert
                .IsType<JsonNode>(document["securityEvents"], exactMatch: false)
                .AsObject());

        Assert.Equal(
            "request",
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(document["securityEvents"], exactMatch: false)["asyncRequest"],
                    exactMatch: false)
                .GetValue<string>());
    }

    [Fact]
    public void ToAuthorizedDocument_MetaDenied_OmitsMeta()
    {
        // Act
        var document = s_config.ToAuthorizedDocument(s_location, path => path != "meta");

        // Assert
        Assert.False(
            Assert
                .IsType<JsonObject>(document, exactMatch: false)
                .ContainsKey("meta"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ToAuthorizedDocument_EveryConfiguredEventHidden_ReturnsTheReadableMembersWithoutSecurityEvents(
        bool denyParent
    )
    {
        // Arrange
        var canRead = SecurityEventsHidden(denyParent);

        // Act
        var document = s_config.ToAuthorizedDocument(s_location, canRead);

        // Assert
        var configuration = Assert.IsType<JsonObject>(document, exactMatch: false);
        Assert.False(configuration.ContainsKey("securityEvents"));
        Assert.True(configuration.ContainsKey("bulk"));
        Assert.True(configuration.ContainsKey("authenticationSchemes"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ToAuthorizedDocument_EventsHiddenWithoutConfiguredEvents_OmitsSecurityEvents(
        bool denyParent
    )
    {
        // Arrange
        var canRead = SecurityEventsHidden(denyParent);
        var inactive = new ScimServiceCapabilities(
            [new ScimAuthenticationScheme("example", "Example", "Description")],
            asyncRequest: "none");

        // Act
        var document = inactive.ToAuthorizedDocument(s_location, canRead);

        // Assert
        Assert.False(
            Assert
                .IsType<JsonObject>(document, exactMatch: false)
                .ContainsKey("securityEvents"));
    }

    [Fact]
    public void ToDocument_TwoAuthenticationSchemes_PublishesOwnPropertiesOfEachAndOnePreference()
    {
        // Arrange
        var config = new ScimServiceCapabilities([s_bearer, s_basic]);

        // Act
        var document = config.ToDocument(s_location);

        // Assert
        var methods = Assert
            .IsType<JsonNode>(document["authenticationSchemes"], exactMatch: false)
            .AsArray();

        Assert.Equal(2, methods.Count);
        var first = Assert
            .IsType<JsonNode>(methods[0], exactMatch: false)
            .AsObject();

        var second = Assert
            .IsType<JsonNode>(methods[1], exactMatch: false)
            .AsObject();

        Assert.Equal(
            "oauthbearertoken",
            Assert
                .IsType<JsonNode>(first["type"], exactMatch: false)
                .GetValue<string>());

        Assert.Equal(
            "Bearer",
            Assert
                .IsType<JsonNode>(first["name"], exactMatch: false)
                .GetValue<string>());

        Assert.Equal(
            "Use a bearer token.",
            Assert
                .IsType<JsonNode>(first["description"], exactMatch: false)
                .GetValue<string>());

        Assert.Equal(
            "https://example.test/bearer-spec",
            Assert
                .IsType<JsonNode>(first["specUri"], exactMatch: false)
                .GetValue<string>());

        Assert.False(first.ContainsKey("documentationUri"));
        Assert.False(first.ContainsKey("primary"));
        Assert.Equal(
            "httpbasic",
            Assert
                .IsType<JsonNode>(second["type"], exactMatch: false)
                .GetValue<string>());

        Assert.Equal(
            "Basic",
            Assert
                .IsType<JsonNode>(second["name"], exactMatch: false)
                .GetValue<string>());

        Assert.Equal(
            "Use an account credential.",
            Assert
                .IsType<JsonNode>(second["description"], exactMatch: false)
                .GetValue<string>());

        Assert.Equal(
            "https://example.test/scim/basic/help",
            Assert
                .IsType<JsonNode>(second["documentationUri"], exactMatch: false)
                .GetValue<string>());

        Assert.False(second.ContainsKey("specUri"));
        Assert.True(
            Assert
                .IsType<JsonNode>(second["primary"], exactMatch: false)
                .GetValue<bool>());
    }

    [Fact]
    public void Constructor_TwoPrimaryAuthenticationSchemes_ThrowsArgumentException()
    {
        // Arrange
        var secondPrimary = s_bearer with { Primary = true };

        // Act
        var error = Record.Exception(() => new ScimServiceCapabilities([secondPrimary, s_basic]));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void Constructor_OnlyAuthenticationSchemes_ActivatesEveryFunctionWithTheProductBulkLimits()
    {
        // Act
        var config = new ScimServiceCapabilities([s_bearer]);

        // Assert
        Assert.True(config.Patch);
        Assert.True(config.Filter);
        Assert.True(config.Sort);
        Assert.True(config.ChangePassword);
        Assert.True(config.Bulk);
        Assert.Equal(1000, config.BulkMaxOperations);
        Assert.Equal(10485760, config.BulkMaxPayloadSize);
    }

    [Fact]
    public void ToDocument_OnlyAuthenticationSchemes_PublishesEveryFunctionAsSupported()
    {
        // Arrange
        var config = new ScimServiceCapabilities([s_bearer]);

        // Act
        var document = config.ToDocument(s_location);

        // Assert
        Assert.True(
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(document["patch"], exactMatch: false)["supported"],
                    exactMatch: false)
                .GetValue<bool>());

        Assert.True(
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(document["filter"], exactMatch: false)["supported"],
                    exactMatch: false)
                .GetValue<bool>());

        Assert.True(
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(document["sort"], exactMatch: false)["supported"],
                    exactMatch: false)
                .GetValue<bool>());

        Assert.True(
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(document["changePassword"], exactMatch: false)["supported"],
                    exactMatch: false)
                .GetValue<bool>());

        Assert.True(
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(document["etag"], exactMatch: false)["supported"],
                    exactMatch: false)
                .GetValue<bool>());

        Assert.True(
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(document["bulk"], exactMatch: false)["supported"],
                    exactMatch: false)
                .GetValue<bool>());

        Assert.Equal(
            1000,
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(document["bulk"], exactMatch: false)["maxOperations"],
                    exactMatch: false)
                .GetValue<int>());

        Assert.Equal(
            10485760,
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(document["bulk"], exactMatch: false)["maxPayloadSize"],
                    exactMatch: false)
                .GetValue<int>());

        Assert.Equal(
            1000,
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(document["filter"], exactMatch: false)["maxResults"],
                    exactMatch: false)
                .GetValue<int>());
    }

    [Fact]
    public void ToDocument_EveryFunctionSwitchedOff_PublishesEveryFunctionAsUnsupported()
    {
        // Arrange
        var config = new ScimServiceCapabilities(
            [s_bearer],
            false,
            false,
            false,
            false,
            false,
            bulkMaxOperations: 0);

        // Act
        var document = config.ToDocument(s_location);

        // Assert
        Assert.False(
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(document["patch"], exactMatch: false)["supported"],
                    exactMatch: false)
                .GetValue<bool>());

        Assert.False(
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(document["filter"], exactMatch: false)["supported"],
                    exactMatch: false)
                .GetValue<bool>());

        Assert.False(
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(document["sort"], exactMatch: false)["supported"],
                    exactMatch: false)
                .GetValue<bool>());

        Assert.False(
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(document["changePassword"], exactMatch: false)["supported"],
                    exactMatch: false)
                .GetValue<bool>());

        Assert.False(
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(document["etag"], exactMatch: false)["supported"],
                    exactMatch: false)
                .GetValue<bool>());

        Assert.False(
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(document["bulk"], exactMatch: false)["supported"],
                    exactMatch: false)
                .GetValue<bool>());

        Assert.Equal(
            0,
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(document["bulk"], exactMatch: false)["maxOperations"],
                    exactMatch: false)
                .GetValue<int>());

        Assert.Equal(
            0,
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(document["bulk"], exactMatch: false)["maxPayloadSize"],
                    exactMatch: false)
                .GetValue<int>());
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(null, 0)]
    [InlineData(0, 0)]
    public void Constructor_ZeroBulkLimit_SwitchesBulkOff(
        int? operations,
        int? bytes
    )
    {
        // Act
        var config = new ScimServiceCapabilities([s_bearer], bulkMaxOperations: operations, bulkMaxPayloadSize: bytes);

        // Assert
        Assert.False(config.Bulk);
        Assert.Equal(0, config.BulkMaxOperations);
        Assert.Equal(0, config.BulkMaxPayloadSize);
    }

    [Theory]
    [InlineData(37, null, 37, 10485760)]
    [InlineData(null, 65536, 1000, 65536)]
    [InlineData(37, 65536, 37, 65536)]
    public void Constructor_PositiveBulkLimit_KeepsTheProductLimitForAnOmittedOne(
        int? operations,
        int? bytes,
        int expectedOperations,
        int expectedBytes
    )
    {
        // Act
        var config = new ScimServiceCapabilities([s_bearer], bulkMaxOperations: operations, bulkMaxPayloadSize: bytes);

        // Assert
        Assert.True(config.Bulk);
        Assert.Equal(expectedOperations, config.BulkMaxOperations);
        Assert.Equal(expectedBytes, config.BulkMaxPayloadSize);
    }

    [Theory]
    [InlineData(0, 65536)]
    [InlineData(37, 0)]
    public void Constructor_ZeroBulkLimitBesideAPositiveOne_ThrowsArgumentException(
        int operations,
        int bytes
    )
    {
        // Act
        var error = Record.Exception(() => new ScimServiceCapabilities(
            [s_bearer],
            bulkMaxOperations: operations,
            bulkMaxPayloadSize: bytes));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [InlineData(-1, null)]
    [InlineData(null, -1)]
    public void Constructor_NegativeBulkLimit_ThrowsArgumentOutOfRangeException(
        int? operations,
        int? bytes
    )
    {
        // Act
        var error = Record.Exception(() => new ScimServiceCapabilities(
            [s_bearer],
            bulkMaxOperations: operations,
            bulkMaxPayloadSize: bytes));

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
    }

    [Fact]
    public void ToDocument_ReferenceFilterDenyingEverything_AsksOnlyForReferenceMembersAndKeepsOtherDetails()
    {
        // Arrange
        var called = new HashSet<string>(StringComparer.Ordinal);

        // Act
        var document = s_config.ToDocument(
            s_location,
            path =>
            {
                called.Add(path);
                return false;
            });

        // Assert
        Assert.True(
            called.SetEquals(
                ["documentationUri", "authenticationSchemes.specUri", "authenticationSchemes.documentationUri"]));

        Assert.NotNull(
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(document["authenticationSchemes"], exactMatch: false)[0],
                    exactMatch: false)["primary"]);

        Assert.NotNull(
            Assert
                .IsType<JsonNode>(document["pagination"], exactMatch: false)["cursorTimeout"]);
    }

    [Fact]
    public void ToAuthorizedDocument_EverythingReadable_EqualsTheUnfilteredDocument()
    {
        // Arrange
        var unfiltered = s_config.ToDocument(s_location);

        // Act
        var authorized = s_config.ToAuthorizedDocument(s_location, _ => true);

        // Assert
        Assert.True(JsonNode.DeepEquals(unfiltered, authorized));
    }

    private static Func<string, bool> SecurityEventsHidden(
        bool denyParent
    ) => path => denyParent
        ? path != "securityEvents"
        : !path.StartsWith("securityEvents.", StringComparison.Ordinal);
}
