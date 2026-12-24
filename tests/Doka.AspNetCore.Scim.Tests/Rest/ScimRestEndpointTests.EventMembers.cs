namespace Doka.AspNetCore.Scim.Tests.Rest;

/// <summary>
///     The full event of a member change names the type and reference the provider supplies, whether the change
///     arrives as a SCIM PATCH or through the REST channel.
/// </summary>
public sealed partial class ScimRestEndpointTests
{
    [Theory]
    [InlineData("add", "")]
    [InlineData("replace", "")]
    [InlineData("add", ",\"$ref\":null")]
    [InlineData("add", ",\"type\":\"User\"")]
    public async Task ScimPatch_MemberWithoutReference_PublishesTheSuppliedTypeAndReference(
        string operation,
        string sent
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var publisher = new RecordingPublisher();
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, Publishing(publisher));
        var alice = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var (team, _, _) = await CreateTeamAsync(host, cancellationToken);

        // Act
        var (status, _) = await host.Scim.AnswerAsync(
            HttpMethod.Patch,
            "/Groups/" + team,
            cancellationToken,
            $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
            "Operations":[{"op":"{{operation}}","path":"members","value":[{"value":"{{alice}}"{{sent}}}]}]}
            """);

        // Assert
        Assert.True(status is HttpStatusCode.OK or HttpStatusCode.NoContent, status.ToString());
        Assert.Equal([(operation, "members")], publisher.Operations());
        var (type, reference) = Assert.Single(publisher.Members());
        Assert.Equal("User", type);
        Assert.EndsWith("/Users/" + alice, reference, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("members.$ref")]
    public async Task Patch_MemberKeysBesideAnUnreadableNestedGroup_PublishesTheKeptMember(
        string? hidden
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var publisher = new RecordingPublisher { Hidden = hidden };
        var policy = Publishing(publisher);
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        var alice = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var (_, inner, _) = await CreateTeamAsync(host, cancellationToken);
        policy.CanReadField = (_, field) => !IsAtOrBelow(field, "members");

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/groups/G-1",
            cancellationToken,
            """{"members":["P-1"]}""");

        // Assert
        Assert.True(answer.Status == HttpStatusCode.OK, answer.Text);
        Assert.Equal([("replace", "members"), ("add", "members")], publisher.Operations());
        (string? Type, string? Reference)[] expected = hidden is null
            ? [("User", "Users/" + alice), ("Group", "Groups/" + inner)]
            : [("User", null), ("Group", null)];

        Assert.Equal(
            expected,
            publisher
                .Members()
                .Select(member => (member.Type, LastSegments(member.Reference))));
    }

    private static string? LastSegments(
        string? reference
    ) => reference is null
        ? null
        : string.Join(
            '/',
            reference
                .Split('/')[^2..]);
}
