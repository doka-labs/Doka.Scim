using Doka.Scim.Protocol.Async;
using Doka.Scim.ReferenceHost;
using Microsoft.Extensions.Configuration;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

/// <summary>
///     Scim:SecurityEvents switches on asynchronous requests and SET feeds; without it the host answers synchronously
///     and advertises neither.
/// </summary>
public sealed partial class ReferenceHostTests
{
    private const string UserJson = """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"later"}""";

    [Fact]
    public async Task ServiceProviderConfig_WithoutSecurityEvents_OmitsSecurityEvents()
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, "migrated");

        // Act
        var (anonymous, writer) = await ReadConfigurationsAsync(host);

        // Assert
        Assert.False(anonymous.TryGetProperty("securityEvents", out _));
        Assert.False(writer.TryGetProperty("securityEvents", out _));
    }

    [Fact]
    public async Task Post_PreferAsyncWithoutSecurityEvents_CreatesSynchronously()
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, "migrated");

        // Act
        using var response = await PostLaterAsync(host);

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task ServiceProviderConfig_AsyncRequestConfigured_PublishesRequestMode()
    {
        // Arrange
        using var material = new EventMaterial();
        await using var host = await ReferenceHost.StartAsync(this, "migrated", material.Async());

        // Act
        var (anonymous, writer) = await ReadConfigurationsAsync(host);

        // Assert
        Assert.Equal(("request", "request"), (AsyncRequest(anonymous), AsyncRequest(writer)));
    }

    [Fact]
    public async Task Post_PreferAsyncConfigured_CompletesAtLocationWithTheCreatedUser()
    {
        // Arrange
        var cancellationToken = TestCancellationToken;
        using var material = new EventMaterial();
        await using var host = await ReferenceHost.StartAsync(this, "migrated", material.Async());

        // Act
        using var accepted = await PostLaterAsync(host);
        var completion = await CompletionAsync(host, accepted, "writer");
        var claims = await ScimSetCodec.VerifyAsync(completion, ServiceBase, "writer", material.VerificationKey);
        var id = claims
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse)
            .GetProperty("response")
            .GetProperty("id")
            .GetString();

        using var stored = await host.SendAsync(HttpMethod.Get, "Users/" + id, "writer", cancellationToken);
        using var document = await ReferenceHost.ParseAsync(stored, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        Assert.Equal(
            ServiceBase + "/AsyncResults/" + Assert.Single(accepted.Headers.GetValues("Set-Txn")),
            accepted.Headers.Location?.AbsoluteUri);

        Assert.Equal(HttpStatusCode.OK, stored.StatusCode);
        Assert.Equal(
            "later",
            document
                .RootElement
                .GetProperty("userName")
                .GetString());
    }

    [Fact]
    public async Task GetAsyncResult_ClientOfAnotherTenant_Returns404()
    {
        // Arrange
        var cancellationToken = TestCancellationToken;
        using var material = new EventMaterial();
        await using var host = await ReferenceHost.StartAsync(this, "migrated", material.Async());
        using var accepted = await PostLaterAsync(host);
        await CompletionAsync(host, accepted, "writer");

        // Act
        using var foreign = await host.SendAsync(HttpMethod.Get, ResultTarget(accepted), "foreign", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
    }

    [Fact]
    public async Task GetAsyncResult_WithoutToken_Returns401()
    {
        // Arrange
        var cancellationToken = TestCancellationToken;
        using var material = new EventMaterial();
        await using var host = await ReferenceHost.StartAsync(this, "migrated", material.Async());
        using var accepted = await PostLaterAsync(host);
        await CompletionAsync(host, accepted, "writer");

        // Act
        using var anonymous = await host.Client.GetAsync(
            new Uri(ResultTarget(accepted), UriKind.Relative),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [Fact]
    public void Build_SecurityEventsWithoutKeyDirectory_IsRejected()
    {
        // Arrange
        using var material = new EventMaterial();
        var settings = BaseSettings(Issuer);
        ConfigureClient(settings, 0, "writer", "tenant-a", true);
        foreach (var (key, value) in material.Async())
        {
            settings[key] = value;
        }

        settings.Remove("Scim:DataProtection:KeyDirectory");
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(settings);

        // Act
        var error = Record.Exception(() => ReferenceHostApplication.Build(builder));

        // Assert
        var rejection = Assert.IsType<InvalidOperationException>(error);
        Assert.Contains("Scim:DataProtection:KeyDirectory", rejection.Message, StringComparison.Ordinal);
    }

    private static async Task<(JsonElement Anonymous, JsonElement Writer)> ReadConfigurationsAsync(
        ReferenceHost host
    )
    {
        var cancellationToken = TestCancellationToken;
        using var anonymous = await host.Client.GetAsync(
            new Uri("ServiceProviderConfig", UriKind.Relative),
            cancellationToken);

        using var writer = await host.SendAsync(HttpMethod.Get, "ServiceProviderConfig", "writer", cancellationToken);
        anonymous.EnsureSuccessStatusCode();
        writer.EnsureSuccessStatusCode();
        using var anonymousDocument = await ReferenceHost.ParseAsync(anonymous, cancellationToken);
        using var writerDocument = await ReferenceHost.ParseAsync(writer, cancellationToken);

        return (anonymousDocument.RootElement.Clone(), writerDocument.RootElement.Clone());
    }

    private static string? AsyncRequest(
        JsonElement configuration
    ) => configuration
        .GetProperty("securityEvents")
        .GetProperty("asyncRequest")
        .GetString();

    private static Task<HttpResponseMessage> PostLaterAsync(
        ReferenceHost host
    ) => host.SendAsync(
        HttpMethod.Post,
        "Users",
        "writer",
        new ReferenceHost.SignedRequest
        {
            Json = UserJson,
            Prefer = "respond-async",
        },
        TestCancellationToken);

    /// <summary>Returns the result path below the mounted base that the Location of an accepted request names.</summary>
    private static string ResultTarget(
        HttpResponseMessage accepted
    ) => (accepted.Headers.Location ?? throw new InvalidOperationException("The accepted request has no Location."))
        .AbsoluteUri[(ServiceBase.Length + 1)..];

    /// <summary>Reads the completion SET at the Location of an accepted request once the worker finished it.</summary>
    private static async Task<string> CompletionAsync(
        ReferenceHost host,
        HttpResponseMessage accepted,
        string subject
    )
    {
        var cancellationToken = TestCancellationToken;
        while (true)
        {
            using var result = await host.SendAsync(HttpMethod.Get, ResultTarget(accepted), subject, cancellationToken);
            if (result.StatusCode != HttpStatusCode.Accepted)
            {
                Assert.Equal(
                    (HttpStatusCode.OK, "application/secevent+jwt"),
                    (result.StatusCode, result.Content.Headers.ContentType?.MediaType));

                return await result.Content.ReadAsStringAsync(cancellationToken);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken);
        }
    }
}
