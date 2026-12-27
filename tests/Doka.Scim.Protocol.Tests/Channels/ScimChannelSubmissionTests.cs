using System.Text.Json;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Patch;
using Doka.Scim.Protocol.Provisioning;

namespace Doka.Scim.Protocol.Tests.Channels;

public sealed class ScimChannelSubmissionTests
{
    private const string Work = "emails[type eq \"work\"]";
    private const string Home = "emails[type eq \"home\"]";
    private const string Other = "emails[type eq \"other\"]";

    private const string Alice = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"id":"1","userName":"alice",
        "name":{"givenName":"Alice","familyName":"Archer"},"emails":[
        {"type":"work","value":"w@example","display":"W","primary":true},
        {"type":"home","value":"h@example"},{"type":"other","value":"o@example"}]}
        """;

    [Theory]
    [InlineData("""{"op":"replace","path":"emails[type eq \"work\"].value","value":"x@example"}""", Work)]
    [InlineData("""{"op":"replace","path":"emails[value eq \"h@example\"].display","value":"H"}""", Home)]
    [InlineData("""{"op":"replace","path":"emails[primary eq true].value","value":"x@example"}""", Work)]
    [InlineData("""{"op":"add","path":"emails","value":[{"type":"work","value":"x@example"}]}""", Work)]
    [InlineData("""{"op":"add","path":"emails","value":[{"type":"home","value":"h@example"}]}""", Home)]
    [InlineData("""{"op":"add","path":"emails","value":[{"value":"x@example"}]}""", "emails")]
    [InlineData("""{"op":"replace","path":"emails","value":[{"type":"home","value":"h@example"}]}""", Home)]
    [InlineData("""{"op":"replace","path":"emails.display","value":"E"}""", Home, Other, Work)]
    [InlineData("""{"op":"replace","path":"emails[type eq \"work\"].type","value":"other"}""", Other)]
    [InlineData(
        """
        {"op":"replace","path":"emails[type eq \"work\"].type","value":"home"},
        {"op":"replace","path":"emails[type eq \"home\"].display","value":"H"}
        """,
        Home)]
    [InlineData("""{"op":"replace","path":"name","value":{"givenName":"Al"}}""", "name.givenName")]
    [InlineData("""{"op":"add","value":{"name":{"familyName":"Archer"}}}""", "name.familyName")]
    [InlineData("""{"op":"replace","path":"name.givenName","value":"Alice"}""", "name.givenName")]
    [InlineData("""{"op":"remove","path":"emails[type eq \"work\"]"}""")]
    public void FromPatch_Operations_SendsOnlyTheFieldsTheyAddress(
        string operations,
        params string[] expected
    )
    {
        // Act
        var submission = Submit(operations);

        // Assert
        Assert.Equal(
            expected,
            submission
                .Sent
                .Select(field => field.Field.Path)
                .Order(StringComparer.Ordinal));
    }

    [Fact]
    public void FromPatch_RemovalOfOnePartOfAnElement_WritesItsTypeWithoutSendingIt()
    {
        // Act
        var submission = Submit("""{"op":"remove","path":"emails[type eq \"work\"].display"}""");

        // Assert
        Assert.Empty(submission.Sent);
        Assert.Equal(
            [Work],
            submission
                .Written
                .Select(field => field.Path)
                .ToList());
    }

    private static ScimChannelSubmission Submit(
        string operations
    )
    {
        var type = ScimIdentityResourceTypes.User;
        var patch = ScimPatchApplicator.ApplyDraft(
            JsonElement.Parse(Alice),
            type,
            ScimPatchParser.ParseElement(
                JsonElement.Parse(
                    "{\"schemas\":[\"" + ScimMessageUris.PatchOp + "\"],\"Operations\":[" + operations + "]}"),
                type),
            new ScimFilterEvaluator(),
            null,
            null,
            null);

        return ScimChannelSubmission.FromPatch(type, patch, patch.Resource);
    }
}
