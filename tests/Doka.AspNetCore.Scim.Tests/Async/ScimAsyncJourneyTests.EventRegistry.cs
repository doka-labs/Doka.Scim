using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string EventPrefix = "urn:ietf:params:scim:event:";
    private const string EventVersion = "W/\"revision\"";

    private static readonly string[] s_registeredEventNames =
    [
        "feed:add", "feed:remove", "prov:create:notice", "prov:create:full",
        "prov:patch:notice", "prov:patch:full", "prov:put:notice", "prov:put:full",
        "prov:delete", "prov:activate", "prov:deactivate", "misc:asyncresp",
    ];

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string> RegisteredEventNames { get; } = new(s_registeredEventNames);

    public static TheoryData<string> ProvisioningNoticeEvents { get; } = new(
        "prov:create:notice",
        "prov:patch:notice",
        "prov:put:notice");

    public static TheoryData<string> TransitionEvents { get; } = new(
        "feed:add",
        "feed:remove",
        "prov:delete",
        "prov:activate",
        "prov:deactivate");

    [Fact]
    public async Task GetServiceProviderConfig_RegisteredEventUris_AdvertisesExactlyThem()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var registered = s_registeredEventNames
            .Select(name => EventPrefix + name)
            .ToArray();

        _authority.OriginalCapabilities = () => new ScimServiceCapabilities(
            [new ScimAuthenticationScheme("test", "Test", "Test authentication.")],
            patch: true,
            asyncRequest: "request",
            eventUris: registered);

        // Act
        using var discovery = await SendAsync(HttpMethod.Get, "ServiceProviderConfig", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, discovery.StatusCode);
        var config = await ReadAsync(discovery, cancellationToken);
        Assert.Equal(
            "urn:ietf:params:scim:schemas:core:2.0:ServiceProviderConfig",
            Assert
                .Single(
                    config
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(
            registered.Order(StringComparer.Ordinal),
            config
                .GetProperty("securityEvents")
                .GetProperty("eventUris")
                .EnumerateArray()
                .Select(uri => uri.GetString())
                .Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(RegisteredEventNames))]
    public async Task VerifyAsync_SignedRegisteredEvent_CarriesOnlyItsEventUriAndTheTransaction(
        string name
    )
    {
        // Arrange
        var signed = SignRegisteredEvent(name);

        // Act
        var claims = await ScimSetCodec.VerifyAsync(signed, Authority.Issuer, Authority.Audience, _authority.Key);

        // Assert
        Assert.Equal(
            "shared-operation",
            claims
                .GetProperty("txn")
                .GetString());

        Assert.Equal(
            EventPrefix + name,
            Assert.Single(
                    claims
                        .GetProperty("events")
                        .EnumerateObject())
                .Name);
    }

    [Fact]
    public async Task VerifyAsync_EveryRegisteredEventSignedForTheSameOperation_HasADistinctJti()
    {
        // Arrange
        var tokens = s_registeredEventNames
            .Select(SignRegisteredEvent)
            .ToArray();

        // Act
        List<string?> ids = [];
        foreach (var token in tokens)
        {
            ids.Add(
                (await ScimSetCodec.VerifyAsync(token, Authority.Issuer, Authority.Audience, _authority.Key))
                .GetProperty("jti")
                .GetString());
        }

        // Assert
        Assert.Equal(
            ids.Count,
            ids
                .Distinct(StringComparer.Ordinal)
                .Count());
    }

    [Theory]
    [MemberData(nameof(ProvisioningNoticeEvents))]
    public async Task VerifyAsync_ProvisioningNoticeEvent_CarriesTheVersionAndChangedAttributesWithoutData(
        string name
    )
    {
        // Arrange
        var signed = SignRegisteredEvent(name);

        // Act
        var item = await VerifySingleEventAsync(signed);

        // Assert
        Assert.Equal(
            EventVersion,
            item
                .GetProperty("version")
                .GetString());

        string[] expected = name == "prov:create:notice"
            ? ["id", "userName"]
            : ["userName"];

        Assert.Equal(
            expected,
            item
                .GetProperty("attributes")
                .EnumerateArray()
                .Select(attribute => attribute.GetString()));

        Assert.False(item.TryGetProperty("data", out _));
    }

    [Theory]
    [InlineData("prov:create:full", true)]
    [InlineData("prov:put:full", false)]
    public async Task VerifyAsync_FullCreateOrPutEvent_CarriesTheVersionAndTheResourceData(
        string name,
        bool withId
    )
    {
        // Arrange
        var signed = SignRegisteredEvent(name);

        // Act
        var item = await VerifySingleEventAsync(signed);

        // Assert
        Assert.Equal(
            EventVersion,
            item
                .GetProperty("version")
                .GetString());

        Assert.False(item.TryGetProperty("attributes", out _));
        var payload = item.GetProperty("data");
        Assert.Equal(
            "member",
            payload
                .GetProperty("userName")
                .GetString());

        Assert.Equal(withId, payload.TryGetProperty("id", out _));
    }

    [Fact]
    public async Task VerifyAsync_FullPatchEvent_CarriesTheVersionAndThePatchOperation()
    {
        // Arrange
        var signed = SignRegisteredEvent("prov:patch:full");

        // Act
        var item = await VerifySingleEventAsync(signed);

        // Assert
        Assert.Equal(
            EventVersion,
            item
                .GetProperty("version")
                .GetString());

        Assert.False(item.TryGetProperty("attributes", out _));
        var op = Assert.Single(
            item
                .GetProperty("data")
                .GetProperty("Operations")
                .EnumerateArray());

        Assert.Equal(
            "userName",
            op
                .GetProperty("path")
                .GetString());

        Assert.Equal(
            "member",
            op
                .GetProperty("value")
                .GetString());
    }

    [Fact]
    public async Task VerifyAsync_AsyncResponseEvent_CarriesTheMethodAndStatus()
    {
        // Arrange
        var signed = SignRegisteredEvent("misc:asyncresp");

        // Act
        var item = await VerifySingleEventAsync(signed);

        // Assert
        Assert.Equal(
            "DELETE",
            item
                .GetProperty("method")
                .GetString());

        Assert.Equal(
            "204",
            item
                .GetProperty("status")
                .GetString());
    }

    [Theory]
    [MemberData(nameof(TransitionEvents))]
    public async Task VerifyAsync_TransitionEvent_CarriesAnEmptyPayload(
        string name
    )
    {
        // Arrange
        var signed = SignRegisteredEvent(name);

        // Act
        var item = await VerifySingleEventAsync(signed);

        // Assert
        Assert.Empty(item.EnumerateObject());
    }

    /// <summary>Signs the registered event, built the way the provider builds it, for one shared operation.</summary>
    private string SignRegisteredEvent(
        string name
    )
    {
        var parts = name.Split(':');
        JsonObject events;
        if (parts.Length == 3)
        {
            var method = parts[1] switch
            {
                "create" => "POST",
                "patch" => "PATCH",
                _ => "PUT",
            };

            var data = method switch
            {
                "POST" => JsonNode.Parse(
                    """{"schemas":"""
                    + """["urn:ietf:params:scim:schemas:core:2.0:User"],"id":"1","userName":"member"}"""),
                "PUT" => JsonNode.Parse(
                    """{"schemas":""" + """["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"member"}"""),
                _ => JsonNode.Parse(
                    """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
                    + """{"op":"replace","path":"userName","value":"member"}]}"""),
            };

            events = parts[2] == "full"
                ? ScimSecurityEvents.Provisioning(
                    method,
                    null,
                    Assert
                        .IsType<JsonNode>(data, exactMatch: false)
                        .AsObject(),
                    EventVersion)
                : ScimSecurityEvents.Provisioning(method, ["userName"], null, EventVersion);
        }
        else
        {
            events = name == "misc:asyncresp"
                ? ScimSecurityEvents.Completed("DELETE", 204, "/Users/1", null)
                : ScimSecurityEvents.Transition("urn:ietf:params:scim:event:" + name);
        }

        return ScimSetCodec.Sign(
            Authority.Issuer,
            Authority.Audience,
            "shared-operation",
            "/Users/1",
            events,
            s_resultClockStart,
            new SigningCredentials(_authority.Key, SecurityAlgorithms.EcdsaSha256));
    }

    private async Task<JsonElement> VerifySingleEventAsync(
        string signed
    ) => (await ScimSetCodec.VerifyAsync(signed, Authority.Issuer, Authority.Audience, _authority.Key))
        .GetProperty("events")
        .EnumerateObject()
        .Single()
        .Value;
}
