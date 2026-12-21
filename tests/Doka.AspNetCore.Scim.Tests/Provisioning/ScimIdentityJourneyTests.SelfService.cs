namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string AliceUser = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice"}
        """;

    private const string DeactivatePatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace","path":"active",
        "value":false}]}
        """;

    private const string RenameDisplayPatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace","path":"displayName",
        "value":"Alice Updated"}]}
        """;

    [Theory]
    [InlineData("PATCH")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task WriteMe_SubjectUnboundDuringResolution_Returns404WithoutLocation(
        string verb
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await BindSubjectThatUnbindsAsync(cancellationToken);

        // Act
        using var response = await SendAsync(
            new HttpMethod(verb),
            "Me",
            "source-a",
            SubjectWriteBody(verb),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.Null(response.Content.Headers.ContentLocation);
    }

    // WHY: Rollback contract: a write whose subject binding vanished during resolution must not touch the user that
    // was bound before, so its name and version stay unchanged.
    [Theory]
    [InlineData("PATCH")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task WriteMe_SubjectUnboundDuringResolution_KeepsTheOriginalUser(
        string verb
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, version) = await BindSubjectThatUnbindsAsync(cancellationToken);

        // Act
        using var response = await SendAsync(
            new HttpMethod(verb),
            "Me",
            "source-a",
            SubjectWriteBody(verb),
            cancellationToken);

        // Assert
        using var current = await SendAsync(HttpMethod.Get, "Users/" + id, "source-a", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, current.StatusCode);
        using var retained = await ReadAsync(current, cancellationToken);
        Assert.Equal(
            "alice",
            retained
                .RootElement
                .GetProperty("userName")
                .GetString());

        Assert.Equal(
            version,
            retained
                .RootElement
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());
    }

    private static string? SubjectWriteBody(
        string verb
    ) => verb switch
    {
        "PUT" => AliceUser.Replace("alice", "renamed", StringComparison.Ordinal),
        "PATCH" => """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
            + """{"op":"replace","path":"userName","value":"renamed"}]}""",
        _ => null,
    };

    private async Task<(string? Id, string? Version)> BindSubjectThatUnbindsAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(HttpMethod.Post, "Users", "source-a", AliceUser, cancellationToken);
        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var original = await ReadAsync(created, cancellationToken);
        var id = original
            .RootElement
            .GetProperty("id")
            .GetString();

        var binding = App.Services.GetRequiredService<SubjectBinding>();
        binding.Id = id;
        binding.AfterResolve = () => binding.Id = null;

        return (id, original
            .RootElement
            .GetProperty("meta")
            .GetProperty("version")
            .GetString());
    }
}
