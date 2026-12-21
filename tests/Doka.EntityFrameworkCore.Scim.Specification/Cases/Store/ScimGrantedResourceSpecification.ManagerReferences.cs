using Doka.Scim.Protocol.Bulk;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimGrantedResourceSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_ManagerReferenceUnderAnotherServiceBase_IsRejectedWith400(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var references = await ManagerReferences.StartAsync(Server, databaseLevel, efLevel);

        // Act
        var error = await Record.ExceptionAsync(() => references.Rig.Store.CreateAsync(
            references.Scope,
            UserType,
            ManagerReferences.Employee("https://foreign.example/customer/v2/Users/A%2FB"),
            TestCancellationToken));

        // Assert
        Assert.Equal(
            400,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_EncodedLocalManagerReference_IndexesTheDecodedTargetKey(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var references = await ManagerReferences.StartAsync(Server, databaseLevel, efLevel);
        await references.CreateManagerAsync(TestCancellationToken);

        // Act
        await references.CreateEmployeeAsync(TestCancellationToken);

        // Assert
        Assert.Equal(references.ManagerKey, await references.ReadTargetKeyAsync(TestCancellationToken));
    }

    /// <summary>
    /// A manager whose id holds an encoded slash and an employee that references it relative to the service base.
    /// </summary>
    private sealed class ManagerReferences : IAsyncDisposable
    {
        private ManagerReferences(
            GrantedStore rig
        )
        {
            Rig = rig;
            ManagerKey = ScimIdentityReservation.KeyFor(Scope.TenantId, Scope.SourceId, "A/B%2F");
        }

        internal GrantedStore Rig { get; }

        internal ScimProvisioningScope Scope { get; } = new(
            "tenant",
            "source",
            "actor",
            serviceBase: new Uri("https://example.test/customer/v2/"));

        internal string ManagerKey { get; }

        public ValueTask DisposeAsync() => Rig.DisposeAsync();

        internal static async Task<ManagerReferences> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel
        ) => new(await GrantedStore.StartAsync(server, databaseLevel, efLevel, TestCancellationToken));

        internal static ScimResourceInput Employee(
            string reference
        ) => ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new Dictionary<string, object>
                {
                    ["schemas"] = new[] { UserType.BaseSchema.Id, EnterpriseSchema },
                    ["userName"] = "employee",
                    [EnterpriseSchema] = new { manager = new Dictionary<string, string> { ["$ref"] = reference } },
                }),
            UserType);

        internal Task<IReadOnlyList<ScimResourceSnapshot>> CreateManagerAsync(
            CancellationToken cancellationToken
        )
        {
            var manager = ScimResourceInputValidator.Parse(
                ("""{"schemas":"""u8
                    + """["urn:ietf:params:scim:schemas:core:2.0:"""u8
                    + """User"],"userName":"boss","displayName":"Team"}"""u8).ToArray(),
                UserType);

            return Rig.Store.CreateCycleAsync(
                [new ScimBulkCreate("A/B%2F", Scope, UserType, manager)],
                cancellationToken);
        }

        internal async Task CreateEmployeeAsync(
            CancellationToken cancellationToken
        ) => await Rig.Store.CreateAsync(Scope, UserType, Employee("Users/A%2FB%252F"), cancellationToken);

        internal Task<string?> ReadTargetKeyAsync(
            CancellationToken cancellationToken
        ) => Rig
            .ManagerRows("manager.$ref")
            .Select(row => row.ManagerTargetKey)
            .SingleAsync(cancellationToken);
    }
}
