using Microsoft.AspNetCore.Http;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    [Theory]
    [InlineData("path")]
    [InlineData("domain")]
    [InlineData("header")]
    public async Task GetUser_SameSelectedTenant_Returns200(
        string transport
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, _) = await CreateSelectedTenantUserAsync(transport, cancellationToken);
        using var own = TenantRequest(transport, HttpMethod.Get, "north", target);

        // Act
        using var read = await Client.SendAsync(own, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
    }

    [Theory]
    [InlineData("path")]
    [InlineData("domain")]
    [InlineData("header")]
    public async Task GetUser_OtherGrantedTenant_Returns404(
        string transport
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, _) = await CreateSelectedTenantUserAsync(transport, cancellationToken);
        using var other = TenantRequest(transport, HttpMethod.Get, "south", target);

        // Act
        using var hidden = await Client.SendAsync(other, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
    }

    [Theory]
    [InlineData("path")]
    [InlineData("domain")]
    [InlineData("header")]
    public async Task PostUser_TenantWithoutACallerGrant_Returns404(
        string transport
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var forbidden = OverwritingTenantRequest(transport);

        // Act
        using var denied = await Client.SendAsync(forbidden, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
    }

    [Theory]
    [InlineData("path")]
    [InlineData("domain")]
    [InlineData("header")]
    public async Task GetUser_ConflictingTenantSelections_Returns404(
        string transport
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, _) = await CreateSelectedTenantUserAsync(transport, cancellationToken);
        using var conflicting = ConflictingTenantRequest(transport, target);

        // Act
        using var ambiguous = await Client.SendAsync(conflicting, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, ambiguous.StatusCode);
    }

    // WHY: Rollback contract: neither the ungranted create nor the ambiguous selection may touch the user created
    // under the selected tenant, so its name and version stay unchanged.
    [Theory]
    [InlineData("path")]
    [InlineData("domain")]
    [InlineData("header")]
    public async Task SendToTenant_RefusedSelections_LeaveTheSelectedTenantsUserUnchanged(
        string transport
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, tag) = await CreateSelectedTenantUserAsync(transport, cancellationToken);
        using var forbidden = OverwritingTenantRequest(transport);
        using var conflicting = ConflictingTenantRequest(transport, target);

        // Act
        using var denied = await Client.SendAsync(forbidden, cancellationToken);
        using var ambiguous = await Client.SendAsync(conflicting, cancellationToken);

        // Assert
        using var check = TenantRequest(transport, HttpMethod.Get, "north", target);
        using var unchanged = await Client.SendAsync(check, cancellationToken);
        using var stored = await ReadAsync(unchanged, cancellationToken);
        Assert.Equal(
            "selected",
            stored
                .RootElement
                .GetProperty("userName")
                .GetString());

        Assert.Equal(tag, unchanged.Headers.ETag);
    }

    private async Task<(string Target, EntityTagHeaderValue? Tag)> CreateSelectedTenantUserAsync(
        string transport,
        CancellationToken cancellationToken
    )
    {
        using var create = TenantRequest(transport, HttpMethod.Post, "north", "Users");
        create.Content = new StringContent(
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"selected"}""",
            Encoding.UTF8,
            "application/scim+json");

        using var created = await Client.SendAsync(create, cancellationToken);
        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var user = await ReadAsync(created, cancellationToken);

        return ("Users/"
            + user
                .RootElement
                .GetProperty("id")
                .GetString(), created.Headers.ETag);
    }

    private static HttpRequestMessage OverwritingTenantRequest(
        string transport
    )
    {
        var forbidden = TenantRequest(transport, HttpMethod.Post, "west", "Users");
        forbidden.Content = new StringContent(
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"overwritten"}""",
            Encoding.UTF8,
            "application/scim+json");

        return forbidden;
    }

    private static HttpRequestMessage ConflictingTenantRequest(
        string transport,
        string target
    )
    {
        var conflicting = TenantRequest(transport, HttpMethod.Get, "north", target);
        if (transport == "header")
        {
            conflicting.Headers.Host = "south.example.test";
        }
        else
        {
            conflicting.Headers.Add("X-Tenant", "south");
        }

        return conflicting;
    }

    private static HttpRequestMessage TenantRequest(
        string transport,
        HttpMethod method,
        string tenant,
        string path
    )
    {
        var route = transport == "path"
            ? "/tenants/" + tenant + "/scim/v2/" + path
            : path;

        var request = new HttpRequestMessage(method, new Uri(route, UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "tenant-selector");
        if (transport == "domain")
        {
            request.Headers.Host = tenant + ".example.test";
        }

        if (transport == "header")
        {
            request.Headers.Add("X-Tenant", tenant);
        }

        return request;
    }

    private static ScimProvisioningAccess? ResolveSelectedTenant(
        HttpRequest request,
        string client
    ) => SelectedTenant(request) is { } selected
        ? new ScimProvisioningAccess(
            new ScimProvisioningScope(selected, "source", client),
            new Uri("https://" + selected + ".example.test/scim/v2"),
            _ => true,
            (_, _) => true,
            (_, _) => true)
        : null;

    /// <summary>Gets the tenant the route, the host name or the header of a request selects, or null.</summary>
    private static string? SelectedTenant(
        HttpRequest request
    )
    {
        var route = request.RouteValues["tenant"] as string;
        var domain = request.Host.Host switch
        {
            "north.example.test" => "north", "south.example.test" => "south", "west.example.test" => "west", _ => null,
        };

        var header = request.Headers["X-Tenant"];
        if ((route is null
                ? 0
                : 1)
            + (domain is null
                ? 0
                : 1)
            + header.Count
            != 1)
        {
            return null;
        }

        var selected = route ?? domain ?? header[0];

        return selected is "north" or "south"
            ? selected
            : null;
    }

    /// <summary>Gets the tenant the journey resolvers bind a caller to.</summary>
    private static string JourneyTenant(
        ClaimsPrincipal caller,
        HttpContext? http
    ) => caller.Identity?.Name switch
    {
        "tenant-b" => "b",
        "tenant-selector" => (http is null
                ? null
                : SelectedTenant(http.Request))
            ?? "a",
        _ => "a",
    };
}
