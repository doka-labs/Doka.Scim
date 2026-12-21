using Doka.Scim.Protocol.Mapping;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimSharedTransactionSpecification<TServer>
{
    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task CreateAsync_EmployeeOfAnotherCollectionEndpoint_ResolvesNoProfileTarget(
        int databaseLevel,
        int efLevel,
        bool shared
    )
    {
        // Arrange
        List<string> resolved = [];
        await using var rig = await StartResolverAsync(databaseLevel, efLevel, shared, resolved);

        // Act
        await CreateEmployeeAsync(rig, "directory-a", "/employees", "unmapped");

        // Assert
        Assert.Empty(resolved);
        Assert.Empty(await rig.ReadAccountsAsync());
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task CreateAsync_EmployeeOfTheRegisteredCollection_ResolvesAndProjectsOnlyThatEmployee(
        int databaseLevel,
        int efLevel,
        bool shared
    )
    {
        // Arrange
        List<string> resolved = [];
        await using var rig = await StartResolverAsync(databaseLevel, efLevel, shared, resolved);
        await CreateEmployeeAsync(rig, "directory-a", "/employees", "unmapped");

        // Act
        var selected = await CreateEmployeeAsync(rig, "directory-b", "/Employees", "mapped");

        // Assert
        Assert.Equal(selected, Assert.Single(resolved));
        var saved = Assert.Single(await rig.ReadAccountsAsync());
        Assert.Equal((selected, "mapped"), (saved.Subject, saved.Login));
    }

    [Theory]
    [DatabaseLines(true, false)]
    [DatabaseLines(false, true)]
    public async Task CreateAsync_MappingCommitsItselfOrALaterMappingFails_ThrowsAndStagesNothing(
        int databaseLevel,
        int efLevel,
        bool attemptCommit,
        bool laterFailure
    )
    {
        // Arrange
        await using var rig = await StagingRig.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new Behavior(attemptCommit, laterFailure),
            withProfile: true);

        // Act
        var error = await Record.ExceptionAsync(rig.CreateAliceAsync);

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Empty(await rig.ReadAccountsAsync());
        Assert.Empty(
            await rig
                .Primary
                .Set<ScimUser>()
                .AsNoTracking()
                .ToArrayAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_SecondContextStaging_CommitsTheAccountAndItsProfileWithTheStoreTransaction(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await StagingRig.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new Behavior(false, false),
            withProfile: true);

        // Act
        var created = await rig.CreateAliceAsync();

        // Assert
        var account = Assert.Single(await rig.ReadAccountsAsync());
        Assert.Equal((IdOf(created), "Alice"), (account.Subject, account.Login));
        Assert.Single(
            await rig
                .Primary
                .Set<ScimUser>()
                .AsNoTracking()
                .ToArrayAsync(TestCancellationToken));
    }

    /// <summary>Starts a host whose employee profile is registered for the /Employees collection only.</summary>
    private Task<ProfileRig> StartResolverAsync(
        int databaseLevel,
        int efLevel,
        bool shared,
        List<string> resolved
    )
    {
        var user = ScimIdentityResourceTypes.User;
        var mapped = new ScimResourceTypeDefinition("Employee", "/Employees", user.BaseSchema, user.Extensions);
        var projection = new ScimProfileMap<Account>(mapped, "employee-profile", "1")
            .Text("userName", account => account.Login)
            .Compile();

        return ProfileRig.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            shared,
            projection,
            (context, _, id, _) =>
            {
                resolved.Add(id);
                var account = new Account { Subject = id };
                context.Accounts.Add(account);

                return Task.FromResult<ScimProfileTarget<Account>?>(new ScimProfileTarget<Account>(account, _ => true));
            });
    }

    private static async Task<string> CreateEmployeeAsync(
        ProfileRig rig,
        string source,
        string endpoint,
        string login
    )
    {
        var user = ScimIdentityResourceTypes.User;
        var type = new ScimResourceTypeDefinition("Employee", endpoint, user.BaseSchema, user.Extensions);
        var input = ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { user.BaseSchema.Id },
                    userName = login,
                }),
            type);

        return IdOf(
            await rig.Writer.CreateAsync(
                new ScimProvisioningScope("tenant", source, "admin"),
                type,
                input,
                TestCancellationToken));
    }
}
