namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimChannelOperationSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PutWithTheEqualReadOnlyValue_AcceptsTheReplacement(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var rig = ScimChannelRig.Start(host, [Crm(Writes)]);
        var id = await rig.CreateAsync(Alice, cancellationToken);

        // Act
        var outcome = await rig.ExecuteAsync(
            ScimChannelRig.Caller("crm"),
            ScimHttpMethods.Put,
            id,
            Put("alice", "Renamed", ""","title":"Boss" """),
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Ok, outcome.Status);
        Assert.Equal("Renamed", await rig.ReadAsync(id, "displayName", cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PutWithACaseInsensitivelyEqualReadOnlyValue_AcceptsTheReplacement(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var rig = ScimChannelRig.Start(host, [Crm(Writes)]);
        var id = await rig.CreateAsync(Alice, cancellationToken);

        // Act
        var outcome = await rig.ExecuteAsync(
            ScimChannelRig.Caller("crm"),
            ScimHttpMethods.Put,
            id,
            Put("ALICE", "Renamed", string.Empty),
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Ok, outcome.Status);
        Assert.Equal("Renamed", await rig.ReadAsync(id, "displayName", cancellationToken));
        Assert.Equal("alice", await rig.ReadAsync(id, "userName", cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PatchWithTheEqualReadOnlyValue_AcceptsTheChange(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var rig = ScimChannelRig.Start(host, [Crm(Writes)]);
        var id = await rig.CreateAsync(Alice, cancellationToken);

        // Act
        var outcome = await rig.ExecuteAsync(
            ScimChannelRig.Caller("crm"),
            ScimHttpMethods.Patch,
            id,
            ScimChannelRig.Replace("title", "Boss"),
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Ok, outcome.Status);
        Assert.Equal("Boss", await rig.ReadAsync(id, "title", cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PutWithADifferentReadOnlyValue_RejectsWith403AndKeepsTheValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var rig = ScimChannelRig.Start(host, [Crm(Writes)]);
        var id = await rig.CreateAsync(Alice, cancellationToken);

        // Act
        var status = await rig.RejectAsync(
            ScimChannelRig.Caller("crm"),
            ScimHttpMethods.Put,
            id,
            Put("alice", "Alice", ""","title":"Chief" """),
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Forbidden, status);
        Assert.Equal("Boss", await rig.ReadAsync(id, "title", cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PatchWithADifferentReadOnlyValue_RejectsWith403AndKeepsTheValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var rig = ScimChannelRig.Start(host, [Crm(Writes)]);
        var id = await rig.CreateAsync(Alice, cancellationToken);

        // Act
        var status = await rig.RejectAsync(
            ScimChannelRig.Caller("crm"),
            ScimHttpMethods.Patch,
            id,
            ScimChannelRig.Replace("title", "Chief"),
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Forbidden, status);
        Assert.Equal("Boss", await rig.ReadAsync(id, "title", cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PutOmittingReadOnlyAndHiddenFields_KeepsTheirStoredValues(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var rig = ScimChannelRig.Start(host, [Crm(Writes)]);
        var id = await rig.CreateAsync(Alice, cancellationToken);

        // Act
        var outcome = await rig.ExecuteAsync(
            ScimChannelRig.Caller("crm"),
            ScimHttpMethods.Put,
            id,
            Put("alice", "Renamed", string.Empty),
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Ok, outcome.Status);
        Assert.Equal("Boss", await rig.ReadAsync(id, "title", cancellationToken));
        Assert.Equal("Al", await rig.ReadAsync(id, "nickName", cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PutWithAHiddenField_IgnoresItAndKeepsTheStoredValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var rig = ScimChannelRig.Start(host, [Crm(Writes)]);
        var id = await rig.CreateAsync(Alice, cancellationToken);

        // Act
        var outcome = await rig.ExecuteAsync(
            ScimChannelRig.Caller("crm"),
            ScimHttpMethods.Put,
            id,
            Put("alice", "Renamed", ""","nickName":"Other" """),
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Ok, outcome.Status);
        Assert.Equal("Al", await rig.ReadAsync(id, "nickName", cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PatchPathOnAHiddenField_RejectsWith400AndKeepsTheValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var rig = ScimChannelRig.Start(host, [Crm(Writes)]);
        var id = await rig.CreateAsync(Alice, cancellationToken);

        // Act
        var status = await rig.RejectAsync(
            ScimChannelRig.Caller("crm"),
            ScimHttpMethods.Patch,
            id,
            ScimChannelRig.Replace("nickName", "Other"),
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.BadRequest, status);
        Assert.Equal("Al", await rig.ReadAsync(id, "nickName", cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_HiddenFieldOnAChannelRejectingUnknownMembers_RejectsWith400(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var strict = new ScimChannel(
            "crm",
            ScimChannelKind.Scim,
            Writes,
            [ScimChannelCallerMatch.ByScheme(ScimChannelRig.Scheme, ScimChannelRig.ClientClaim, "crm")],
            [new ScimChannelResourceGrant("User", ScimChannelRig.Read, ScimChannelRig.Write)])
        {
            TenantId = ScimChannelRig.Tenant,
            RejectUnknownMembers = true,
        };

        await using var rig = ScimChannelRig.Start(host, [strict]);
        var id = await rig.CreateAsync(Alice, cancellationToken);

        // Act
        var status = await rig.RejectAsync(
            ScimChannelRig.Caller("crm"),
            ScimHttpMethods.Put,
            id,
            Put("alice", "Renamed", ""","nickName":"Other" """),
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.BadRequest, status);
        Assert.Equal("Alice", await rig.ReadAsync(id, "displayName", cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_HostNarrowingAGrantedField_RejectsItsChangeWith403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var rig = ScimChannelRig.Start(
            host,
            [Crm(Writes)],
            services => services.AddSingleton<IScimProvisioningAccessResolver>(
                new HostAccess((_, field) => field != "displayName")));

        var id = await rig.CreateAsync(Alice, cancellationToken);

        // Act
        var status = await rig.RejectAsync(
            ScimChannelRig.Caller("crm"),
            ScimHttpMethods.Patch,
            id,
            ScimChannelRig.Replace("displayName", "Renamed"),
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Forbidden, status);
        Assert.Equal("Alice", await rig.ReadAsync(id, "displayName", cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_HostWideningAFieldTheChannelCannotWrite_StillRejectsItsChangeWith403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var rig = ScimChannelRig.Start(
            host,
            [Crm(Writes)],
            services => services.AddSingleton<IScimProvisioningAccessResolver>(new HostAccess((_, _) => true)));

        var id = await rig.CreateAsync(Alice, cancellationToken);

        // Act
        var status = await rig.RejectAsync(
            ScimChannelRig.Caller("crm"),
            ScimHttpMethods.Patch,
            id,
            ScimChannelRig.Replace("title", "Chief"),
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Forbidden, status);
        Assert.Equal("Boss", await rig.ReadAsync(id, "title", cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_HostNamingAnotherTenant_RejectsWith503(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var rig = ScimChannelRig.Start(
            host,
            [Crm(Writes)],
            services => services.AddSingleton<IScimProvisioningAccessResolver>(
                new HostAccess((_, _) => true, "other-tenant")));

        var id = await rig.CreateAsync(Alice, cancellationToken);

        // Act
        var status = await rig.RejectAsync(
            ScimChannelRig.Caller("crm"),
            ScimHttpMethods.Get,
            id,
            string.Empty,
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.ServiceUnavailable, status);
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_DroppingAnExtensionWithAValueTheChannelCannotWrite_RejectsWith403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var reader = ScimChannelRig.Channel(
            "crm",
            Writes,
            [.. ScimChannelRig.Read, ScimIdentitySchemas.EnterpriseUser.Id + ":employeeNumber"],
            ScimChannelRig.Write);

        await using var rig = ScimChannelRig.Start(host, [reader]);
        var id = await rig.CreateAsync(
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User",
            "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User"],"userName":"alice",
            "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User":{"employeeNumber":"42"}}
            """,
            cancellationToken);

        // Act
        var status = await rig.RejectAsync(
            ScimChannelRig.Caller("crm"),
            ScimHttpMethods.Patch,
            id,
            """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
            "Operations":[
            {"op":"remove","path":"urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:employeeNumber"},
            {"op":"replace","path":"schemas","value":["urn:ietf:params:scim:schemas:core:2.0:User"]}]}
            """,
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Forbidden, status);
        Assert.Equal("42", await rig.ReadEmployeeNumberAsync(id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_ChangeOfEveryReadOnlyUserField_RejectsWith403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = ScimIdentitySchemas
            .User
            .Attributes
            .SelectMany(field => field.SubAttributes.IsEmpty || field.MultiValued
                ? [(Path: field.Name, Field: field)]
                : field.SubAttributes.Select(child => (Path: field.Name + "." + child.Name, Field: child)))
            .Where(item => item.Field is
            {
                MultiValued: false,
                Mutability: ScimMutability.ReadWrite,
                Type: ScimAttributeType.Text or ScimAttributeType.Boolean,
            })
            .ToList();

        var readOnly = ScimChannelRig.Channel(
            "crm",
            Writes,
            fields
                .Select(item => item.Path)
                .ToList(),
            []);

        await using var rig = ScimChannelRig.Start(host, [readOnly]);
        var id = await rig.CreateAsync(Alice, cancellationToken);
        List<string> accepted = [];

        // Act
        foreach (var (path, field) in fields)
        {
            var value = field.Type == ScimAttributeType.Boolean
                ? "true"
                : path == "timezone"
                    ? "\"Europe/Berlin\""
                    : "\"en\"";

            var status = await rig.RejectAsync(
                ScimChannelRig.Caller("crm"),
                ScimHttpMethods.Patch,
                id,
                $$"""
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
                "Operations":[{"op":"replace","path":"{{path}}","value":{{value}}}]}
                """,
                cancellationToken);

            if (status != ScimHttpStatusCodes.Forbidden)
            {
                accepted.Add(path + ": " + status);
            }
        }

        // Assert
        Assert.NotEmpty(fields);
        Assert.Empty(accepted);
    }

    private static string Put(
        string userName,
        string displayName,
        string more
    ) => $$"""
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"{{userName}}",
        "displayName":"{{displayName}}"{{more}}}
        """;

    /// <summary>A host resolver that binds the channel inventory and narrows the write grant.</summary>
    private sealed class HostAccess : IScimProvisioningAccessResolver
    {
        private readonly Func<string, string, bool> _canWrite;
        private readonly string _tenant;

        internal HostAccess(
            Func<string, string, bool> canWrite,
            string tenant = ScimChannelRig.Tenant
        )
        {
            _canWrite = canWrite;
            _tenant = tenant;
        }

        public ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition resourceType,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimProvisioningAccess?>(
            new ScimProvisioningAccess(
                new ScimProvisioningScope(_tenant, "default", "host"),
                ScimResourceOperationValues.ServiceBase,
                _ => true,
                (_, _) => true,
                _canWrite));
    }
}
