using System.Threading.Channels;
using Doka.AspNetCore.Scim.Hosting;
using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    private const string Person = """
        ,"externalId":"P-1","name":{"givenName":"Alice","middleName":"M","familyName":"Smith"}
        """;

    /// <summary>A format with a whole complex attribute, a list position and a converted field.</summary>
    private static ScimRestChannelOptions FormatChannel => new(
        "hr",
        new ScimRestResource(
            new ScimImportMap(
                ScimIdentityResourceTypes.User,
                [
                    new ScimImportField(["number"], new ScimFilterPath(null, "externalId", null)),
                    new ScimImportField(["login"], new ScimFilterPath(null, "userName", null)),
                    new ScimImportField(["person"], new ScimFilterPath(null, "name", null)),
                    new ScimImportField(["mails"], new ScimFilterPath(null, "emails", null)),
                    new ScimImportField(["aliases", "0"], new ScimFilterPath(null, "nickName", null)),
                    new ScimImportField(
                        ["role"],
                        new ScimFilterPath(null, "title", null),
                        value => JsonSerializer.SerializeToElement(
                            value
                                .GetString()
                                ?.ToUpperInvariant())),
                ]),
            ["number"],
            new ScimFilterPath(null, "externalId", null)),
        null);

    [Fact]
    public async Task Patch_WholeComplexField_SetsTheGivenMembersAndRemovesTheNullOnes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, channel: FormatChannel);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, Person);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/users/P-1",
            cancellationToken,
            """{"person":{"givenName":"Alicia","familyName":null}}""");

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        var name = (await host.ReadScimAsync("/Users/" + id, cancellationToken)).GetProperty("name");
        Assert.Equal(
            "Alicia",
            name
                .GetProperty("givenName")
                .GetString());

        Assert.Equal(
            "M",
            name
                .GetProperty("middleName")
                .GetString());

        Assert.False(name.TryGetProperty("familyName", out _));
    }

    [Fact]
    public async Task Put_WholeComplexField_ReplacesEveryMemberOfIt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, channel: FormatChannel);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, Person);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Put,
            "/users/P-1",
            cancellationToken,
            """{"login":"alice","person":{"givenName":"Alicia"}}""");

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        var name = (await host.ReadScimAsync("/Users/" + id, cancellationToken)).GetProperty("name");
        Assert.Equal(
            "Alicia",
            name
                .GetProperty("givenName")
                .GetString());

        Assert.False(name.TryGetProperty("middleName", out _));
        Assert.False(name.TryGetProperty("familyName", out _));
    }

    [Fact]
    public async Task Patch_ListPosition_SetsAndRendersTheFieldAtThatPosition()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, channel: FormatChannel);
        await host.CreateScimUserAsync("alice", cancellationToken, Person);

        // Act
        var answer = await host.SendAsync(HttpMethod.Patch, "/users/P-1", cancellationToken, """{"aliases":["Ali"]}""");

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal(
            "Ali",
            answer
                .Body
                .GetProperty("aliases")[0]
                .GetString());
    }

    [Fact]
    public async Task Patch_ListWithoutThePosition_RemovesTheField()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, channel: FormatChannel);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, Person + ""","nickName":"Ali" """);

        // Act
        var answer = await host.SendAsync(HttpMethod.Patch, "/users/P-1", cancellationToken, """{"aliases":[]}""");

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        var user = await host.ReadScimAsync("/Users/" + id, cancellationToken);
        Assert.False(user.TryGetProperty("nickName", out _));
    }

    [Fact]
    public async Task Get_ConvertedField_IsWrittenButNotRendered()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, channel: FormatChannel);
        await host.SendAsync(HttpMethod.Put, "/users/P-7", cancellationToken, """{"login":"grace","role":"lead"}""");

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users/P-7", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.False(answer.Body.TryGetProperty("role", out _));
        var page = await host.ReadScimAsync("/Users?filter=externalId%20eq%20%22P-7%22", cancellationToken);
        Assert.Equal(
            "LEAD",
            page
                .GetProperty("Resources")[0]
                .GetProperty("title")
                .GetString());
    }

    [Fact]
    public async Task Get_KeyOfOneUser_AuditsTheScopeOfTheChannel()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var audit = Channel.CreateUnbounded<ScimAccessObservation>();
        var policy = new ScimProviderTestPolicy
        {
            ConfigureServices = services => services.AddSingleton<IScimAccessAudit>(new Audit(audit.Writer)),
        };

        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);

        // Assert
        ScimAccessObservation rest;
        do
        {
            rest = await audit.Reader.ReadAsync(cancellationToken);
        } while (rest.HttpStatus != 200);

        Assert.Equal(ScimProviderTestPolicy.TenantId, rest.Tenant);
        Assert.Equal(ScimProviderTestPolicy.SourceId, rest.Source);
    }

    [Fact]
    public async Task Post_RetryAfterTheCreateGrantWasRevoked_Returns404InsteadOfTheStoredAnswer()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, Grace, null, "\"k-1\"");
        policy.DeniedOperations.Add(ScimProvisioningOperation.Create);

        // Act
        var retry = await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, Grace, null, "\"k-1\"");

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, retry.Status);
        Assert.False(retry.Body.TryGetProperty("login", out _));
    }

    private sealed class Audit : IScimAccessAudit
    {
        private readonly ChannelWriter<ScimAccessObservation> _writer;

        internal Audit(
            ChannelWriter<ScimAccessObservation> writer
        )
        {
            _writer = writer;
        }

        public Task RecordAsync(
            ScimAccessObservation observation,
            CancellationToken cancellationToken
        ) => _writer
            .WriteAsync(observation, cancellationToken)
            .AsTask();
    }
}
