using Doka.Scim.Protocol.Importing;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimFileChannelSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task RunAsync_MainSourceRecordWithValuesNoMappedFieldHolds_IgnoresThemAndCreatesTheUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var channel = new ScimFileChannel(
            ScimFileLab.MainChannel,
            new ScimFileResource(
                new ScimImportMap(
                    ScimFileLab.UserType,
                    [
                        new ScimImportField(["login"], new ScimFilterPath(null, "userName", null)),
                        new ScimImportField(["given", "value"], new ScimFilterPath(null, "name", "givenName")),
                    ]),
                ["number"]),
            ScimSourceRemoval.Deactivate);

        // Act
        var report = await lab.RunAsync(
            channel,
            Snapshot(
            [
                Raw(1, """{"number":"1001","login":"anna","given":"text"}"""),
            ]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Created)], Rows(report));
        var stored = Assert.Single(await ReadAsync(lab, ScimIdentityResourceTypes.User, cancellationToken));
        var user = await GetAsync(lab, ScimIdentityResourceTypes.User, stored.ResourceId, cancellationToken);
        Assert.Equal("anna", Text(user, "userName"));
        Assert.False(user.TryGetProperty("name", out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ExtraSourceRecordWithAValueNoMappedFieldHolds_IgnoresItAndPatchesTheOthers(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateUserAsync(ScimUser("anna", "e-1", null), cancellationToken);
        var channel = new ScimFileChannel(
            ScimFileLab.ExtraChannel,
            new ScimFileResource(
                new ScimImportMap(
                    ScimFileLab.UserType,
                    [
                        new ScimImportField(["loc", "value"], new ScimFilterPath(null, "locale", null)),
                        new ScimImportField(
                            ["cost"],
                            new ScimFilterPath(ScimIdentitySchemas.EnterpriseUser.Id, "costCenter", null)),
                    ]),
                ["number"]),
            ScimSourceRemoval.Deactivate);

        // Act
        var report = await lab.RunAsync(
            channel,
            Snapshot([Raw(1, """{"number":"e-1","loc":"fr-FR","cost":"C-9"}""")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Updated)], Rows(report));
        var user = await GetAsync(lab, ScimIdentityResourceTypes.User, id, cancellationToken);
        Assert.Equal((null, "C-9"), (Text(user, "locale"), CostCenter(user)));
    }
}
