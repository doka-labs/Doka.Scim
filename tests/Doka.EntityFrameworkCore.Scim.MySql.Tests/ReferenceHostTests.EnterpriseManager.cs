using System.Net.Http.Headers;
using Doka.Scim.ReferenceHost;
using Microsoft.Extensions.Configuration;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed partial class ReferenceHostTests
{
    private const string ManagerRename = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
         "Operations":[{"op":"replace","path":"displayName","value":"Second Manager"}]}
        """;

    private static readonly string s_enterprise = ScimIdentitySchemas.EnterpriseUser.Id;

    [Fact]
    public async Task ResolveAsync_ManagerTargetGrantWithEveryUserReadAccess_AllowsEveryManagerId()
    {
        // Arrange
        await using var app = BuildManagerTargetHost("all");
        var resolver = app.Services.GetRequiredService<IScimProvisioningAccessResolver>();

        // Act
        var grant = await ResolveManagerSearchAsync(resolver);

        // Assert
        Assert.Null(
            Assert.IsType<ScimManagerDisplayTargets>(grant?.SearchGrant?.ManagerDisplayTargets)
                .AllowedIds);
    }

    [Theory]
    [InlineData("id")]
    [InlineData("schemas")]
    [InlineData("displayName")]
    [InlineData("operation")]
    [InlineData("type")]
    public async Task ResolveAsync_ManagerTargetGrantMissingUserReadAccess_AllowsNoManagerId(
        string missing
    )
    {
        // Arrange
        await using var app = BuildManagerTargetHost(missing);
        var resolver = app.Services.GetRequiredService<IScimProvisioningAccessResolver>();

        // Act
        var grant = await ResolveManagerSearchAsync(resolver);

        // Assert
        var targets = Assert.IsType<ScimManagerDisplayTargets>(grant?.SearchGrant?.ManagerDisplayTargets);
        Assert.Empty(Assert.IsType<IReadOnlySet<string>>(targets.AllowedIds, exactMatch: false));
    }

    private static Task<ScimProvisioningAccess?> ResolveManagerSearchAsync(
        IScimProvisioningAccessResolver resolver
    ) => resolver
        .ResolveAsync(
            new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "configured")], "host")),
            ScimIdentityResourceTypes.Group,
            ScimProvisioningOperation.Search,
            null,
            TestContext.Current.CancellationToken)
        .AsTask();

    /// <summary>
    /// Builds a host whose writing client lacks the user read access, the user type or the read operation that the
    /// missing value names; all leaves the access complete.
    /// </summary>
    private static WebApplication BuildManagerTargetHost(
        string missing
    )
    {
        var settings = new Dictionary<string, string?>
        {
            ["Authentication:Authority"] = Issuer,
            ["Authentication:Audience"] = Audience,
            ["Scim:ServiceBase"] = "https://service.example/scim/v2",
        };

        ConfigureClient(settings, 0, "configured", "tenant-a", true);
        settings["Scim:Clients:0:Operations:4"] = "Search";
        if (missing == "operation")
        {
            settings["Scim:Clients:0:Operations:0"] = "Search";
        }

        if (missing == "type")
        {
            settings["Scim:Clients:0:ResourceTypes:0"] = "Group";
        }

        foreach (var key in settings
            .Keys
            .Where(key => key.StartsWith("Scim:Clients:0:Read:", StringComparison.Ordinal))
            .ToArray())
        {
            if (settings[key] == ScimIdentitySchemas.User.Id + ":" + missing)
            {
                settings[key] = ScimIdentitySchemas.Group.Id + ":" + missing;
            }
        }

        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(settings);

        return ReferenceHostApplication.Build(builder);
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task GetUser_EmployeeWithAManager_ShowsTheManagersCurrentDisplayName(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var managed = await CreateManagedEmployeeAsync(host);

        // Act
        using var response = await SendManagerRequestAsync(host, HttpMethod.Get, managed.EmployeePath, null, null);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(response.Headers.ETag);
        using var employee = await ReferenceHost.ParseAsync(response, TestCancellationToken);
        Assert.Equal((managed.ManagerId, "First Manager"), ManagerOf(employee));
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task GetUser_UnchangedEmployeeWithItsETag_Returns304(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var managed = await CreateManagedEmployeeAsync(host);
        var tag = await ReadEmployeeTagAsync(host, managed, null);

        // Act
        using var response = await SendManagerRequestAsync(host, HttpMethod.Get, managed.EmployeePath, null, tag);

        // Assert
        Assert.Equal(HttpStatusCode.NotModified, response.StatusCode);
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task PatchUser_ManagerRenamed_Succeeds(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var managed = await CreateManagedEmployeeAsync(host);

        // Act
        using var response = await SendManagerRequestAsync(
            host,
            HttpMethod.Patch,
            "Users/" + managed.ManagerId,
            ManagerRename,
            null);

        // Assert
        Assert.True(response.IsSuccessStatusCode);
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task GetUser_EmployeeWithItsOldETagAfterTheManagerRenamed_ReturnsTheNewNameWithANewETag(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var managed = await CreateManagedEmployeeAsync(host);
        var firstTag = await ReadEmployeeTagAsync(host, managed, null);
        await RenameManagerAsync(host, managed);

        // Act
        using var response = await SendManagerRequestAsync(host, HttpMethod.Get, managed.EmployeePath, null, firstTag);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual(firstTag, Assert.IsType<EntityTagHeaderValue>(response.Headers.ETag));
        using var employee = await ReferenceHost.ParseAsync(response, TestCancellationToken);
        Assert.Equal((managed.ManagerId, "Second Manager"), ManagerOf(employee));
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task GetUser_EmployeeWithItsCurrentETagAfterTheManagerRenamed_Returns304(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var managed = await CreateManagedEmployeeAsync(host);
        var firstTag = await ReadEmployeeTagAsync(host, managed, null);
        await RenameManagerAsync(host, managed);
        var currentTag = await ReadEmployeeTagAsync(host, managed, firstTag);

        // Act
        using var response = await SendManagerRequestAsync(
            host,
            HttpMethod.Get,
            managed.EmployeePath,
            null,
            currentTag);

        // Assert
        Assert.Equal(HttpStatusCode.NotModified, response.StatusCode);
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task GetUsers_CountOnTheCurrentManagerName_CountsTheEmployeeInTheDatabase(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var managed = await CreateManagedEmployeeAsync(host);
        await RenameManagerAsync(host, managed);
        host.ManagerQueries.Observing = true;

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Get,
            ManagerDisplayFilter("Second Manager") + "&count=0",
            "manager-writer",
            TestCancellationToken);

        // Assert
        host.ManagerQueries.Observing = false;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, await TotalResultsAsync(response));
        Assert.True(Volatile.Read(ref host.ManagerQueries.Counts) > 0);
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task GetUsers_FilterOnTheCurrentManagerName_FindsTheEmployee(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var managed = await CreateManagedEmployeeAsync(host);
        await RenameManagerAsync(host, managed);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Get,
            ManagerDisplayFilter("Second Manager") + "&count=10",
            "manager-writer",
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var found = await ReferenceHost.ParseAsync(response, TestCancellationToken);
        Assert.Equal(
            managed.EmployeeId,
            Assert
                .Single(
                    found
                        .RootElement
                        .GetProperty("Resources")
                        .EnumerateArray())
                .GetProperty("id")
                .GetString());
    }

    [Theory]
    [InlineData("migrated", "manager-writer", "First Manager")]
    [InlineData("migrated", "manager-limited", "Second Manager")]
    [InlineData("current", "manager-writer", "First Manager")]
    [InlineData("current", "manager-limited", "Second Manager")]
    public async Task GetUsers_ManagerNameStaleOrNotGrantedToTheClient_CountsNoEmployee(
        string store,
        string subject,
        string name
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var managed = await CreateManagedEmployeeAsync(host);
        await RenameManagerAsync(host, managed);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Get,
            ManagerDisplayFilter(name) + "&count=0",
            subject,
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, await TotalResultsAsync(response));
    }

    /// <summary>Creates a manager named First Manager and an employee that references it.</summary>
    private static async Task<ManagedEmployee> CreateManagedEmployeeAsync(
        ReferenceHost host
    )
    {
        var managerId = await host.CreateAsync(
            "Users",
            "manager-writer",
            """{"schemas":["urn:ietf:params:scim:schemas:"""
            + """core:2.0:User"],"userName":"manager","displayName":"First Manager"}""");

        var employeeId = await host.CreateAsync(
            "Users",
            "manager-writer",
            JsonSerializer.Serialize(
                new Dictionary<string, object>
                {
                    ["schemas"] = new[] { ScimIdentitySchemas.User.Id, s_enterprise },
                    ["userName"] = "managed-employee",
                    [s_enterprise] = new { manager = new { value = managerId } },
                }));

        return new ManagedEmployee(managerId, employeeId);
    }

    private static async Task RenameManagerAsync(
        ReferenceHost host,
        ManagedEmployee managed
    )
    {
        using var renamed = await SendManagerRequestAsync(
            host,
            HttpMethod.Patch,
            "Users/" + managed.ManagerId,
            ManagerRename,
            null);

        renamed.EnsureSuccessStatusCode();
    }

    /// <summary>
    /// Reads the employee and returns its entity tag; a known tag must have changed for the read to succeed.
    /// </summary>
    private static async Task<EntityTagHeaderValue> ReadEmployeeTagAsync(
        ReferenceHost host,
        ManagedEmployee managed,
        EntityTagHeaderValue? known
    )
    {
        using var response = await SendManagerRequestAsync(host, HttpMethod.Get, managed.EmployeePath, null, known);
        response.EnsureSuccessStatusCode();

        return response.Headers.ETag ?? throw new InvalidOperationException("The employee has no entity tag.");
    }

    private static Task<HttpResponseMessage> SendManagerRequestAsync(
        ReferenceHost host,
        HttpMethod method,
        string route,
        string? json,
        EntityTagHeaderValue? tag
    ) => host.SendAsync(
        method,
        route,
        "manager-writer",
        new ReferenceHost.SignedRequest
        {
            Json = json,
            IfNoneMatch = tag,
        },
        TestCancellationToken);

    private static string ManagerDisplayFilter(
        string name
    ) => "Users?startIndex=1&attributes=id&filter="
        + Uri.EscapeDataString(s_enterprise + ":manager.displayName eq " + JsonSerializer.Serialize(name));

    private static async Task<int> TotalResultsAsync(
        HttpResponseMessage response
    )
    {
        using var page = await ReferenceHost.ParseAsync(response, TestCancellationToken);

        return page
            .RootElement
            .GetProperty("totalResults")
            .GetInt32();
    }

    private static (string? Id, string? DisplayName) ManagerOf(
        JsonDocument employee
    )
    {
        var manager = employee
            .RootElement
            .GetProperty(s_enterprise)
            .GetProperty("manager");

        return (manager
            .GetProperty("value")
            .GetString(), manager
            .GetProperty("displayName")
            .GetString());
    }

    /// <summary>The ids of a manager and of the employee that references it.</summary>
    private sealed record ManagedEmployee(
        string ManagerId,
        string EmployeeId
    )
    {
        internal string EmployeePath => "Users/" + EmployeeId;
    }

    private sealed class ManagerQueryObserver : DbCommandInterceptor
    {
        internal int Counts;
        internal volatile bool Observing;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Observing
                && command.CommandText.Contains("COUNT(", StringComparison.OrdinalIgnoreCase)
                && command.CommandText.Contains("Reference_ScimResources", StringComparison.Ordinal)
                && command.CommandText.Contains("Display", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref Counts);
            }

            return ValueTask.FromResult(result);
        }
    }
}
