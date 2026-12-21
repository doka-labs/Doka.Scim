using Doka.Scim.Protocol.Bulk;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimGrantedResourceSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_ManagerValueDifferingOnlyInCase_IndexesTheExactUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var values = await ManagerValues.StartAsync(Server, databaseLevel, efLevel);

        // Act
        await values.CreateEmployeeAsync(TestCancellationToken);

        // Assert
        Assert.Equal(values.Chief, await values.ReadTargetKeyAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines("chief", 1L)]
    [DatabaseLines("deputy", 0L)]
    public async Task SearchAsync_IndexedManagerValue_FindsOnlyTheDisplayNameOfTheExactUser(
        int databaseLevel,
        int efLevel,
        string label,
        long expected
    )
    {
        // Arrange
        await using var values = await ManagerValues.StartAsync(Server, databaseLevel, efLevel);
        await values.CreateEmployeeAsync(TestCancellationToken);

        // Act
        var found = await values.CountAsync(label, TestCancellationToken);

        // Assert
        Assert.Equal(expected, found);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_ManagerValueOfTheOtherCase_IndexesTheOtherUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var values = await ManagerValues.StartAsync(Server, databaseLevel, efLevel);
        await values.CreateEmployeeAsync(TestCancellationToken);

        // Act
        await values.ReplaceWithDeputyAsync(TestCancellationToken);

        // Assert
        Assert.Equal(values.Deputy, await values.ReadTargetKeyAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines("chief", 0L)]
    [DatabaseLines("deputy", 1L)]
    public async Task SearchAsync_ManagerReplacedByTheOtherCase_FindsOnlyTheDisplayNameOfTheNewManager(
        int databaseLevel,
        int efLevel,
        string label,
        long expected
    )
    {
        // Arrange
        await using var values = await ManagerValues.StartAsync(Server, databaseLevel, efLevel);
        await values.CreateEmployeeAsync(TestCancellationToken);
        await values.ReplaceWithDeputyAsync(TestCancellationToken);

        // Act
        var found = await values.CountAsync(label, TestCancellationToken);

        // Assert
        Assert.Equal(expected, found);
    }

    /// <summary>
    /// Two managers whose ids differ only in case, chief with the id Boss and deputy with the id boss, and an
    /// employee whose manager value names one of them.
    /// </summary>
    private sealed class ManagerValues : IAsyncDisposable
    {
        private readonly EfScimIdentitySearch<Host> _search;
        private string? _employeeId;

        private ManagerValues(
            GrantedStore rig
        )
        {
            Rig = rig;
            Chief = ScimIdentityReservation.KeyFor(Scope.TenantId, Scope.SourceId, "Boss");
            Deputy = ScimIdentityReservation.KeyFor(Scope.TenantId, Scope.SourceId, "boss");
            _search = new EfScimIdentitySearch<Host>(rig.Db, rig.Names);
        }

        private GrantedStore Rig { get; }

        private ScimProvisioningScope Scope { get; } = new(
            "tenant",
            "source",
            "admin",
            serviceBase: new Uri("https://example.test/"));

        /// <summary>Gets the stored target key of the manager with the id Boss.</summary>
        internal string Chief { get; }

        /// <summary>Gets the stored target key of the manager with the id boss.</summary>
        internal string Deputy { get; }

        private string EmployeeId
            => _employeeId ?? throw new InvalidOperationException("The employee was not created.");

        public ValueTask DisposeAsync() => Rig.DisposeAsync();

        internal static async Task<ManagerValues> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel
        )
        {
            var values = new ManagerValues(
                await GrantedStore.StartAsync(server, databaseLevel, efLevel, TestCancellationToken));

            await values.Rig.Store.CreateCycleAsync(
                [
                    new ScimBulkCreate("Boss", values.Scope, UserType, Supervisor("chief")),
                    new ScimBulkCreate("boss", values.Scope, UserType, Supervisor("deputy")),
                ],
                TestCancellationToken);

            return values;
        }

        internal async Task CreateEmployeeAsync(
            CancellationToken cancellationToken
        ) => _employeeId = IdOf(await Rig.Store.CreateAsync(Scope, UserType, Employee("Boss"), cancellationToken));

        internal Task<ScimResourceSnapshot> ReplaceWithDeputyAsync(
            CancellationToken cancellationToken
        ) => Rig.Store.ReplaceAsync(Scope, UserType, EmployeeId, Employee("boss"), null, cancellationToken);

        internal Task<string?> ReadTargetKeyAsync(
            CancellationToken cancellationToken
        ) => Rig
            .ManagerRows("manager.value")
            .Select(row => row.ManagerTargetKey)
            .SingleAsync(cancellationToken);

        /// <summary>Counts the users whose manager display name equals the label.</summary>
        internal async Task<long?> CountAsync(
            string label,
            CancellationToken cancellationToken
        )
        {
            var expression = EnterpriseSchema + ":manager.displayName eq " + JsonSerializer.Serialize(label);
            if (!ScimFilterParser.TryParse(expression, out var filter, out _))
            {
                throw new InvalidOperationException("The manager display filter does not parse.");
            }

            var request = new ScimIdentitySearchRequest(
                Scope,
                UserType,
                filter,
                null,
                false,
                1,
                0,
                true,
                null,
                (_, _) => true,
                null,
                CanReadSchema: _ => true) { ManagerDisplayTargets = new ScimManagerDisplayTargets(null) };

            return (await _search.SearchAsync(request, cancellationToken)).TotalResults;
        }

        private static ScimResourceInput Supervisor(
            string login
        ) => ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { UserType.BaseSchema.Id },
                    userName = login,
                    displayName = login,
                }),
            UserType);

        private static ScimResourceInput Employee(
            string supervisor
        ) => ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new Dictionary<string, object>
                {
                    ["schemas"] = new[] { UserType.BaseSchema.Id, EnterpriseSchema },
                    ["userName"] = "employee",
                    [EnterpriseSchema] = new { manager = new { value = supervisor } },
                }),
            UserType);
    }
}
