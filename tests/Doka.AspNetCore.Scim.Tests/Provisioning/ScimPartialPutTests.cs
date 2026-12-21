using System.Net.Http.Headers;
using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

/// <summary>A SCIM PUT replaces the whole resource, so a PUT that names a range is refused (RFC 9110 14.5).</summary>
public sealed class ScimPartialPutTests
{
    private const string Replacement = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice","displayName":"Replaced"}
        """;

    [Fact]
    public async Task Put_WithContentRange_Returns400AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = await CreateAliceAsync(host, cancellationToken);

        // Act
        var status = await PutAsync(host, id, "bytes 0-9/100", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        var user = await host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);
        Assert.Equal(
            "Alice",
            user
                .GetProperty("displayName")
                .GetString());
    }

    [Fact]
    public async Task Put_WithoutContentRange_ReplacesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = await CreateAliceAsync(host, cancellationToken);

        // Act
        var status = await PutAsync(host, id, null, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        var user = await host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);
        Assert.Equal(
            "Replaced",
            user
                .GetProperty("displayName")
                .GetString());
    }

    private static async Task<string> CreateAliceAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    )
    {
        var user = await host.ReadAsync(
            HttpMethod.Post,
            "/Users",
            HttpStatusCode.Created,
            cancellationToken,
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice","displayName":"Alice"}
            """);

        return user
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The user has no id.");
    }

    private static async Task<HttpStatusCode> PutAsync(
        ScimProviderTestHost host,
        string id,
        string? range,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Put,
            new Uri(ScimProviderTestHost.BasePath + "/Users/" + id, UriKind.Relative));

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "client");
        request.Content = new StringContent(Replacement, Encoding.UTF8, "application/scim+json");
        if (range is not null)
        {
            request.Content.Headers.TryAddWithoutValidation("Content-Range", range);
        }

        using var response = await host.Client.SendAsync(request, cancellationToken);

        return response.StatusCode;
    }
}
