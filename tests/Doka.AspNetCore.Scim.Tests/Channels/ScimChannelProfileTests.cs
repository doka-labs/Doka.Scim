using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Channels;

/// <summary>
///     One host serves a channel that opts into the Entra profile next to the tenant's channel without a profile;
///     the deviations of the profile apply only to the callers of its channel.
/// </summary>
public sealed class ScimChannelProfileTests
{
    private const string EntraChannel = "entra-client";

    // WHY: The channel binds the Entra connection to the caller's actor, which the test host names "client".
    private const string Connection = "client";
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const string GroupSchema = "urn:ietf:params:scim:schemas:core:2.0:Group";
    private const string PatchSchema = "urn:ietf:params:scim:api:messages:2.0:PatchOp";
    private const string SubmittedEmail = "BJensen@Mail.EXAMPLE.com";

    private const string ActivePatch = $$"""
        {"schemas":["{{PatchSchema}}"],"Operations":[{"op":"replace","path":"active","value":"False"}]}
        """;

    [Fact]
    public async Task PatchUser_ActiveAsStringThroughTheEntraChannel_StoresTheBoolean()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (host, policy) = await StartAsync(cancellationToken);
        await using var owned = host;
        var id = await IdAsync(host.CreateUserAsync("entra", cancellationToken));
        policy.ChannelOf = _ => EntraChannel;

        // Act
        var user = await host.ReadAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            HttpStatusCode.OK,
            cancellationToken,
            ActivePatch);

        // Assert
        Assert.False(
            user
                .GetProperty("active")
                .GetBoolean());
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    public async Task WriteUser_ActiveAsStringThroughTheEntraChannel_Returns400InvalidValueWithoutEffect(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (host, policy) = await StartAsync(cancellationToken);
        await using var owned = host;
        var id = await IdAsync(host.CreateUserAsync("entra", cancellationToken));
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);
        policy.ChannelOf = _ => EntraChannel;
        var path = method == "POST"
            ? "/Users"
            : "/Users/" + id;

        // Act
        var (status, error) = await host.AnswerAsync(
            new HttpMethod(method),
            path,
            cancellationToken,
            $$"""{"schemas":["{{UserSchema}}"],"userName":"changed","active":"False"}""");

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(
            "invalidValue",
            error
                .GetProperty("scimType")
                .GetString());

        Assert.Equal(1, await host.CountAsync<ScimUser>(cancellationToken));
        Assert.Equal(journal, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    [Fact]
    public async Task PatchUser_ActiveAsStringThroughTheChannelWithoutProfile_Returns400InvalidValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (host, _) = await StartAsync(cancellationToken);
        await using var owned = host;
        var id = await IdAsync(host.CreateUserAsync("plain", cancellationToken));

        // Act
        var (status, error) = await host.AnswerAsync(HttpMethod.Patch, "/Users/" + id, cancellationToken, ActivePatch);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(
            "invalidValue",
            error
                .GetProperty("scimType")
                .GetString());
    }

    [Theory]
    [InlineData(EntraChannel, SubmittedEmail)]
    [InlineData(null, "BJensen@mail.example.com")]
    public async Task PostUser_EmailThroughEitherChannel_CanonicalizesTheDomainOnlyWithoutTheProfile(
        string? channel,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (host, policy) = await StartAsync(cancellationToken);
        await using var owned = host;
        policy.ChannelOf = Mapping(channel);

        // Act
        var user = await host.ReadAsync(
            HttpMethod.Post,
            "/Users",
            HttpStatusCode.Created,
            cancellationToken,
            $$"""{"schemas":["{{UserSchema}}"],"userName":"mail","emails":[{"value":"{{SubmittedEmail}}"}]}""");

        // Assert
        Assert.Equal(
            expected,
            user
                .GetProperty("emails")[0]
                .GetProperty("value")
                .GetString());
    }

    [Theory]
    [InlineData(EntraChannel, 1)]
    [InlineData(null, 0)]
    public async Task PatchGroup_RemoveMembersWithAValueListThroughEitherChannel_RemovesOnlyTheListedWithTheProfile(
        string? channel,
        int remaining
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (host, policy) = await StartAsync(cancellationToken);
        await using var owned = host;
        var alice = await IdAsync(host.CreateUserAsync("alice", cancellationToken));
        var bob = await IdAsync(host.CreateUserAsync("bob", cancellationToken));
        var group = await IdAsync(
            host.ReadAsync(
                HttpMethod.Post,
                "/Groups",
                HttpStatusCode.Created,
                cancellationToken,
                $$"""
                {"schemas":["{{GroupSchema}}"],"displayName":"team",
                 "members":[{"value":"{{alice}}"},{"value":"{{bob}}"}]}
                """));

        policy.ChannelOf = Mapping(channel);

        // Act
        var (status, _) = await host.AnswerAsync(
            HttpMethod.Patch,
            "/Groups/" + group,
            cancellationToken,
            $$"""
            {"schemas":["{{PatchSchema}}"],
             "Operations":[{"op":"remove","path":"members","value":[{"value":"{{alice}}"}]}]}
            """);

        // Assert
        var stored = await host.ReadAsync(HttpMethod.Get, "/Groups/" + group, HttpStatusCode.OK, cancellationToken);
        Assert.True(status is HttpStatusCode.OK or HttpStatusCode.NoContent, status.ToString());
        Assert.Equal(
            remaining,
            stored.TryGetProperty("members", out var members)
                ? members.GetArrayLength()
                : 0);
    }

    private static async Task<(ScimProviderTestHost Host, ScimProviderTestPolicy Policy)> StartAsync(
        CancellationToken cancellationToken
    )
    {
        var policy = new ScimProviderTestPolicy
        {
            ExtraChannels = catalog =>
            [
                new ScimChannel(
                    EntraChannel,
                    ScimChannelKind.Scim,
                    ScimTestChannels.All,
                    [],
                    catalog
                        .ResourceTypes
                        .Select(ScimTestChannels.Full)
                        .ToList())
                {
                    TenantId = ScimProviderTestPolicy.TenantId,
                    CompatibilityProfile = ScimCompatibilityProfile.Entra,
                },
            ],
            ConfigureServices = services => services.AddSingleton<IScimEntraProfileAuthority, Administration>(),
        };

        var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        await host.ActivateEntraAsync(Connection, cancellationToken);

        return (host, policy);
    }

    private static Func<ClaimsPrincipal, string?>? Mapping(
        string? channel
    ) => channel is null
        ? null
        : _ => channel;

    private static async Task<string> IdAsync(
        Task<JsonElement> created
    ) => (await created)
        .GetProperty("id")
        .GetString()
        ?? string.Empty;

    private sealed class Administration : IScimEntraProfileAuthority
    {
        public bool CanManage(
            ScimProvisioningScope administrator,
            string connectionId
        ) => administrator.ActorId == "administrator";

        public bool CanInspect(
            ScimProvisioningScope administrator,
            ScimEntraConflict rule,
            string resourceId
        ) => administrator.ActorId == "administrator";

        public string DescribeWriteConflict(
            ScimEntraConflict rule
        ) => "Compatibility conflict.";
    }
}
