using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

/// <summary>
///     A member agreement maps the undefined member <c>ExternalMail</c> that one client sends inside the elements of
/// <c>emails</c> to the element of <c>emails</c> whose type is <c>external</c>.
/// </summary>
public sealed partial class ScimMemberAgreementTests
{
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const string PatchSchema = "urn:ietf:params:scim:api:messages:2.0:PatchOp";

    [Fact]
    public async Task Post_ElementMember_CreatesTheTypedEmail()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var authority = new AgreementAuthority();
        await using var host = await StartAsync(authority, new ScimProviderTestPolicy(), cancellationToken);

        // Act
        var created = await host.CreateUserAsync(
            "ada",
            cancellationToken,
            ""","emails":[{"value":"ada@work.example","type":"work","ExternalMail":"ada@partner.example"}]""");

        // Assert
        Assert.Equal([("work", "ada@work.example"), ("external", "ada@partner.example")], Emails(created));

        Assert.DoesNotContain("ExternalMail", created.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(["mail-v1 User 1"], authority.Uses);
    }

    [Fact]
    public async Task Post_ElementMemberWithDifferentValues_IsRejected()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new AgreementAuthority(),
            new ScimProviderTestPolicy(),
            cancellationToken);

        // Act
        var (status, body) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Users",
            cancellationToken,
            $$"""
            {"schemas":["{{UserSchema}}"],"userName":"ada","emails":[
            {"value":"ada@work.example","type":"work","ExternalMail":"ada@partner.example"},
            {"value":"ada@home.example","type":"home","ExternalMail":"ada@other.example"}]}
            """);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("invalidValue", ScimType(body));
    }

    [Fact]
    public async Task Post_ElementMemberAgainstADifferentTarget_IsRejected()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new AgreementAuthority(),
            new ScimProviderTestPolicy(),
            cancellationToken);

        // Act
        var (status, body) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Users",
            cancellationToken,
            $$"""
            {"schemas":["{{UserSchema}}"],"userName":"ada","emails":[
            {"value":"ada@work.example","type":"work","ExternalMail":"ada@partner.example"},
            {"value":"ada@other.example","type":"external"}]}
            """);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("invalidValue", ScimType(body));
    }

    [Fact]
    public async Task Patch_ElementMemberOnAUserWithoutIt_AddsTheTypedEmail()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new AgreementAuthority(),
            new ScimProviderTestPolicy(),
            cancellationToken);

        var id = Id(
            await host.CreateUserAsync(
                "ada",
                cancellationToken,
                ""","emails":[{"value":"ada@work.example","type":"work"}]"""));

        // Act
        var patched = await host.ReadAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            HttpStatusCode.OK,
            cancellationToken,
            $$"""
            {"schemas":["{{PatchSchema}}"],"Operations":[
            {"op":"replace","path":"emails[type eq \"work\"].ExternalMail","value":"ada@partner.example"}]}
            """);

        // Assert
        Assert.Equal([("work", "ada@work.example"), ("external", "ada@partner.example")], Emails(patched));
    }

    [Fact]
    public async Task Patch_ElementMember_ReplacesOnlyTheTypedEmail()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new AgreementAuthority(),
            new ScimProviderTestPolicy(),
            cancellationToken);

        var id = await CreateWithExternalAsync(host, cancellationToken);

        // Act
        var patched = await host.ReadAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            HttpStatusCode.OK,
            cancellationToken,
            $$"""
            {"schemas":["{{PatchSchema}}"],"Operations":[
            {"op":"replace","path":"emails.ExternalMail","value":"ada@other.example"}]}
            """);

        // Assert
        Assert.Equal([("work", "ada@work.example"), ("external", "ada@other.example")], Emails(patched));
    }

    [Fact]
    public async Task Patch_RemoveElementMember_RemovesOnlyTheTypedEmail()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new AgreementAuthority(),
            new ScimProviderTestPolicy(),
            cancellationToken);

        var id = await CreateWithExternalAsync(host, cancellationToken);

        // Act
        var patched = await host.ReadAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            HttpStatusCode.OK,
            cancellationToken,
            $$"""
            {"schemas":["{{PatchSchema}}"],"Operations":[{"op":"remove","path":"emails.ExternalMail"}]}
            """);

        // Assert
        Assert.Equal([("work", "ada@work.example")], Emails(patched));
    }

    [Fact]
    public async Task Patch_AddEmailsCarryingTheMember_AddsBothEmails()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new AgreementAuthority(),
            new ScimProviderTestPolicy(),
            cancellationToken);

        var id = Id(await host.CreateUserAsync("ada", cancellationToken));

        // Act
        var patched = await host.ReadAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            HttpStatusCode.OK,
            cancellationToken,
            $$"""
            {"schemas":["{{PatchSchema}}"],"Operations":[{"op":"add","path":"emails",
            "value":[{"value":"ada@work.example","type":"work","ExternalMail":"ada@partner.example"}]} ]}
            """);

        // Assert
        Assert.Equal([("work", "ada@work.example"), ("external", "ada@partner.example")], Emails(patched));
    }

    [Fact]
    public async Task Patch_PathlessReplaceCarryingTheMember_ReplacesBothEmails()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new AgreementAuthority(),
            new ScimProviderTestPolicy(),
            cancellationToken);

        var id = await CreateWithExternalAsync(host, cancellationToken);

        // Act
        var patched = await host.ReadAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            HttpStatusCode.OK,
            cancellationToken,
            $$"""
            {"schemas":["{{PatchSchema}}"],"Operations":[{"op":"replace",
            "value":{"emails":[{"value":"ada@new.example","type":"work","ExternalMail":"ada@next.example"}]} } ]}
            """);

        // Assert
        Assert.Equal([("work", "ada@new.example"), ("external", "ada@next.example")], Emails(patched));
    }

    [Fact]
    public async Task Bulk_ElementMember_CreatesTheTypedEmail()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new AgreementAuthority(),
            new ScimProviderTestPolicy(),
            cancellationToken);

        // Act
        var reply = await host.ReadAsync(
            HttpMethod.Post,
            "/Bulk",
            HttpStatusCode.OK,
            cancellationToken,
            $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
            {"method":"POST","path":"/Users","bulkId":"ada","data":{"schemas":["{{UserSchema}}"],"userName":"ada",
            "emails":[{"value":"ada@work.example","type":"work","ExternalMail":"ada@partner.example"}]} } ]}
            """);

        var location = Assert.IsType<string>(
            reply
                .GetProperty("Operations")[0]
                .GetProperty("location")
                .GetString(),
            exactMatch: false);

        var read = await host.ReadAsync(
            HttpMethod.Get,
            "/Users/" + location[(location.LastIndexOf('/') + 1)..],
            HttpStatusCode.OK,
            cancellationToken);

        // Assert
        Assert.Equal([("work", "ada@work.example"), ("external", "ada@partner.example")], Emails(read));
    }

    [Fact]
    public async Task Post_ElementMemberOnARejectingConnection_IsAccepted()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new AgreementAuthority(),
            new ScimProviderTestPolicy { RejectUnknownMembers = true },
            cancellationToken);

        // Act
        var created = await host.CreateUserAsync(
            "ada",
            cancellationToken,
            ""","emails":[{"value":"ada@work.example","type":"work","ExternalMail":"ada@partner.example"}]""");

        // Assert
        Assert.Equal([("work", "ada@work.example"), ("external", "ada@partner.example")], Emails(created));
    }

    [Fact]
    public async Task Post_WithoutAnIdentifiedClient_IgnoresTheMember()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new AgreementAuthority { Client = null },
            new ScimProviderTestPolicy(),
            cancellationToken);

        // Act
        var created = await host.CreateUserAsync(
            "ada",
            cancellationToken,
            ""","emails":[{"value":"ada@work.example","type":"work","ExternalMail":"ada@partner.example"}]""");

        // Assert
        Assert.Equal([("work", "ada@work.example")], Emails(created));
    }

    private static async Task<string> CreateWithExternalAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    ) => Id(
        await host.CreateUserAsync(
            "ada",
            cancellationToken,
            """
            ,"emails":[{"value":"ada@work.example","type":"work"},{"value":"ada@partner.example","type":"external"}]
            """));

    private static Task<ScimProviderTestHost> StartAsync(
        AgreementAuthority authority,
        ScimProviderTestPolicy policy,
        CancellationToken cancellationToken,
        params ScimMemberAgreement[] agreements
    )
    {
        var effective = new ScimProviderTestPolicy
        {
            MountedTypes = policy.MountedTypes,
            Log = policy.Log,
            RejectUnknownMembers = policy.RejectUnknownMembers,
            ChannelGrant = policy.ChannelGrant,
            ConfigureServices = services =>
            {
                services.AddSingleton<IScimClientAgreementAuthority>(authority);
                var registered = agreements.Length == 0
                    ? [MailAgreement()]
                    : agreements;

                foreach (var agreement in registered)
                {
                    services.AddSingleton(agreement);
                }
            },
        };

        effective.ProvisionedTypes.UnionWith(policy.ProvisionedTypes);

        return ScimProviderTestHost.StartAsync(effective, cancellationToken);
    }

    private static ScimMemberAgreement MailAgreement(
        string client = "client"
    ) => new(
        ScimProviderTestPolicy.TenantId,
        ScimProviderTestPolicy.SourceId,
        client,
        ScimIdentityResourceTypes.User,
        "mail-v1",
        new Dictionary<string, ScimMemberTarget>
        {
            ["emails.ExternalMail"] = ScimMemberTarget.Element(
                "emails",
                new Dictionary<string, string> { ["type"] = "external" }),
        });

    private static (string? Type, string? Value)[] Emails(
        JsonElement resource
    ) => resource.TryGetProperty("emails", out var emails)
        ? emails
            .EnumerateArray()
            .Select(email => (email.TryGetProperty("type", out var type)
                ? type.GetString()
                : null, email
                .GetProperty("value")
                .GetString()))
            .ToArray()
        : [];

    private static string Id(
        JsonElement resource
    ) => resource
            .GetProperty("id")
            .GetString()
        ?? throw new InvalidOperationException("The resource has no id.");

    private static string? ScimType(
        JsonElement error
    ) => error.TryGetProperty("scimType", out var type)
        ? type.GetString()
        : null;

    private sealed class AgreementAuthority : IScimClientAgreementAuthority
    {
        private readonly ConcurrentQueue<string> _uses = new();
        private int _identifications;

        internal string? Client { get; set; } = "client";

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        internal string[] Uses => _uses.ToArray();

        internal int Identifications => _identifications;

        public string? IdentifyClient(
            ClaimsPrincipal caller,
            string tenantId,
            string sourceId
        )
        {
            Interlocked.Increment(ref _identifications);

            return Client;
        }

        public void RecordUse(
            ScimDuplicateAgreement agreement,
            int removedMembers
        ) { }

        public void RecordUse(
            ScimMemberAgreement agreement,
            int mappedMembers
        ) => _uses.Enqueue(
            agreement.Version
            + " "
            + agreement.ResourceType.Name
            + " "
            + mappedMembers.ToString(CultureInfo.InvariantCulture));
    }
}
