using Doka.AspNetCore.Scim.Hosting;
using Doka.Scim.ReferenceHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed partial class ReferenceHostTests
{
    private const string Issuer = "https://issuer.example";
    private const string Audience = "scim-api";
    private const string AssignedPasswordText = "Fixture-" + ReferenceLogProbe.Marker + "-940962!";
    private static readonly string[] s_searchSchemas = ["urn:ietf:params:scim:api:messages:2.0:SearchRequest"];
    private static readonly string[] s_idOnly = ["id"];
    private readonly MySqlServer _server;

    public ReferenceHostTests(
        MySqlServer server
    )
    {
        _server = server;
    }

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    /// <summary>Gets each service base and principal shape with the tenant the principal binds to.</summary>
    public static TheoryData<string, string, string?> PrimarySubjectBindings
    {
        get
        {
            var data = new TheoryData<string, string, string?>();
            foreach (var row in PrimarySubjectRows())
            {
                data.Add(row.BaseAddress, row.Principal, row.Tenant);
            }

            return data;
        }
    }

    /// <summary>
    /// Gets each service base and principal shape with the normalized service base its grant carries; a principal
    /// that binds no tenant gets no grant and so no service base.
    /// </summary>
    public static TheoryData<string, string, string?> PrimarySubjectServiceBases
    {
        get
        {
            var data = new TheoryData<string, string, string?>();
            foreach (var row in PrimarySubjectRows())
            {
                data.Add(
                    row.BaseAddress,
                    row.Principal,
                    row.Tenant is null
                        ? null
                        : row.BaseAddress.TrimEnd('/') + "/");
            }

            return data;
        }
    }

    private static List<PrimarySubjectRow> PrimarySubjectRows()
    {
        List<PrimarySubjectRow> rows = [];
        foreach (var serviceBase in new[]
            {
                "https://service.example/scim/v2", "https://service.example:8443/scim/v2/",
            })
        {
            rows.Add(new PrimarySubjectRow(serviceBase, "known", "tenant-a"));
            rows.Add(new PrimarySubjectRow(serviceBase, "numeric-string", "tenant-b"));
            rows.Add(new PrimarySubjectRow(serviceBase, "numeric-integer", null));
            rows.Add(new PrimarySubjectRow(serviceBase, "uppercase-claim-type", null));
            rows.Add(new PrimarySubjectRow(serviceBase, "uppercase-subject", null));
            rows.Add(new PrimarySubjectRow(serviceBase, "known-with-anonymous", "tenant-a"));
            rows.Add(new PrimarySubjectRow(serviceBase, "subjectless-with-supplemental", null));
            rows.Add(new PrimarySubjectRow(serviceBase, "known-with-supplemental", null));
        }

        return rows;
    }

    [Fact]
    public void Build_AmbiguousManufacturerSubject_IsRejectedWithoutDisclosingItsValue()
    {
        // Arrange
        const string subject = "private-provisioning-subject";
        var settings = BaseSettings(Issuer);
        ConfigureClient(settings, 0, subject, "tenant-a", true);
        ConfigureClient(settings, 1, subject, "tenant-b", true);
        settings["Scim:Clients:0:CompatibilityProfile"] = "Entra";
        settings["Scim:Clients:1:CompatibilityProfile"] = "Okta";
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(settings);

        // Act
        var error = Record.Exception(() => ReferenceHostApplication.Build(builder));

        // Assert
        var rejection = Assert.IsType<InvalidOperationException>(error);
        Assert.Contains("Scim:Clients", rejection.Message, StringComparison.Ordinal);
        Assert.Contains("Subject", rejection.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(subject, rejection.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Build_ReferenceHost_WordsEntraWriteConflictsAndGrantsNoAdministration()
    {
        // Arrange
        await using var app = BuildPrimarySubjectHost("https://service.example/scim/v2");

        // Act
        var authority = app.Services.GetRequiredService<IScimEntraProfileAuthority>();

        // Assert
        Assert.Equal(
            "A user can have only one email address of the type work.",
            authority.DescribeWriteConflict(ScimEntraConflict.UserWorkEmails));

        Assert.False(authority.CanManage(new ScimProvisioningScope("tenant-a", "idp", "client"), "client"));
    }

    [Theory]
    [InlineData("http://issuer.example")]
    [InlineData("/relative")]
    [InlineData("https://writer:fixture@issuer.example/tenant")]
    [InlineData("https://@issuer.example")]
    [InlineData("https://issuer.example/tenant?fixture")]
    [InlineData("https://issuer.example/tenant?")]
    [InlineData("https://issuer.example/tenant#fixture")]
    [InlineData("https://issuer.example/tenant#")]
    public void Build_InvalidAuthority_IsRejectedBeforeMetadataDiscovery(
        string authority
    )
    {
        // Arrange
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["Authentication:Authority"] = authority;

        // Act
        var error = Record.Exception(() => ReferenceHostApplication.Build(builder));

        // Assert
        var rejection = Assert.IsType<InvalidOperationException>(error);
        Assert.Contains("Authentication:Authority", rejection.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(authority, rejection.Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(PrimarySubjectBindings))]
    public async Task ResolveAsync_ProvisioningPrincipal_BindsOnlyTheAuthenticatedPrimarySubject(
        string serviceBase,
        string principal,
        string? tenant
    )
    {
        // Arrange
        await using var app = BuildPrimarySubjectHost(serviceBase);
        var writer = app.Services.GetRequiredService<IScimProvisioningAccessResolver>();

        // Act
        var grant = await writer.ResolveAsync(
            PrimarySubjectPrincipal(principal),
            ScimIdentityResourceTypes.Group,
            ScimProvisioningOperation.Read,
            null,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(tenant, grant?.Scope.TenantId);
    }

    [Theory]
    [MemberData(nameof(PrimarySubjectServiceBases))]
    public async Task ResolveAsync_ProvisioningPrincipal_CarriesTheNormalizedServiceBaseOnlyWhenBound(
        string serviceBase,
        string principal,
        string? expected
    )
    {
        // Arrange
        await using var app = BuildPrimarySubjectHost(serviceBase);
        var writer = app.Services.GetRequiredService<IScimProvisioningAccessResolver>();

        // Act
        var grant = await writer.ResolveAsync(
            PrimarySubjectPrincipal(principal),
            ScimIdentityResourceTypes.Group,
            ScimProvisioningOperation.Read,
            null,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expected, grant?.Scope.ServiceBase?.AbsoluteUri);
    }

    [Theory]
    [MemberData(nameof(PrimarySubjectBindings))]
    public async Task ResolveAsync_DiscoveryPrincipal_BindsOnlyTheAuthenticatedPrimarySubject(
        string serviceBase,
        string principal,
        string? tenant
    )
    {
        // Arrange
        await using var app = BuildPrimarySubjectHost(serviceBase);
        var discovery = app.Services.GetRequiredService<IScimDiscoveryAccessResolver>();

        // Act
        var catalog = await discovery.ResolveAsync(
            PrimarySubjectPrincipal(principal),
            ScimDiscoveryEndpoint.Schemas,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(tenant, catalog?.TenantId);
    }

    [Theory]
    [InlineData("office", false, "1A94E25A26ECF54FD8C64941502A30E14614B80CF8ECEB401E9E93490C9F896E")]
    [InlineData("Office", true, "1A94E25A26ECF54FD8C64941502A30E14614B80CF8ECEB401E9E93490C9F896E")]
    [InlineData("level", true, "E2008133045C9793D9F00106402B86588027C77C24FE1EE334E0A35BC7EA4147")]
    public async Task ResolveAsync_CustomFieldGrants_PreserveExistingCursorPolicyRevisions(
        string writeField,
        bool reorder,
        string expectedRevision
    )
    {
        // Arrange
        const string extension = "urn:example:scim:schemas:extension:assignment:2.0:User:";
        var settings = BaseSettings(Issuer);
        ConfigureClient(settings, 0, "configured", "tenant-a", true);
        settings["Scim:Clients:0:Read:4"] = extension + "level";
        settings["Scim:Clients:0:Write:3"] = extension + writeField;
        if (reorder)
        {
            (settings["Scim:Clients:0:Read:0"], settings["Scim:Clients:0:Read:4"]) = (settings["Scim:Clients:0:Read:4"],
                settings["Scim:Clients:0:Read:0"]);

            settings["Scim:Clients:0:Read:5"] = extension + "LEVEL";
        }

        // Act
        var grant = await ResolveConfiguredReadGrantAsync(settings, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expectedRevision, grant?.SearchGrant?.PolicyRevision);
    }

    [Theory]
    [InlineData("Scim:ServiceBase", "https://@service.example/scim/v2")]
    [InlineData("Scim:ServiceBase", "https://user@service.example/scim/v2")]
    [InlineData("Scim:ServiceBase", "https://service.example/scim/v2//")]
    [InlineData("Scim:ServiceBase", "/scim/v2")]
    [InlineData("Scim:ServiceBase", "https://service.example/scim/v2?")]
    [InlineData("Scim:ServiceBase", "https://service.example/scim/v2#")]
    [InlineData("Authentication:Audience", "")]
    [InlineData("Authentication:Audience", "  ")]
    public void Build_InvalidReferenceBinding_NamesTheSetting(
        string key,
        string invalid
    )
    {
        // Arrange
        var builder = ReferenceBindingBuilder(key, invalid);

        // Act
        var error = Record.Exception(() => ReferenceHostApplication.Build(builder));

        // Assert
        Assert.Contains(
            key,
            Assert.IsType<InvalidOperationException>(error)
                .Message,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://@service.example/scim/v2")]
    [InlineData("https://user@service.example/scim/v2")]
    [InlineData("https://service.example/scim/v2//")]
    [InlineData("/scim/v2")]
    [InlineData("https://service.example/scim/v2?")]
    [InlineData("https://service.example/scim/v2#")]
    public void Build_InvalidServiceBase_IsRejectedWithoutDisclosingTheValue(
        string invalid
    )
    {
        // Arrange
        var builder = ReferenceBindingBuilder("Scim:ServiceBase", invalid);

        // Act
        var error = Record.Exception(() => ReferenceHostApplication.Build(builder));

        // Assert
        Assert.DoesNotContain(
            invalid,
            Assert.IsType<InvalidOperationException>(error)
                .Message,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Operations", "Serach")]
    [InlineData("Operations", "search")]
    [InlineData("Operations", "2")]
    [InlineData("ResourceTypes", "Users")]
    [InlineData("ResourceTypes", "UnknownType")]
    public async Task Build_UnknownClientGrant_IsReportedBeforeTheHostStarts(
        string setting,
        string invalid
    )
    {
        // Arrange
        var settings = BaseSettings(Issuer);
        ConfigureClient(settings, 0, "configured", "tenant-a", false);
        settings[$"Scim:Clients:0:{setting}:1"] = invalid;
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(settings);

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            await using var app = ReferenceHostApplication.Build(builder);
        });

        // Assert
        var rejection = Assert.IsType<InvalidOperationException>(error);
        Assert.Contains("Scim:Clients:0:" + setting, rejection.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("configured", rejection.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StartAsync_SearchBindingWithoutSearchServices_FailsWithAMissingPrerequisite()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var app = BuildHostWithoutSearchServices(allowsSearch: true);
        await using var running = app.StopWhenDisposed();

        // Act
        var error = await Record.ExceptionAsync(() => app.StartAsync(cancellationToken));

        // Assert
        var failure = Assert.IsType<InvalidOperationException>(error);
        var diagnostic = Assert.IsType<ScimFeatureDiagnostic>(failure.Data[typeof(ScimFeatureDiagnostic)]);
        Assert.Equal(ScimFeatureState.MissingPrerequisite, diagnostic.State);
        Assert.False(app.Lifetime.ApplicationStarted.IsCancellationRequested);
    }

    [Fact]
    public async Task StartAsync_NoSearchBindingWithoutSearchServices_StartsTheHost()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var app = BuildHostWithoutSearchServices(allowsSearch: false);

        // Act
        await app.StartAsync(cancellationToken);

        // Assert
        Assert.True(app.Lifetime.ApplicationStarted.IsCancellationRequested);
        await app.StopAsync(cancellationToken);
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task StopAsync_AfterRequestsOnEveryRoute_LeavesLogEventsWithoutADisclosedValue(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        await ExerciseEveryRouteAsync(host);

        // Act
        await host.StopAsync(TestCancellationToken);

        // Assert
        Assert.True(host.LogProbe.Events > 0);
        Assert.Equal(0, host.LogProbe.Disclosures);
    }

    /// <summary>
    /// Sends the requests of every reference host case once, accepted and refused, so the log probe sees each
    /// route with the private marker in its credentials, filters and query strings.
    /// </summary>
    private static async Task ExerciseEveryRouteAsync(
        ReferenceHost host
    )
    {
        var users = await host.CreatePasswordUsersAsync();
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
            using var refused = await SendRefusedWriteAsync(host, write);
        }

        foreach (var placement in new[] { "query", "body" })
        {
            using var search = await SendCredentialSearchAsync(host, placement);
        }

        var privateFilter = "userName eq " + JsonSerializer.Serialize(users.Login);
        using (await host.SendAsync(
            HttpMethod.Get,
            "Users?filter=" + Uri.EscapeDataString(privateFilter),
            "reader",
            TestCancellationToken)) { }

        using (await host.SendAsync(
            HttpMethod.Get,
            users.Resource + "?source=directory&probe=" + ReferenceLogProbe.Marker,
            "importer",
            TestCancellationToken)) { }

        foreach (var author in new[] { "foreign-writer", "csv-writer" })
        {
            var localPath = await ArrangeUpdatedLocalAliceAsync(host, author);
            using var deleted = await host.SendAsync(
                HttpMethod.Delete,
                localPath,
                author,
                s_conflictingHints,
                TestCancellationToken);
        }

        await using var front = await RegistrationFront.StartAsync(host);
        await front.ArrangeRegisteredAsync("east", "quota-first");
        using var limited = await front.RegisterAsync("east", "quota-second");
        await ArrangeNestedMemberAsync(host);
        var managed = await CreateManagedEmployeeAsync(host);
        await RenameManagerAsync(host, managed);
    }

    private static Dictionary<string, string?> BaseSettings(
        string authority
    ) => new()
    {
        ["Authentication:Authority"] = authority,
        ["Authentication:Audience"] = Audience,
        ["Scim:ServiceBase"] = "https://service.example/scim/v2",
    };

    private static WebApplicationBuilder ReferenceBindingBuilder(
        string key,
        string invalid
    )
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["Authentication:Authority"] = Issuer;
        builder.Configuration["Authentication:Audience"] = Audience;
        builder.Configuration["Scim:ServiceBase"] = "https://service.example/scim/v2/";
        builder.Configuration[key] = invalid;

        return builder;
    }

    private static WebApplication BuildPrimarySubjectHost(
        string serviceBase
    )
    {
        var settings = BaseSettings("https://issuer.example:8443/tenant");
        settings["Scim:ServiceBase"] = serviceBase;
        ConfigureClient(settings, 0, "configured", "tenant-a", false);
        ConfigureClient(settings, 1, "4711", "tenant-b", false);
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(settings);

        return ReferenceHostApplication.Build(builder);
    }

    private static ClaimsPrincipal PrimarySubjectPrincipal(
        string principal
    )
    {
        var known = new ClaimsIdentity([new Claim("sub", "configured")], "host");
        var supplemental = new ClaimsIdentity([new Claim("sub", "configured")]);

        return principal switch
        {
            "known" => new ClaimsPrincipal(known),
            "numeric-string" => new ClaimsPrincipal(
                new ClaimsIdentity([new Claim("sub", "4711", ClaimValueTypes.String)], "host")),
            "numeric-integer" => new ClaimsPrincipal(
                new ClaimsIdentity([new Claim("sub", "4711", ClaimValueTypes.Integer64)], "host")),
            "uppercase-claim-type" => new ClaimsPrincipal(new ClaimsIdentity([new Claim("SUB", "configured")], "host")),
            "uppercase-subject" => new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "CONFIGURED")], "host")),
            "known-with-anonymous" => new ClaimsPrincipal(new[] { known, new ClaimsIdentity() }),
            "subjectless-with-supplemental" => new ClaimsPrincipal(new[] { new ClaimsIdentity("host"), supplemental }),
            "known-with-supplemental" => new ClaimsPrincipal(new[] { known, supplemental }),
            _ => throw new ArgumentOutOfRangeException(nameof(principal)),
        };
    }

    private static async Task<ScimProvisioningAccess?> ResolveConfiguredReadGrantAsync(
        Dictionary<string, string?> settings,
        CancellationToken cancellationToken
    )
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(settings);
        await using var app = ReferenceHostApplication.Build(builder);
        var resolver = app.Services.GetRequiredService<IScimProvisioningAccessResolver>();
        var caller = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "configured")], "host"));

        return await resolver.ResolveAsync(
            caller,
            ScimIdentityResourceTypes.Group,
            ScimProvisioningOperation.Read,
            null,
            cancellationToken);
    }

    private static WebApplication BuildHostWithoutSearchServices(
        bool allowsSearch
    )
    {
        var settings = BaseSettings(Issuer);
        settings["ConnectionStrings:Scim"] = "Server=127.0.0.1;Port=1;Database=unused";
        ConfigureClient(settings, 0, "test-subject", "test-tenant", false);
        if (allowsSearch)
        {
            settings["Scim:Clients:0:Operations:1"] = "Search";
        }

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Host.ConfigureContainer<IServiceCollection>((_, services) => services.RemoveAll<IScimIdentitySearch>());

        return ReferenceHostApplication.Build(builder);
    }

    private ReferenceContext CreateReferenceContext(
        string connection
    )
    {
        var options = new DbContextOptionsBuilder<ReferenceContext>();
        options.UseScimMySql(connection, "Reference_", _server.Version);

        return new ReferenceContext(options.Options);
    }

    private static void ConfigureClient(
        Dictionary<string, string?> settings,
        int index,
        string subject,
        string tenant,
        bool write,
        string source = "directory"
    )
    {
        var prefix = FormattableString.Invariant($"Scim:Clients:{index}:");
        settings[prefix + "Tenant"] = tenant;
        settings[prefix + "Source"] = source;
        settings[prefix + "Subject"] = subject;

        // WHY: Several clients of a tenant write the same fields, so each needs a rank; equal ranks keep the last
        // writer.
        settings[prefix + "Rank"] = "1";
        settings[prefix + "Operations:0"] = "Read";
        var schema = ScimIdentitySchemas.User.Id + ":";
        settings[prefix + "Read:0"] = schema + "id";
        settings[prefix + "Read:1"] = schema + "schemas";
        settings[prefix + "Read:2"] = schema + "userName";
        if (write)
        {
            settings[prefix + "Operations:1"] = "Create";
            settings[prefix + "Operations:2"] = "Patch";
            settings[prefix + "Operations:3"] = "Delete";
            settings[prefix + "Read:3"] = schema + "displayName";
            settings[prefix + "Write:0"] = schema + "userName";
            settings[prefix + "Write:1"] = schema + "displayName";
            settings[prefix + "Write:2"] = schema + "password";
        }
    }

    /// <summary>One service base and principal shape with the tenant the principal binds to.</summary>
    private sealed record PrimarySubjectRow(
        string BaseAddress,
        string Principal,
        string? Tenant
    );
}
