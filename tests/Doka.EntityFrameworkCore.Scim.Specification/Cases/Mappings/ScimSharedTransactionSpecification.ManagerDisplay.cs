using Doka.Scim.Protocol.Mapping;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimSharedTransactionSpecification<TServer>
{
    [Theory]
    [DatabaseLines(false, "allowed", "First Manager")]
    [DatabaseLines(true, "allowed", "First Manager")]
    [DatabaseLines(false, "denied", "local")]
    [DatabaseLines(true, "denied", "local")]
    [DatabaseLines(false, "unowned", "local")]
    [DatabaseLines(true, "unowned", "local")]
    [DatabaseLines(false, "unconfigured", "local")]
    [DatabaseLines(true, "unconfigured", "local")]
    public async Task CreateAsync_EmployeeWithAManager_ProjectsTheManagerNameOnlyWhenAnOwnedFieldIsGranted(
        int databaseLevel,
        int efLevel,
        bool shared,
        string mode,
        string expected
    )
    {
        // Arrange
        await using var display = await ManagerDisplay.StartAsync(Server, databaseLevel, efLevel, shared, mode);

        // Act
        await display.CreateEmployeeAsync();

        // Assert
        Assert.Equal(expected, await display.ReadLoginAsync());
    }

    [Theory]
    [DatabaseLines(false, "allowed", "Renamed Manager")]
    [DatabaseLines(true, "allowed", "Renamed Manager")]
    [DatabaseLines(false, "denied", "local")]
    [DatabaseLines(true, "denied", "local")]
    [DatabaseLines(false, "unowned", "local")]
    [DatabaseLines(true, "unowned", "local")]
    [DatabaseLines(false, "unconfigured", "local")]
    [DatabaseLines(true, "unconfigured", "local")]
    public async Task PatchAsync_NextEmployeeWriteAfterTheManagerRenamed_ReevaluatesTheManagerName(
        int databaseLevel,
        int efLevel,
        bool shared,
        string mode,
        string expected
    )
    {
        // Arrange
        await using var display = await ManagerDisplay.StartAsync(Server, databaseLevel, efLevel, shared, mode);
        await display.CreateEmployeeAsync();
        await display.RenameSupervisorAsync();

        // Act
        await display.DeactivateEmployeeAsync();

        // Assert
        Assert.Equal(expected, await display.ReadLoginAsync());
    }

    [Theory]
    [DatabaseLines(false, "allowed")]
    [DatabaseLines(true, "allowed")]
    [DatabaseLines(false, "denied")]
    [DatabaseLines(true, "denied")]
    public async Task PatchAsync_OwnedManagerField_AsksTheGrantForTheEmployeeAndItsManagerOnly(
        int databaseLevel,
        int efLevel,
        bool shared,
        string mode
    )
    {
        // Arrange
        await using var display = await ManagerDisplay.StartAsync(Server, databaseLevel, efLevel, shared, mode);
        await display.CreateEmployeeAsync();
        await display.RenameSupervisorAsync();

        // Act
        await display.DeactivateEmployeeAsync();

        // Assert
        Assert.NotEmpty(display.Grant.Checks);
        Assert.All(
            display.Grant.Checks,
            check => Assert.Equal(
                (display.Employee, display.Supervisor, "tenant", "actor", "hr", "User"),
                (check.EmployeeId, check.ManagerId, check.Actor.TenantId, check.Actor.ActorId, check.SourceId,
                    check.ManagerType)));
    }

    [Theory]
    [DatabaseLines(false, "allowed")]
    [DatabaseLines(true, "allowed")]
    [DatabaseLines(false, "denied")]
    [DatabaseLines(true, "denied")]
    public async Task PatchAsync_OwnedManagerField_NamesTheProfileMappingAsARecipientWithoutATarget(
        int databaseLevel,
        int efLevel,
        bool shared,
        string mode
    )
    {
        // Arrange
        await using var display = await ManagerDisplay.StartAsync(Server, databaseLevel, efLevel, shared, mode);
        await display.CreateEmployeeAsync();
        await display.RenameSupervisorAsync();

        // Act
        await display.DeactivateEmployeeAsync();

        // Assert
        Assert.NotEmpty(display.Grant.Checks);
        Assert.All(
            display.Grant.Checks,
            check => Assert.Equal(
                ("employee-manager", "1", null, null, null),
                (check.Recipient.MappingId, check.Recipient.MappingGeneration, check.Recipient.Target,
                    check.Recipient.TargetGeneration, check.Recipient.Account)));
    }

    [Theory]
    [DatabaseLines(false, "unowned")]
    [DatabaseLines(true, "unowned")]
    [DatabaseLines(false, "unconfigured")]
    [DatabaseLines(true, "unconfigured")]
    public async Task PatchAsync_UnownedOrUnconfiguredManagerField_NeverAsksTheGrant(
        int databaseLevel,
        int efLevel,
        bool shared,
        string mode
    )
    {
        // Arrange
        await using var display = await ManagerDisplay.StartAsync(Server, databaseLevel, efLevel, shared, mode);
        await display.CreateEmployeeAsync();
        await display.RenameSupervisorAsync();

        // Act
        await display.DeactivateEmployeeAsync();

        // Assert
        Assert.Empty(display.Grant.Checks);
    }

    /// <summary>One manager display check the profile mapping asked the grant for.</summary>
    private sealed record ManagerCheck(
        ScimProvisioningScope Actor,
        ScimProfileManagerRecipient Recipient,
        string SourceId,
        string EmployeeId,
        string ManagerType,
        string ManagerId
    );

    private sealed class EmployeeManagerGrant : IScimProfileManagerAccess
    {
        private readonly bool _allowed;

        public EmployeeManagerGrant(
            bool allowed
        )
        {
            _allowed = allowed;
        }

        internal List<ManagerCheck> Checks { get; } = [];

        public Task<bool> CanReadAsync(
            ScimProvisioningScope actor,
            ScimProfileManagerRecipient recipient,
            string sourceId,
            string employeeId,
            ScimResourceTypeDefinition managerType,
            string managerId,
            CancellationToken cancellationToken
        )
        {
            Checks.Add(new ManagerCheck(actor, recipient, sourceId, employeeId, managerType.Name, managerId));
            return Task.FromResult(_allowed);
        }
    }

    /// <summary>
    /// A supervisor and an employee of the HR source whose account login carries the manager display name; the mode
    /// decides whether the grant allows it, denies it, does not own the field, or is not configured at all.
    /// </summary>
    private sealed class ManagerDisplay : IAsyncDisposable
    {
        private ProfileRig? _rig;

        private ManagerDisplay(
            string mode
        )
        {
            Grant = new EmployeeManagerGrant(mode == "allowed");
        }

        internal EmployeeManagerGrant Grant { get; }

        internal string? Supervisor { get; private set; }

        internal string Employee { get; private set; } = string.Empty;

        private ProfileRig Rig => _rig ?? throw new InvalidOperationException("The host has not started.");

        public async ValueTask DisposeAsync()
        {
            if (_rig is not null)
            {
                await _rig.DisposeAsync();
            }
        }

        internal static async Task<ManagerDisplay> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            bool shared,
            string mode
        )
        {
            var display = new ManagerDisplay(mode);
            display._rig = await ProfileRig.StartAsync(
                server,
                databaseLevel,
                efLevel,
                shared,
                new ScimProfileMap<Account>(ScimIdentityResourceTypes.User, "employee-manager", "1")
                    .Text(ScimIdentitySchemas.EnterpriseUser.Id + ":manager.displayName", row => row.Login)
                    .Compile(),
                (context, _, id, callbackCancellationToken) => display.ResolveAsync(
                    context,
                    id,
                    mode,
                    callbackCancellationToken),
                services =>
                {
                    if (mode != "unconfigured")
                    {
                        services.AddSingleton<IScimProfileManagerAccess>(display.Grant);
                    }
                });

            var supervisor = ScimResourceInputValidator.Parse(
                JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        schemas = new[] { ScimIdentityResourceTypes.User.BaseSchema.Id },
                        userName = "supervisor",
                        displayName = "First Manager",
                    }),
                ScimIdentityResourceTypes.User);

            display.Supervisor = IdOf(
                await display.Rig.Writer.CreateAsync(
                    ScimSharedTransactionValues.ManagerDisplay.Source,
                    ScimIdentityResourceTypes.User,
                    supervisor,
                    TestCancellationToken));

            return display;
        }

        /// <summary>Creates the employee with a client supplied manager name that the projection must ignore.</summary>
        internal async Task CreateEmployeeAsync()
        {
            var enterprise = ScimIdentitySchemas.EnterpriseUser.Id;
            var input = ScimResourceInputValidator.Parse(
                JsonSerializer.SerializeToUtf8Bytes(
                    new Dictionary<string, object>
                    {
                        ["schemas"] = new[] { ScimIdentityResourceTypes.User.BaseSchema.Id, enterprise },
                        ["userName"] = "employee",
                        [enterprise] = new
                        {
                            manager = new
                            {
                                value = Supervisor,
                                displayName = "client-supplied",
                            },
                        },
                    }),
                ScimIdentityResourceTypes.User);

            Employee = IdOf(
                await Rig.Writer.CreateAsync(
                    ScimSharedTransactionValues.ManagerDisplay.Source,
                    ScimIdentityResourceTypes.User,
                    input,
                    TestCancellationToken));
        }

        // WHY: The UTF-8 literal stays an explicit materialization instead of a spread.
        // ReSharper disable UseCollectionExpression
        internal Task<ScimResourceSnapshot> RenameSupervisorAsync() => PatchAsync(
            Supervisor ?? throw new InvalidOperationException("The supervisor does not exist."),
            """
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
                 "Operations":[{"op":"replace","path":"displayName","value":"Renamed Manager"}]}
                """u8.ToArray());

        // ReSharper restore UseCollectionExpression

        // WHY: The UTF-8 literal stays an explicit materialization instead of a spread.
        // ReSharper disable UseCollectionExpression
        internal Task<ScimResourceSnapshot> DeactivateEmployeeAsync() => PatchAsync(
            Employee,
            """
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
                 "Operations":[{"op":"replace","path":"active","value":false}]}
                """u8.ToArray());

        // ReSharper restore UseCollectionExpression

        internal Task<string?> ReadLoginAsync() => Rig
            .Context
            .Accounts
            .AsNoTracking()
            .Where(row => row.Subject == Employee)
            .Select(row => row.Login)
            .SingleAsync(TestCancellationToken);

        private Task<ScimResourceSnapshot> PatchAsync(
            string id,
            byte[] body
        ) => Rig.Writer.PatchAsync(
            ScimSharedTransactionValues.ManagerDisplay.Source,
            ScimIdentityResourceTypes.User,
            id,
            ScimPatchParser.Parse(body, ScimIdentityResourceTypes.User),
            null,
            TestCancellationToken);

        /// <summary>
        /// Resolves an account with the local login for every user but the supervisor; the login field is owned
        /// unless the mode says otherwise.
        /// </summary>
        private async Task<ScimProfileTarget<Account>?> ResolveAsync(
            Target context,
            string id,
            string mode,
            CancellationToken cancellationToken
        )
        {
            if (Supervisor is null
                || Supervisor == id)
            {
                return null;
            }

            var account = await context
                .Accounts
                .AsTracking()
                .SingleOrDefaultAsync(row => row.Subject == id, cancellationToken);

            if (account is null)
            {
                account = new Account
                {
                    Subject = id,
                    Login = "local",
                };

                context.Accounts.Add(account);
            }

            return new ScimProfileTarget<Account>(account, name => name == nameof(Account.Login) && mode != "unowned");
        }
    }
}
