using Doka.Scim.Protocol.Importing;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     An extra source whose file names the id of a manager without its <c>$ref</c>: the stored <c>$ref</c> survives
///     the same id and is dropped with a changed or cleared one.
/// </summary>
public abstract partial class ScimFileChannelSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ExtraSourceChangesTheManagerId_DropsTheStoredReference(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var (id, first, second) = await CreateManagedUserAsync(lab, cancellationToken);

        // Act
        var same = await RunBossAsync(lab, first, ScimSourceSyncMode.Changes, cancellationToken);
        var kept = await ManagerAsync(lab, id, cancellationToken);
        var changed = await RunBossAsync(lab, second, ScimSourceSyncMode.Changes, cancellationToken);
        var final = await ManagerAsync(lab, id, cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Unchanged)], Rows(same));
        Assert.Contains("../Users/" + first, kept, StringComparison.Ordinal);
        Assert.Equal([(1L, ScimSourceSyncOutcome.Updated)], Rows(changed));
        Assert.Equal($$"""{"value":"{{second}}"}""", final);
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ExtraSourceNoLongerListsTheUser_ClearsTheManagerWithItsReference(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var (id, first, _) = await CreateManagedUserAsync(lab, cancellationToken);

        // WHY: Resending the stored id makes the extra channel its origin, so the complete run may clear it.
        await RunBossAsync(lab, first, ScimSourceSyncMode.Changes, cancellationToken);

        // Act
        var report = await lab.RunAsync(Boss(), Snapshot([]), ScimSourceSyncMode.Complete, cancellationToken);

        // Assert
        Assert.Equal([(ScimSourceSyncKind.User, ScimSourceSyncOutcome.Cleared)], Removals(report));
        Assert.Null(await ManagerAsync(lab, id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ExtraSourceMayNotWriteTheReference_ReportsDeniedAndKeepsTheManager(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var (id, _, second) = await CreateManagedUserAsync(lab, cancellationToken);
        var before = await ManagerAsync(lab, id, cancellationToken);
        lab.CanWriteField = (_, field) => field != "manager.$ref";

        // Act
        var report = await RunBossAsync(lab, second, ScimSourceSyncMode.Changes, cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Denied)], Rows(report));
        Assert.Equal(before, await ManagerAsync(lab, id, cancellationToken));
    }

    private static ScimFileChannel Boss() => new(
        ScimFileLab.ExtraChannel,
        new ScimFileResource(
            new ScimImportMap(
                ScimFileLab.UserType,
                [
                    new ScimImportField(
                        ["boss"],
                        new ScimFilterPath(ScimIdentitySchemas.EnterpriseUser.Id, "manager", "value")),
                ]),
            ["number"]),
        ScimSourceRemoval.Deactivate);

    private static Task<ScimSourceSyncReport> RunBossAsync(
        ScimFileLab lab,
        string boss,
        ScimSourceSyncMode mode,
        CancellationToken cancellationToken
    ) => lab.RunAsync(
        Boss(),
        Snapshot(
        [
            new ScimSourceRow(
                1,
                JsonSerializer.SerializeToElement(
                    new
                    {
                        number = "e-1",
                        boss,
                    })),
        ]),
        mode,
        cancellationToken);

    /// <summary>Creates two managers and a User whose manager the first one is, by value and <c>$ref</c>.</summary>
    private static async Task<(string Id, string First, string Second)> CreateManagedUserAsync(
        ScimFileLab lab,
        CancellationToken cancellationToken
    )
    {
        var first = await lab.CreateUserAsync(ScimUser("bea", null, null), cancellationToken);
        var second = await lab.CreateUserAsync(ScimUser("cara", null, null), cancellationToken);
        var id = await lab.CreateUserAsync(
            $$"""
            {"schemas":["{{ScimIdentitySchemas.User.Id}}","{{ScimIdentitySchemas.EnterpriseUser.Id}}"],
            "userName":"anna","externalId":"e-1","{{ScimIdentitySchemas.EnterpriseUser.Id}}":{"manager":
            {"value":"{{first}}","$ref":"../Users/{{first}}"}
            }
            }
            """,
            cancellationToken);

        return (id, first, second);
    }

    private static async Task<string?> ManagerAsync(
        ScimFileLab lab,
        string id,
        CancellationToken cancellationToken
    )
    {
        var user = await GetAsync(lab, ScimIdentityResourceTypes.User, id, cancellationToken);

        return user.TryGetProperty(ScimIdentitySchemas.EnterpriseUser.Id, out var enterprise)
            && enterprise.TryGetProperty("manager", out var manager)
                ? manager.GetRawText()
                : null;
    }
}
