namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimPatchSelectorSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task GetAsync_WhileAPatchHoldsItsWrittenChanges_ReturnsTheResourceBeforeOrAfterTheWholePatch(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var site = await Site.StartAsync(database, cancellationToken);
        var before = await site.SendAsync(HttpMethod.Get, null, null, cancellationToken);
        site.Saves.ArmAfterWrite();
        var patching = site.SendAsync(
            HttpMethod.Patch,
            ScimPatchSelectorValues.Patch(
                ScimPatchSelectorValues.Operation("replace", "displayName", "\"Patched\""),
                ScimPatchSelectorValues.Operation("replace", ScimPatchSelectorValues.Ext + "codes", "[\"x\"]")),
            null,
            cancellationToken);

        await site.Saves.Entered.WaitAsync(cancellationToken);

        // Act
        var reading = site.SendAsync(HttpMethod.Get, null, null, cancellationToken);
        await using (var observer = site.CreateScope())
        {
            await ScimLockWait.BlockedOrDoneAsync(
                observer.ServiceProvider.GetRequiredService<Host>(),
                reading,
                cancellationToken);
        }

        var readWhileHeld = reading.IsCompleted;
        site.Saves.Release();
        var patched = await patching;
        var read = await reading;
        var after = await site.SendAsync(HttpMethod.Get, null, null, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, patched.Status);
        Assert.Equal(HttpStatusCode.OK, read.Status);
        Assert.Equal(
            "Patched",
            after
                .Body
                .GetProperty("displayName")
                .GetString());

        Assert.Equal("[\"x\"]", Attribute(after.Body, "codes"));
        string[] committed = readWhileHeld
            ? [before.Body.GetRawText()]
            : [before.Body.GetRawText(), after.Body.GetRawText()];

        Assert.Contains(read.Body.GetRawText(), committed);
    }
}
