using System.Net.Http.Headers;
using Microsoft.IdentityModel.Tokens;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed partial class ReferenceHostTests
{
    public static TheoryData<string, string, bool> CapabilityReaders => new()
    {
        { "migrated", "writer", true },
        { "migrated", "reader", false },
        { "current", "writer", true },
        { "current", "reader", false },
    };

    public static TheoryData<string, string> UnsupportedAliasMethods
    {
        get
        {
            var data = new TheoryData<string, string>();
            foreach (var store in new[] { "migrated", "current" })
            {
                foreach (var method in new[]
                    {
                        "GET",
                        "POST",
                        "PUT",
                        "PATCH",
                        "DELETE",
                    })
                {
                    data.Add(store, method);
                }
            }

            return data;
        }
    }

    public static TheoryData<string, string> RefusedWrites
    {
        get
        {
            var data = new TheoryData<string, string>();
            foreach (var store in new[] { "migrated", "current" })
            {
                foreach (var write in new[]
                    {
                        "alias-post",
                        "alias-put",
                        "alias-patch",
                        "alias-delete",
                        "anonymous",
                        "basic",
                        "untrusted",
                        "invalid-credential",
                    })
                {
                    data.Add(store, write);
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(CapabilityReaders))]
    public async Task GetServiceProviderConfig_ConfiguredClient_AdvertisesPasswordChangeOnlyWithPasswordWriteAccess(
        string store,
        string subject,
        bool supported
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Get,
            "ServiceProviderConfig",
            subject,
            TestCancellationToken);

        // Assert
        using var document = await ReferenceHost.ParseAsync(response, TestCancellationToken);
        Assert.Equal(
            supported,
            document
                .RootElement
                .GetProperty("changePassword")
                .GetProperty("supported")
                .GetBoolean());
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task GetServiceProviderConfig_ClientThatCannotReadIt_Returns404WithoutLocationOrETag(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Get,
            "ServiceProviderConfig",
            "foreign",
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null(response.Content.Headers.ContentLocation);
        Assert.Null(response.Headers.ETag);
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task GetServiceProviderConfig_Anonymous_Returns200(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);

        // Act
        using var response = await host.Client.GetAsync(
            new Uri("ServiceProviderConfig", UriKind.Relative),
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task GetMe_Anonymous_Returns401(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);

        // Act
        using var response = await host.Client.GetAsync(new Uri("Me", UriKind.Relative), TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task OptionsMe_Writer_Returns204AllowingOnlyOptions(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);

        // Act
        using var response = await host.SendAsync(HttpMethod.Options, "Me", "writer", TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("OPTIONS", Assert.Single(response.Content.Headers.Allow));
    }

    [Theory]
    [MemberData(nameof(UnsupportedAliasMethods))]
    public async Task SendMe_UnsupportedMethod_Returns501ScimErrorWithoutScimTypeOrLocation(
        string store,
        string method
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);

        // Act
        using var response = await host.SendAsync(new HttpMethod(method), "Me", "writer", TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotImplemented, response.StatusCode);
        Assert.Null(response.Headers.Location);
        using var error = await ReferenceHost.ParseAsync(response, TestCancellationToken);
        Assert.Equal(
            "501",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:Error",
            error
                .RootElement
                .GetProperty("schemas")[0]
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task HeadMe_Writer_Returns501WithoutBodyOrLocation(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);

        // Act
        using var response = await host.SendAsync(HttpMethod.Head, "Me", "writer", TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotImplemented, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(TestCancellationToken));
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task PostUsers_Anonymous_Returns401WithoutLocation(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);

        // Act
        using var response = await SendRefusedWriteAsync(host, "anonymous");

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Theory]
    [InlineData("migrated", "basic")]
    [InlineData("migrated", "untrusted")]
    [InlineData("current", "basic")]
    [InlineData("current", "untrusted")]
    public async Task PostUsers_BasicCredentialsOrUntrustedSigner_Returns401WithABearerChallenge(
        string store,
        string write
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);

        // Act
        using var response = await SendRefusedWriteAsync(host, write);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(
            "Bearer",
            Assert.Single(response.Headers.WwwAuthenticate)
                .Scheme);

        Assert.Null(response.Headers.Location);
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task PutUser_UntrustedSignerWithAnUnknownIdAndAFullBody_Returns401WithABearerChallenge(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        using var otherSigner = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Put,
            "Users/notexistingUser",
            "writer",
            new ReferenceHost.SignedRequest
            {
                Json = """
                    {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"id":"notexistingUser",
                     "userName":"bjensen","active":true}
                    """,
                SigningKey = new ECDsaSecurityKey(otherSigner) { KeyId = host.Key.KeyId },
            },
            TestCancellationToken);

        var body = await response.Content.ReadAsStringAsync(TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(
            "Bearer",
            Assert.Single(response.Headers.WwwAuthenticate)
                .Scheme);

        Assert.DoesNotContain("notexistingUser", body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task PostUsers_PasswordAsAnObject_Returns400InvalidValueWithoutTheValue(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);

        // Act
        using var response = await SendRefusedWriteAsync(host, "invalid-credential");

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(response.Headers.Location);
        var diagnostic = await response.Content.ReadAsStringAsync(TestCancellationToken);
        Assert.DoesNotContain(ReferenceLogProbe.Marker, diagnostic, StringComparison.Ordinal);
        using var invalid = JsonDocument.Parse(diagnostic);
        Assert.Equal(
            "invalidValue",
            invalid
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }

    [Theory]
    [MemberData(nameof(RefusedWrites))]
    public async Task RefusedWrite_AnyKind_LeavesNoUserAndNoJournalEntry(
        string store,
        string write
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var before = await host.CountTracesAsync();

        // Act
        using var response = await SendRefusedWriteAsync(host, write);

        // Assert
        Assert.Equal(before, await host.CountTracesAsync());
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task GetUserSchema_Reader_DescribesOnlyItsReadableAttributes(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Get,
            "Schemas/" + ScimIdentitySchemas.User.Id,
            "reader",
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var schema = await ReferenceHost.ParseAsync(response, TestCancellationToken);
        var descriptors = schema
            .RootElement
            .GetProperty("attributes")
            .EnumerateArray()
            .Select(field => field
                .GetProperty("name")
                .GetString())
            .ToArray();

        Assert.Contains("userName", descriptors);
        Assert.DoesNotContain("displayName", descriptors);
        Assert.DoesNotContain("password", descriptors);
    }

    /// <summary>
    /// Sends one write the host must refuse: a write to the Me alias, a create without or with basic credentials, a
    /// create signed by an untrusted key, or a create whose password is an object.
    /// </summary>
    private static async Task<HttpResponseMessage> SendRefusedWriteAsync(
        ReferenceHost host,
        string write
    )
    {
        switch (write)
        {
            case "alias-post":
            case "alias-put":
            case "alias-patch":
            case "alias-delete":
                return await host.SendAsync(
                    new HttpMethod(
                        write["alias-".Length..]
                            .ToUpperInvariant()),
                    "Me",
                    "writer",
                    TestCancellationToken);
            case "anonymous":
                using (var registration = new StringContent(
                    """{"schemas":"""
                    + """["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"unapproved-registration"}""",
                    Encoding.UTF8,
                    "application/scim+json"))
                {
                    return await host.Client.PostAsync(
                        new Uri("Users", UriKind.Relative),
                        registration,
                        TestCancellationToken);
                }
            case "basic":
                using (var request = new HttpRequestMessage(HttpMethod.Post, new Uri("Users", UriKind.Relative)))
                {
                    request.Content = new StringContent(
                        """{"schemas":"""
                        + """["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"basic-registration"}""",
                        Encoding.UTF8,
                        "application/scim+json");

                    request.Headers.Authorization = new AuthenticationHeaderValue(
                        "Basic",
                        Convert.ToBase64String(Encoding.UTF8.GetBytes("writer:" + ReferenceLogProbe.Marker)));

                    return await host.Client.SendAsync(request, TestCancellationToken);
                }
            case "untrusted":
                using (var otherSigner = ECDsa.Create(ECCurve.NamedCurves.nistP256))
                {
                    return await host.SendAsync(
                        HttpMethod.Post,
                        "Users",
                        "writer",
                        new ReferenceHost.SignedRequest
                        {
                            Json = """
                                {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"untrusted-writer"}
                                """,
                            SigningKey = new ECDsaSecurityKey(otherSigner) { KeyId = host.Key.KeyId },
                        },
                        TestCancellationToken);
                }
            case "invalid-credential":
                return await host.SendAsync(
                    HttpMethod.Post,
                    "Users",
                    "writer",
                    JsonSerializer.Serialize(
                        new
                        {
                            schemas = new[] { ScimIdentitySchemas.User.Id },
                            userName = "invalid-assignment",
                            password = new { value = ReferenceLogProbe.Marker },
                        }),
                    TestCancellationToken);
            default:
                throw new ArgumentOutOfRangeException(nameof(write));
        }
    }
}
