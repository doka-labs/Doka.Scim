using System.Globalization;
using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string AgreedMemberUser =
        """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"ada","Nick":"agreed"}""";

    private const string AgreedMemberBulk = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
        {"method":"POST","bulkId":"one","path":"/Users",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"mapped","Nick":"agreed"}},
        {"method":"POST","bulkId":"two","path":"/Users",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"independent"}}]}
        """;

    [Fact]
    public async Task GetAsyncResult_AgreedMember_CompletesWithTheTargetAttribute()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartQualifyingMembersAsync(cancellationToken);
        using var pending = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(AgreedMemberUser) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, pending.StatusCode);
        _authority.CanRun = true;

        // Act
        var completion = await CompletionAsync(pending, cancellationToken);

        // Assert
        Assert.Equal(
            "201",
            completion
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "agreed",
            completion
                .GetProperty("response")
                .GetProperty("displayName")
                .GetString());

        Assert.Contains("m1 User 1", _authority.MemberUses);
    }

    [Fact]
    public async Task GetAsyncResult_AgreedMemberWhoseAgreementChangedBeforeTheRun_CompletesWith403()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartQualifyingMembersAsync(cancellationToken);
        _authority.CanRun = false;
        using var pending = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(AgreedMemberUser) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, pending.StatusCode);
        _authority.MemberVersion = "m2";
        _authority.CanRun = true;

        // Act
        var completion = await CompletionAsync(pending, cancellationToken);

        // Assert
        Assert.Equal(
            "403",
            completion
                .GetProperty("status")
                .GetString());
    }

    [Theory]
    [InlineData(0, "403")]
    [InlineData(1, "201")]
    public async Task GetBulkChild_AgreedMemberWhoseAgreementChangedBeforeTheRun_FailsOnlyTheMappedPart(
        int index,
        string status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartQualifyingMembersAsync(cancellationToken);
        _authority.CanRun = false;
        using var queued = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(AgreedMemberBulk) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, queued.StatusCode);
        _authority.MemberVersion = "m2";
        _authority.CanRun = true;

        // Act
        var token = await ResultAsync(
            "AsyncResults/"
            + queued
                .Headers
                .GetValues("Set-Txn")
                .Single()
            + "/"
            + index.ToString(CultureInfo.InvariantCulture),
            cancellationToken);

        // Assert
        var entry = await ScimSetCodec.VerifyAsync(token, Authority.Issuer, Authority.Audience, _authority.Key);
        Assert.Equal(
            status,
            entry
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("status")
                .GetString());
    }

    [Fact]
    public async Task PostUser_AsyncUnknownMemberOnARejectingConnection_IsRefusedBeforeAcceptance()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.RejectUnknownMembers = true;

        // Act
        using var refused = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(AgreedMemberUser) { Async = true },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal(
            "invalidSyntax",
            (await ReadAsync(refused, cancellationToken))
            .GetProperty("scimType")
            .GetString());
    }

    private async Task RestartQualifyingMembersAsync(
        CancellationToken cancellationToken
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        _authority.QualifyMembers = true;
        await StartAsync(cancellationToken);
    }

    [Fact]
    public async Task GetAsyncResult_AgreedMemberWhoseReceivingSubAttributeChangedBeforeTheRun_CompletesWith403()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.MemberReceiver = "value";
        await RestartQualifyingMembersAsync(cancellationToken);
        _authority.CanRun = false;
        using var pending = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(AgreedMemberUser) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, pending.StatusCode);
        _authority.MemberReceiver = "display";
        _authority.CanRun = true;

        // Act
        var completion = await CompletionAsync(pending, cancellationToken);

        // Assert
        Assert.Equal(
            "403",
            completion
                .GetProperty("status")
                .GetString());
    }

    [Fact]
    public async Task GetAsyncResult_PatchOfAnElementMemberTheUserLacks_CompletesWithTheElement()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.MemberReceiver = "value";
        await RestartQualifyingMembersAsync(cancellationToken);
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"ada"}""",
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        var path = "Users/"
            + (await ReadAsync(created, cancellationToken))
            .GetProperty("id")
            .GetString();

        using var pending = await SendAsync(
            HttpMethod.Patch,
            path,
            new AsyncSend(
                """
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
                 "Operations":[{"op":"replace","path":"Nick","value":"ada@nick.example"}]}
                """) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, pending.StatusCode);
        _authority.CanRun = true;

        // Act
        var completion = await CompletionAsync(pending, cancellationToken);

        // Assert
        Assert.Equal(
            "200",
            completion
                .GetProperty("status")
                .GetString());

        var email = Assert.Single(
            completion
                .GetProperty("response")
                .GetProperty("emails")
                .EnumerateArray());

        Assert.Equal(
            ("nick", "ada@nick.example"),
            (email
                .GetProperty("type")
                .GetString(), email
                .GetProperty("value")
                .GetString()));
    }

    [Fact]
    public async Task GetAsyncResult_MirroringClient_CompletesWithItsMemberInsteadOfTheTarget()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.MirrorMembers = true;
        await RestartQualifyingMembersAsync(cancellationToken);
        using var pending = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(AgreedMemberUser) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, pending.StatusCode);
        _authority.CanRun = true;

        // Act
        var completion = await CompletionAsync(pending, cancellationToken);

        // Assert
        var response = completion.GetProperty("response");
        Assert.Equal(
            ("agreed", false),
            (response
                .GetProperty("Nick")
                .GetString(), response.TryGetProperty("displayName", out _)));
    }

    [Fact]
    public async Task GetAsyncResult_MirroringClientThroughAFilteredPath_CompletesWithTheMemberInTheSelectedElement()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.MirrorMembers = true;
        _authority.MemberInEmails = true;
        _authority.MemberReceiver = "value";
        await RestartQualifyingMembersAsync(cancellationToken);
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"ada",
             "emails":[{"value":"ada@work.example","type":"work"}]}
            """,
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        var path = "Users/"
            + (await ReadAsync(created, cancellationToken))
            .GetProperty("id")
            .GetString();

        using var pending = await SendAsync(
            HttpMethod.Patch,
            path,
            new AsyncSend(
                """
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
                 {"op":"replace","path":"emails[type eq \"work\"].Nick","value":"ada@nick.example"}]}
                """) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, pending.StatusCode);
        _authority.CanRun = true;

        // Act
        var completion = await CompletionAsync(pending, cancellationToken);

        // Assert
        var email = Assert.Single(
            completion
                .GetProperty("response")
                .GetProperty("emails")
                .EnumerateArray());

        Assert.Equal(
            ("work", "ada@nick.example"),
            (email
                .GetProperty("type")
                .GetString(), email
                .GetProperty("Nick")
                .GetString()));
    }

    private void AddMemberAgreement(
        IServiceCollection services
    )
    {
        services.AddSingleton<IScimClientAgreementAuthority>(_authority);

        // WHY: Scoped, so that a version changed between acceptance and execution reaches the queued run.
        services.AddScoped(_ => new ScimMemberAgreement(
            "tenant",
            "source",
            "original",
            ScimIdentityResourceTypes.User,
            _authority.MemberVersion,
            new Dictionary<string, ScimMemberTarget>
            {
                [_authority.MemberInEmails
                    ? "emails.Nick"
                    : "Nick"] = _authority.MemberReceiver is { } receiver
                    ? ScimMemberTarget.Element("emails", new Dictionary<string, string> { ["type"] = "nick" }, receiver)
                    : ScimMemberTarget.AttributePath("displayName"),
            }) { MirrorInResponses = _authority.MirrorMembers });
    }
}
