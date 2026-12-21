using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountProjectionSpecification<TServer>
{
    [Theory]
    [DatabaseLines("link")]
    [DatabaseLines("activation")]
    [DatabaseLines("unbound")]
    public async Task LinkAsync_GroupInsteadOfAUser_Throws(
        int databaseLevel,
        int efLevel,
        string operation
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var custom = await ArrangeCustomUserAsync(db, operation);

        // Act
        var error = await Record.ExceptionAsync(() => custom.Admin.LinkAsync(
            custom.Scope,
            "app",
            custom.Group,
            Account,
            0,
            TestCancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Theory]
    [DatabaseLines("link")]
    [DatabaseLines("activation")]
    [DatabaseLines("unbound")]
    public async Task LinkAsync_UserNamedInAnotherSource_Throws(
        int databaseLevel,
        int efLevel,
        string operation
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var custom = await ArrangeCustomUserAsync(db, operation);

        // Act
        var error = await Record.ExceptionAsync(() => custom.Admin.LinkAsync(
            Csv,
            "app",
            custom.User,
            Account,
            0,
            TestCancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Theory]
    [DatabaseLines("link")]
    [DatabaseLines("activation")]
    [DatabaseLines("unbound")]
    public async Task LinkAsync_ScopeWithoutTheCustomUserCatalog_Throws(
        int databaseLevel,
        int efLevel,
        string operation
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var custom = await ArrangeCustomUserAsync(db, operation);

        // Act
        var error = await Record.ExceptionAsync(() => custom.Admin.LinkAsync(
            Hr,
            "app",
            custom.User,
            Account,
            0,
            TestCancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Theory]
    [DatabaseLines("link")]
    [DatabaseLines("activation")]
    [DatabaseLines("unbound")]
    public async Task PendingActivationAsync_ScopeWithoutTheCustomUserCatalog_FindsNothing(
        int databaseLevel,
        int efLevel,
        string operation
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var custom = await ArrangeCustomUserAsync(db, operation);

        // Act
        var pending = await custom.Admin.PendingActivationAsync(Hr, "app", 1, TestCancellationToken);

        // Assert
        Assert.Empty(pending);
    }

    [Theory]
    [DatabaseLines("link")]
    [DatabaseLines("activation")]
    [DatabaseLines("unbound")]
    public async Task PendingUnboundGenerationAsync_ScopeWithoutTheCustomUserCatalog_FindsNothing(
        int databaseLevel,
        int efLevel,
        string operation
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var custom = await ArrangeCustomUserAsync(db, operation);

        // Act
        var pending = await custom.Admin.PendingUnboundGenerationAsync(Hr, "app", 1, TestCancellationToken);

        // Assert
        Assert.Empty(pending);
    }

    [Theory]
    [DatabaseLines]
    public async Task LinkAsync_CustomUserInItsCatalog_LinksTheAccount(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var custom = await ArrangeCustomUserAsync(db, "link");

        // Act
        await custom.Admin.LinkAsync(custom.Scope, "app", custom.User, Account, 0, TestCancellationToken);

        // Assert
        await AssertLinkedAndEffectiveAsync(db, custom);
    }

    [Theory]
    [DatabaseLines]
    public async Task ActivateAsync_PendingCustomUser_LinksTheAccount(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var custom = await ArrangeCustomUserAsync(db, "activation");
        var pending =
            (await custom.Admin.PendingActivationAsync(custom.Scope, "app", 10, TestCancellationToken)).Single();

        // Act
        await custom.Admin.ActivateAsync(custom.Scope, pending, TestCancellationToken);

        // Assert
        await AssertLinkedAndEffectiveAsync(db, custom);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileUnboundAsync_CustomUserOfAnEarlierGeneration_LinksTheAccount(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var custom = await ArrangeCustomUserAsync(db, "unbound");
        var transition =
            (await custom.Admin.PendingUnboundGenerationAsync(custom.Scope, "app", 10, TestCancellationToken)).Single();

        // Act
        await custom.Admin.ReconcileUnboundAsync(custom.Scope, transition, TestCancellationToken);

        // Assert
        await AssertLinkedAndEffectiveAsync(db, custom);
    }

    [Theory]
    [DatabaseLines]
    public async Task PreviewAsync_ResumeWithoutTheSourceCatalog_Returns403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var employee = await ArrangeDetachedEmployeeAsync(db);
        await using var deniedDb = Create(database, connection);
        var denied = CreateRecovery(deniedDb, employee.Mapping);

        // Act
        var error = await Record.ExceptionAsync(() => denied.PreviewAsync(Hr, employee.Target, TestCancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task PreviewAsync_ResumeWithTheSourceCatalog_ReportsNoBlockers(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var employee = await ArrangeDetachedEmployeeAsync(db);

        // Act
        var preview = await CreateRecovery(db, employee.Mapping)
            .PreviewAsync(employee.Scope, employee.Target, TestCancellationToken);

        // Assert
        Assert.Empty(preview.Blockers);
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_ResumeWithoutTheSourceCatalog_Returns403AndKeepsTheLinkDetached(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var employee = await ArrangeDetachedEmployeeAsync(db);
        var intent = new ScimResumeIntent(Guid.NewGuid(), "restore-link", [employee.Target]);
        await CreateRecovery(db, employee.Mapping)
            .AcceptAsync(employee.Scope, intent, TestCancellationToken);

        await using var workerDb = Create(database, connection);
        var worker = CreateRecovery(workerDb, employee.Mapping);

        // Act
        var error = await Record.ExceptionAsync(() => worker.AdvanceAsync(
            Hr,
            intent.OperationId,
            employee.Target,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Equal(
            employee.Detached,
            await employee.Admin.InspectAsync(employee.Scope, "app", employee.User, TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_ResumeWithTheSourceCatalog_RestoresTheLink(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var employee = await ArrangeDetachedEmployeeAsync(db);
        var intent = new ScimResumeIntent(Guid.NewGuid(), "restore-link", [employee.Target]);
        var recovery = CreateRecovery(db, employee.Mapping);
        await recovery.AcceptAsync(employee.Scope, intent, TestCancellationToken);

        // Act
        var restored = await recovery.AdvanceAsync(
            employee.Scope,
            intent.OperationId,
            employee.Target,
            TestCancellationToken);

        // Assert
        Assert.Equal(ScimResumeState.Confirmed, restored.State);
        var link = await employee.Admin.InspectAsync(employee.Scope, "app", employee.User, TestCancellationToken);
        Assert.NotNull(link);
        Assert.False(link.Detached);
    }

    private static EfScimManagementRecovery<Db> CreateRecovery(
        Db db,
        ScimAccountMapping<Db> mapping
    ) => new(CreateStore(db, mapping), [new ScimAccountRecovery<Db>(db, [mapping])]);

    private static async Task AssertLinkedAndEffectiveAsync(
        Db db,
        CustomUser custom
    )
    {
        var link = await custom.Admin.InspectAsync(custom.Scope, "app", custom.User, TestCancellationToken);
        Assert.NotNull(link);
        Assert.Equal(Account, link.Account);
        Assert.True(
            (await db
                .Accounts
                .AsNoTracking()
                .SingleAsync(TestCancellationToken)).Effective);
    }

    /// <summary>
    /// Creates the custom user and a group; the unbound operation writes them under a first generation, so the
    /// second generation that the administration uses finds an unbound transition.
    /// </summary>
    private static async Task<CustomUser> ArrangeCustomUserAsync(
        Db db,
        string operation
    )
    {
        var scope = Hr.WithReferenceCatalog(
            new ScimResourceCatalog([ScimAccountProjectionValues.Employee, ScimIdentityResourceTypes.Group]));

        var host = new Host();
        var store = CreateStore(db);
        if (operation == "unbound")
        {
            store = CreateStore(
                db,
                new ScimAccountMapping<Db>(
                    new ScimAccountPolicy("tenant", "app", 1, "hr", []) { LinkedTenants = ["partner"] },
                    host,
                    TimeProvider.System));
        }

        var input = ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { ScimAccountProjectionValues.Employee.BaseSchema.Id },
                    userName = "custom-account",
                    active = true,
                }),
            ScimAccountProjectionValues.Employee);

        var id = (await store.CreateAsync(scope, ScimAccountProjectionValues.Employee, input, TestCancellationToken))
            .Resource
            .GetProperty("id")
            .GetString()
            ?? throw new InvalidOperationException("The arranged user has no id.");

        var group = (await store.CreateGroupAsync(scope, new ScimGroupCreate("group"), TestCancellationToken)).Id;
        var mapping = new ScimAccountMapping<Db>(
            new ScimAccountPolicy("tenant", "app", 2, "hr", []) { LinkedTenants = ["partner"] },
            host,
            TimeProvider.System);

        host.Automatic = true;

        return new CustomUser(scope, id, group, new ScimAccountAdministration<Db>(CreateStore(db, mapping), [mapping]));
    }

    private static async Task<DetachedEmployee> ArrangeDetachedEmployeeAsync(
        Db db
    )
    {
        var scope = Hr.WithReferenceCatalog(new ScimResourceCatalog([ScimAccountProjectionValues.Employee]));
        var mapping = new ScimAccountMapping<Db>(
            new ScimAccountPolicy("tenant", "app", 1, "hr", []) { LinkedTenants = ["partner"] },
            new Host { Automatic = true },
            TimeProvider.System);

        var store = CreateStore(db, mapping);
        var body = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = new[] { ScimAccountProjectionValues.Employee.BaseSchema.Id },
                userName = "employee",
                active = true,
            });

        var id = (await store.CreateAsync(
                scope,
                ScimAccountProjectionValues.Employee,
                ScimResourceInputValidator.Parse(body, ScimAccountProjectionValues.Employee),
                TestCancellationToken))
            .Resource
            .GetProperty("id")
            .GetString()
            ?? throw new InvalidOperationException("The arranged user has no id.");

        var admin = new ScimAccountAdministration<Db>(store, [mapping]);
        var link = await admin.InspectAsync(scope, "app", id, TestCancellationToken)
            ?? throw new InvalidOperationException("The arranged link is missing.");

        await admin.DetachAsync(scope, "app", id, link.Revision, TestCancellationToken);
        var detached = await admin.InspectAsync(scope, "app", id, TestCancellationToken)
            ?? throw new InvalidOperationException("The detached link is missing.");

        return new DetachedEmployee(
            scope,
            mapping,
            admin,
            id,
            detached,
            ScimAccountRecoveryTargets.ResumeLink("app", id, detached));
    }

    /// <summary>A custom user-based resource and a group in a scope whose catalog names the custom type.</summary>
    private sealed record CustomUser(
        ScimProvisioningScope Scope,
        string User,
        string Group,
        ScimAccountAdministration<Db> Admin
    );

    /// <summary>A detached employee link and the resume target of it.</summary>
    private sealed record DetachedEmployee(
        ScimProvisioningScope Scope,
        ScimAccountMapping<Db> Mapping,
        ScimAccountAdministration<Db> Admin,
        string User,
        ScimAccountLinkState Detached,
        ScimResumeTarget Target
    );
}
