using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Doka.Scim.Protocol.Async;
using Microsoft.IdentityModel.Tokens;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed partial class ScimKnownEventPayloadTests
{
    private const string Names = """["userName"]""";
    private const string Created = """{"schemas":["urn:custom:record"],"id":"id"}""";
    private const string Replaced = """{"schemas":["urn:custom:record"]}""";

    private const string Patched = """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
        + """{"op":"remove","path":"title"}]}""";

    public static TheoryData<string, string> ExactlyOneRepresentation => new()
    {
        { "prov:create:notice", $$"""{"attributes":{{Names}}}""" },
        { "prov:create:full", $$"""{"data":{{Created}}}""" },
        { "prov:put:notice", $$"""{"attributes":{{Names}}}""" },
        { "prov:put:full", $$"""{"data":{{Replaced}}}""" },
        { "prov:patch:notice", $$"""{"attributes":{{Names}}}""" },
        { "prov:patch:full", $$"""{"data":{{Patched}}}""" },
    };

    public static TheoryData<string, string> BothOrNeitherRepresentation => new()
    {
        { "prov:create:notice", $$"""{"attributes":{{Names}},"data":{{Created}}}""" },
        { "prov:create:full", $$"""{"data":{{Created}},"attributes":{{Names}}}""" },
        { "prov:put:notice", $$"""{"attributes":{{Names}},"data":{{Replaced}}}""" },
        { "prov:put:full", $$"""{"data":{{Replaced}},"attributes":{{Names}}}""" },
        { "prov:patch:notice", $$"""{"attributes":{{Names}},"data":{{Patched}}}""" },
        { "prov:patch:full", $$"""{"data":{{Patched}},"attributes":{{Names}}}""" },
        { "prov:create:notice", "{}" },
        { "prov:create:full", "{}" },
        { "prov:put:notice", """{"version":"W/\"v1\""}""" },
        { "prov:put:full", """{"version":"W/\"v1\""}""" },
        { "prov:patch:notice", "{}" },
        { "prov:patch:full", "{}" },
    };

    [Theory]
    [MemberData(nameof(ExactlyOneRepresentation))]
    public async Task VerifyAsync_ProvisioningEventWithExactlyItsRepresentation_ReturnsThePayload(
        string name,
        string json
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var signing = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256);
        var events = Events(name, json);
        var token = SignIndependently(events, signing);

        // Act
        var claims = await ScimSetCodec.VerifyAsync(token, "issuer", "receiver", key, eventPolicy: s_allowed);

        // Assert
        Assert.True(
            JsonNode.DeepEquals(
                events[Uri(name)],
                JsonNode.Parse(
                    claims
                        .GetProperty("events")
                        .GetProperty(Uri(name))
                        .GetRawText())));
    }

    [Theory]
    [MemberData(nameof(BothOrNeitherRepresentation))]
    public void Sign_ProvisioningEventWithBothOrNeitherRepresentation_ThrowsArgumentException(
        string name,
        string json
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signing = new SigningCredentials(new ECDsaSecurityKey(ecdsa), SecurityAlgorithms.EcdsaSha256);
        var events = Events(name, json);

        // Act
        var error = Record.Exception(() => Sign(events, signing));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [MemberData(nameof(BothOrNeitherRepresentation))]
    public async Task VerifyAsync_ProvisioningEventWithBothOrNeitherRepresentation_RejectsWithBadRequest(
        string name,
        string json
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var signing = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256);
        var token = SignIndependently(Events(name, json), signing);

        // Act
        var error = await Record.ExceptionAsync(() => ScimSetCodec.VerifyAsync(
            token,
            "issuer",
            "receiver",
            key,
            eventPolicy: s_allowed));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, null), (rejection.Status, rejection.ScimType));
        Assert.Equal("Invalid security event token.", rejection.Message);
    }
}
