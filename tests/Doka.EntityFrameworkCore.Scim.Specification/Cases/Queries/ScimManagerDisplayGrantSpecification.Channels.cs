namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimManagerDisplayGrantSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_VersionOfAChannelAfterAnInvisibleWrite_StillMatchesTheEmployee(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await DisplayLab.StartAsync(database, cancellationToken);
        var fields = new ScimTestChannelFields(ScimManagerDisplayGrantValues.DisplayLab.Scope.TenantId)
            .With("reader", ["userName", ScimManagerDisplayGrantValues.DisplayLab.Enterprise + ":manager"])
            .With("writer", ["nickName"])
            .Fields;

        var reader = lab.Versioned with
        {
            Scope = ScimManagerDisplayGrantValues.DisplayLab.Scope.WithChannel("reader", fields),
        };

        var second = lab
            .IdsOf("second")
            .Single();

        var before = await lab.Search.SearchAsync(reader, cancellationToken);
        var tag = (before.Snapshots ?? throw new InvalidOperationException("The search returned no snapshots."))
            .Where(snapshot => DisplayLab.IdOf(snapshot) == second)
            .Select(DisplayLab.VersionOf)
            .Single();

        await lab.PatchNickNameAsync(
            ScimManagerDisplayGrantValues.DisplayLab.Scope.WithChannel("writer", fields),
            "second",
            cancellationToken);

        // Act
        var result = await lab.Search.SearchAsync(
            reader with { Filter = DisplayLab.Parse("meta.version eq " + JsonSerializer.Serialize(tag)) },
            cancellationToken);

        // Assert
        Assert.Equal(
            [second],
            result
                .Resources
                .Select(item => item.Id)
                .ToArray());
    }
}
