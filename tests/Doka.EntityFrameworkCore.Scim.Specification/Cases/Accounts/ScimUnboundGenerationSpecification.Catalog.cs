using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimUnboundGenerationSpecification<TServer>
{
    [Theory]
    [DatabaseLines(false, 0)]
    [DatabaseLines(true, 1)]
    public async Task PendingActivationAsync_EmployeeCollection_IsListedOnlyThroughTheSourceCatalog(
        int databaseLevel,
        int efLevel,
        bool employeeCatalog,
        int expected
    )
    {
        // Arrange
        await using var staff = await EmployeeCatalog.StartAsync(Server, databaseLevel, efLevel);

        // Act
        var pending = await staff.Admin.PendingActivationAsync(
            employeeCatalog
                ? ScimUnboundGenerationValues.EmployeeCatalog.Scope
                : ScimUnboundGenerationValues.EmployeeCatalog.StandardScope,
            "app",
            1,
            TestCancellationToken);

        // Assert
        Assert.Equal(expected, pending.Count);
        Assert.All(pending, candidate => Assert.Equal(staff.EmployeeId, candidate.UserId));
    }

    [Theory]
    [DatabaseLines]
    public async Task LinkAsync_ActivatedEmployeeThroughItsCatalog_BindsTheIdentity(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var staff = await EmployeeCatalog.StartAsync(Server, databaseLevel, efLevel);
        await staff.ArrangeAsync(EmployeeStage.Activated);
        var activated = await staff.InspectAsync();

        // Act
        await staff.Admin.LinkAsync(
            ScimUnboundGenerationValues.EmployeeCatalog.Scope,
            "app",
            staff.EmployeeId,
            ScimUnboundGenerationValues.EmployeeCatalog.Identity,
            activated.Revision,
            TestCancellationToken);

        // Assert
        Assert.Equal(ScimUnboundGenerationValues.EmployeeCatalog.Identity, (await staff.InspectAsync()).Account);
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_ResumeFromTheStandardCatalog_Returns403AndKeepsTheDetachedLink(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var staff = await EmployeeCatalog.StartAsync(Server, databaseLevel, efLevel);
        await staff.ArrangeAsync(EmployeeStage.Accepted);

        // Act
        var error = await Record.ExceptionAsync(()
            => staff.AdvanceAsync(ScimUnboundGenerationValues.EmployeeCatalog.StandardScope));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Equal(staff.Detached, await staff.InspectAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_ResumeFromTheEmployeeCatalog_ConfirmsTheRestoredLink(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var staff = await EmployeeCatalog.StartAsync(Server, databaseLevel, efLevel);
        await staff.ArrangeAsync(EmployeeStage.RefusedFromStandard);

        // Act
        var resumed = await staff.AdvanceAsync(ScimUnboundGenerationValues.EmployeeCatalog.Scope);

        // Assert
        Assert.Equal(ScimResumeState.Confirmed, resumed.State);
    }

    private enum EmployeeStage
    {
        Created,
        Activated,
        Linked,
        Detached,
        Accepted,
        RefusedFromStandard,
    }

    /// <summary>
    /// An employee created through the Employee collection of the staff source; the account policy never matches an
    /// account on its own, so the employee is linked and restored explicitly.
    /// </summary>
    private sealed class EmployeeCatalog : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;
        private readonly Db _db;
        private readonly ScimAccountMapping<Db> _mapping;
        private readonly EfScimStore<Db> _plain;
        private ScimResumeIntent? _intent;
        private EfScimManagementRecovery<Db>? _recovery;
        private EmployeeStage _stage = EmployeeStage.Created;
        private ScimResumeTarget? _target;

        private EmployeeCatalog(
            ScimTestDatabase database
        )
        {
            _database = database;
            _db = new Db(LinkOptions(database));
            _plain = new EfScimStore<Db>(_db, new ScimUserNamePreparation(), TimeProvider.System, []);
            _mapping = new ScimAccountMapping<Db>(
                new ScimAccountPolicy("tenant", "app", 1, null, []) { LinkedTenants = ["partner"] },
                new Unmatched(),
                TimeProvider.System);

            Admin = new ScimAccountAdministration<Db>(_plain, [_mapping]);
        }

        internal ScimAccountAdministration<Db> Admin { get; }

        internal string EmployeeId { get; private set; } = string.Empty;

        internal ScimAccountLinkState? Detached { get; private set; }

        public async ValueTask DisposeAsync()
        {
            await _db.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<EmployeeCatalog> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel
        )
        {
            var staff = new EmployeeCatalog(await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken));
            await staff
                ._db
                .GetService<IRelationalDatabaseCreator>()
                .CreateTablesAsync(TestCancellationToken);

            var data = ScimResourceInputValidator.Parse(
                JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        schemas = new[] { ScimUnboundGenerationValues.EmployeeCatalog.Employee.BaseSchema.Id },
                        userName = "staff-member",
                    }),
                ScimUnboundGenerationValues.EmployeeCatalog.Employee);

            staff.EmployeeId = (await staff._plain.CreateAsync(
                    ScimUnboundGenerationValues.EmployeeCatalog.Scope,
                    ScimUnboundGenerationValues.EmployeeCatalog.Employee,
                    data,
                    TestCancellationToken))
                .Resource
                .GetProperty("id")
                .GetString()
                ?? throw new InvalidOperationException("The employee has no id.");

            return staff;
        }

        /// <summary>Moves the employee through every stage up to and including the given one.</summary>
        internal async Task ArrangeAsync(
            EmployeeStage reached
        )
        {
            while (_stage < reached)
            {
                _stage++;
                await EnterAsync(_stage);
            }
        }

        internal async Task<ScimAccountLinkState> InspectAsync() => await Admin.InspectAsync(
                ScimUnboundGenerationValues.EmployeeCatalog.Scope,
                "app",
                EmployeeId,
                TestCancellationToken)
            ?? throw new InvalidOperationException("The employee has no link.");

        internal Task<ScimResumeProgress> AdvanceAsync(
            ScimProvisioningScope scope
        ) => (_recovery ?? throw new InvalidOperationException("No resume intent was accepted.")).AdvanceAsync(
            scope,
            (_intent ?? throw new InvalidOperationException("No resume intent was accepted.")).OperationId,
            _target ?? throw new InvalidOperationException("No resume target exists."),
            TestCancellationToken);

        // WHY: Linking needs the activation, the detach needs the link, and the resume needs the detached link it
        // restores; each stage starts from the state of the one before.
        private async Task EnterAsync(
            EmployeeStage stage
        )
        {
            switch (stage)
            {
                case EmployeeStage.Activated:
                    var pending = (await Admin.PendingActivationAsync(
                        ScimUnboundGenerationValues.EmployeeCatalog.Scope,
                        "app",
                        1,
                        TestCancellationToken)).Single();

                    await Admin.ActivateAsync(
                        ScimUnboundGenerationValues.EmployeeCatalog.Scope,
                        pending,
                        TestCancellationToken);

                    break;
                case EmployeeStage.Linked:
                    await Admin.LinkAsync(
                        ScimUnboundGenerationValues.EmployeeCatalog.Scope,
                        "app",
                        EmployeeId,
                        ScimUnboundGenerationValues.EmployeeCatalog.Identity,
                        (await InspectAsync()).Revision,
                        TestCancellationToken);

                    break;
                case EmployeeStage.Detached:
                    await Admin.DetachAsync(
                        ScimUnboundGenerationValues.EmployeeCatalog.Scope,
                        "app",
                        EmployeeId,
                        (await InspectAsync()).Revision,
                        TestCancellationToken);

                    Detached = await InspectAsync();
                    break;
                case EmployeeStage.Accepted:
                    _target = ScimAccountRecoveryTargets.ResumeLink("app", EmployeeId, await InspectAsync());
                    _intent = new ScimResumeIntent(Guid.NewGuid(), "restore-link", [_target]);
                    _recovery = new EfScimManagementRecovery<Db>(
                        _plain,
                        [new ScimAccountRecovery<Db>(_db, [_mapping])]);

                    await _recovery.AcceptAsync(
                        ScimUnboundGenerationValues.EmployeeCatalog.Scope,
                        _intent,
                        TestCancellationToken);

                    break;
                case EmployeeStage.RefusedFromStandard:
                    _ = await Record.ExceptionAsync(()
                        => AdvanceAsync(ScimUnboundGenerationValues.EmployeeCatalog.StandardScope));

                    break;
                case EmployeeStage.Created:
                default:
                    throw new InvalidOperationException("The stage has no transition.");
            }
        }
    }
}
