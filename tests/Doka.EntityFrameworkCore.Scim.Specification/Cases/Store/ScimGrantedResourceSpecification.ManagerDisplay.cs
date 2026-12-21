using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimGrantedResourceSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_ManagerDisplayGrantedForTheManager_ReturnsTheManagerDisplayName(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var display = await ManagerDisplay.StartAsync(Server, databaseLevel, efLevel);

        // Act
        var employee = await display.CreateEmployeeAsync(TestCancellationToken);

        // Assert
        Assert.Equal(
            "Supervisor",
            employee
                .Resource
                .GetProperty(EnterpriseSchema)
                .GetProperty("manager")
                .GetProperty("displayName")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_ManagerDisplayTargetVisibleOrHidden_ReturnsDifferentVersions(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var display = await ManagerDisplay.StartAsync(Server, databaseLevel, efLevel);
        await display.CreateEmployeeAsync(TestCancellationToken);

        // Act
        var visible = await display.VersionAsync(display.VisibleTargets, TestCancellationToken);
        var hidden = await display.VersionAsync(display.HiddenTargets, TestCancellationToken);

        // Assert
        Assert.NotEqual(visible, hidden);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_VisibleManagerRenamed_ChangesTheVersion(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var display = await ManagerDisplay.StartAsync(Server, databaseLevel, efLevel);
        await display.CreateEmployeeAsync(TestCancellationToken);
        var before = await display.VersionAsync(display.VisibleTargets, TestCancellationToken);
        await display.RenameManagerAsync(TestCancellationToken);

        // Act
        var after = await display.VersionAsync(display.VisibleTargets, TestCancellationToken);

        // Assert
        Assert.NotEqual(before, after);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_HiddenManagerRenamed_KeepsTheVersion(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var display = await ManagerDisplay.StartAsync(Server, databaseLevel, efLevel);
        await display.CreateEmployeeAsync(TestCancellationToken);
        var before = await display.VersionAsync(display.HiddenTargets, TestCancellationToken);
        await display.RenameManagerAsync(TestCancellationToken);

        // Act
        var after = await display.VersionAsync(display.HiddenTargets, TestCancellationToken);

        // Assert
        Assert.Equal(before, after);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_WithoutManagerDisplayAccess_ReturnsTheManagerWithoutDisplayName(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var display = await ManagerDisplay.StartAsync(Server, databaseLevel, efLevel);
        await display.CreateEmployeeAsync(TestCancellationToken);
        await display.RenameManagerAsync(TestCancellationToken);

        // Act
        var result = await display.Rig.Store.GetAsync(
            display.Scope,
            UserType,
            display.EmployeeId,
            TestCancellationToken);

        // Assert
        AssertManagerWithoutDisplayName(result, display.BossId);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_ManagerDisplayAccessRevokedEarlierInTheChain_ReturnsTheManagerWithoutDisplayName(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var display = await ManagerDisplay.StartAsync(Server, databaseLevel, efLevel);
        await display.CreateEmployeeAsync(TestCancellationToken);
        await display.RenameManagerAsync(TestCancellationToken);
        var revoked = display
            .Granted
            .WithManagerDisplayAccess((_, _, _) => Task.FromResult(false))
            .WithManagerDisplayAccess((_, _, _) => Task.FromResult(true));

        // Act
        var result = await display.Rig.Store.GetAsync(revoked, UserType, display.EmployeeId, TestCancellationToken);

        // Assert
        AssertManagerWithoutDisplayName(result, display.BossId);
    }

    private static void AssertManagerWithoutDisplayName(
        ScimResourceSnapshot? result,
        string bossId
    )
    {
        var manager = Assert
            .IsType<ScimResourceSnapshot>(result)
            .Resource
            .GetProperty(EnterpriseSchema)
            .GetProperty("manager");

        Assert.Equal(
            bossId,
            manager
                .GetProperty("value")
                .GetString());

        Assert.False(manager.TryGetProperty("displayName", out _));
    }

    /// <summary>
    /// A manager named Supervisor and an employee created by a scope that may display exactly that manager; the
    /// search version of the employee depends on whether the manager display is visible.
    /// </summary>
    private sealed class ManagerDisplay : IAsyncDisposable
    {
        private readonly EfScimIdentitySearch<Host> _search;
        private string? _employeeId;

        private ManagerDisplay(
            GrantedStore rig,
            string bossId
        )
        {
            Rig = rig;
            BossId = bossId;
            Granted = Scope.WithManagerDisplayAccess((target, id, _)
                => Task.FromResult(target == UserType && id == bossId));

            VisibleTargets = new ScimManagerDisplayTargets([bossId]);
            _search = new EfScimIdentitySearch<Host>(rig.Db, new ScimUserNamePreparation());
        }

        internal GrantedStore Rig { get; }

        internal ScimProvisioningScope Scope { get; } = new("tenant", "source", "actor");

        /// <summary>Gets the scope that may display the manager of the employee.</summary>
        internal ScimProvisioningScope Granted { get; }

        internal string BossId { get; }

        internal string EmployeeId => _employeeId
            ?? throw new InvalidOperationException("The employee was not created.");

        internal ScimManagerDisplayTargets VisibleTargets { get; }

        internal ScimManagerDisplayTargets HiddenTargets { get; } = new([]);

        public ValueTask DisposeAsync() => Rig.DisposeAsync();

        internal static async Task<ManagerDisplay> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel
        )
        {
            var rig = await GrantedStore.StartAsync(server, databaseLevel, efLevel, TestCancellationToken);
            var boss = await rig.Store.CreateAsync(
                new ScimProvisioningScope("tenant", "source", "actor"),
                UserType,
                ScimResourceInputValidator.Parse(
                    ("""{"schemas":["urn:ietf:params:scim:schemas:core:2.0:"""u8
                        + """User"],"userName":"boss","displayName":"Supervisor"}"""u8).ToArray(),
                    UserType),
                TestCancellationToken);

            return new ManagerDisplay(rig, IdOf(boss));
        }

        internal async Task<ScimResourceSnapshot> CreateEmployeeAsync(
            CancellationToken cancellationToken
        )
        {
            var input = ScimResourceInputValidator.Parse(
                JsonSerializer.SerializeToUtf8Bytes(
                    new Dictionary<string, object>
                    {
                        ["schemas"] = new[] { UserType.BaseSchema.Id, EnterpriseSchema },
                        ["userName"] = "employee",
                        [EnterpriseSchema] = new { manager = new { value = BossId } },
                    }),
                UserType);

            var employee = await Rig.Store.CreateAsync(Granted, UserType, input, cancellationToken);
            _employeeId = IdOf(employee);

            return employee;
        }

        /// <summary>Reads the version the search reports for the employee with the given display targets.</summary>
        internal async Task<string> VersionAsync(
            ScimManagerDisplayTargets targets,
            CancellationToken cancellationToken
        )
        {
            var request = new ScimIdentitySearchRequest(
                Scope,
                UserType,
                null,
                null,
                false,
                1,
                1,
                true,
                null,
                (_, _) => true,
                [EmployeeId],
                CanReadSchema: _ => true,
                VersionVariant: new string('a', 64)) { ManagerDisplayTargets = targets };

            var page = await _search.SearchAsync(request, cancellationToken);
            var snapshots = page.Snapshots ?? throw new InvalidOperationException("The search returned no page.");

            return snapshots
                    .Single()
                    .Resource
                    .GetProperty("meta")
                    .GetProperty("version")
                    .GetString()
                ?? throw new InvalidOperationException("The employee has no version.");
        }

        internal Task<ScimResourceSnapshot> RenameManagerAsync(
            CancellationToken cancellationToken
        )
        {
            var rename = ScimPatchParser.Parse(
                ("""{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""u8
                    + """{"op":"replace","path":"displayName","value":"New Manager"}]}"""u8).ToArray(),
                UserType);

            return Rig.Store.PatchAsync(Scope, UserType, BossId, rename, null, cancellationToken);
        }
    }
}
