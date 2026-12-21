using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimCustomAttributeSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_PrivateExtensionValueAdded_ListsTheExtensionSchema(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var subject = await ArrangeBadgeSubjectAsync(databaseLevel, efLevel, cancellationToken);

        // Act
        var added = await subject.PatchAsync(
            ScimCustomAttributeValues.BadgeSubject.Limited,
            [ScimCustomAttributeValues.BadgeSubject.AddToken],
            cancellationToken);

        // Assert
        Assert.Contains(
            added
                .Resource
                .GetProperty("schemas")
                .EnumerateArray(),
            entry => entry.ValueEquals(ScimCustomAttributeValues.BadgeSubject.Schema.Id));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_WithdrawingExtensionWithoutSchemaWriteAccess_IsForbidden(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var subject = await ArrangeBadgeSubjectAsync(databaseLevel, efLevel, cancellationToken);
        await subject.PatchAsync(
            ScimCustomAttributeValues.BadgeSubject.Limited,
            [ScimCustomAttributeValues.BadgeSubject.AddToken],
            cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => subject.PatchAsync(
            ScimCustomAttributeValues.BadgeSubject.Limited,
            [ScimCustomAttributeValues.BadgeSubject.ClearToken, ScimCustomAttributeValues.BadgeSubject.Withdraw],
            cancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_WithdrawingExtensionWithoutClearingItsStoredValue_IsRejected(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var subject = await ArrangeBadgeSubjectAsync(databaseLevel, efLevel, cancellationToken);
        await subject.PatchAsync(
            ScimCustomAttributeValues.BadgeSubject.Limited,
            [ScimCustomAttributeValues.BadgeSubject.AddToken],
            cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => subject.PatchAsync(
            ScimCustomAttributeValues.BadgeSubject.Scope,
            [ScimCustomAttributeValues.BadgeSubject.Withdraw],
            cancellationToken));

        // Assert
        Assert.Equal(
            400,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_ClearingAndWithdrawingWithSchemaWriteAccess_RemovesTheExtensionAndItsStoredValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var subject = await ArrangeBadgeSubjectAsync(databaseLevel, efLevel, cancellationToken);
        var added = await subject.PatchAsync(
            ScimCustomAttributeValues.BadgeSubject.Limited,
            [ScimCustomAttributeValues.BadgeSubject.AddToken],
            cancellationToken);

        // Act
        var changed = await subject.PatchAsync(
            ScimCustomAttributeValues.BadgeSubject.Scope,
            [ScimCustomAttributeValues.BadgeSubject.ClearToken, ScimCustomAttributeValues.BadgeSubject.Withdraw],
            cancellationToken);

        // Assert
        Assert.Equal(added.Revision + 1, changed.Revision);
        await using var verify = subject.Store.Services.CreateAsyncScope();
        var saved = Assert.IsType<ScimResourceSnapshot>(
            await verify
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .GetAsync(
                    ScimCustomAttributeValues.BadgeSubject.Scope,
                    ScimCustomAttributeValues.BadgeSubject.Type,
                    subject.Id,
                    cancellationToken),
            exactMatch: false);

        Assert.Equal(
            ScimCustomAttributeValues.BadgeSubject.Type.BaseSchema.Id,
            Assert
                .Single(
                    saved
                        .Resource
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Empty(
            await verify
                .ServiceProvider
                .GetRequiredService<Host>()
                .Set<ScimPrivateAttributeRecord>()
                .AsNoTracking()
                .ToListAsync(cancellationToken));
    }

    private async Task<BadgeSubject> ArrangeBadgeSubjectAsync(
        int databaseLevel,
        int efLevel,
        CancellationToken cancellationToken
    )
    {
        var store = await CreateStoreAsync(databaseLevel, efLevel, AddProtection, cancellationToken);
        try
        {
            await using var creation = store.Services.CreateAsyncScope();
            var input = new JsonObject
            {
                ["schemas"] = new JsonArray(ScimCustomAttributeValues.BadgeSubject.Type.BaseSchema.Id),
                ["userName"] = "subject",
            };

            var created = await creation
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .CreateAsync(
                    ScimCustomAttributeValues.BadgeSubject.Limited,
                    ScimCustomAttributeValues.BadgeSubject.Type,
                    ScimResourceInputValidator.Parse(
                        JsonSerializer.SerializeToUtf8Bytes(input),
                        ScimCustomAttributeValues.BadgeSubject.Type),
                    cancellationToken);

            var id = Assert.IsType<string>(
                created
                    .Resource
                    .GetProperty("id")
                    .GetString(),
                exactMatch: false);

            return new BadgeSubject(store, id);
        }
        catch
        {
            await store.DisposeAsync();

            throw;
        }
    }

    /// <summary>A user whose private badge extension carries a write-only token.</summary>
    private protected sealed class BadgeSubject : IAsyncDisposable
    {
        public BadgeSubject(
            StoreHost store,
            string id
        )
        {
            Store = store;
            Id = id;
        }

        public StoreHost Store { get; }

        public string Id { get; }

        public ValueTask DisposeAsync() => Store.DisposeAsync();

        public async Task<ScimResourceSnapshot> PatchAsync(
            ScimProvisioningScope grant,
            object[] operations,
            CancellationToken cancellationToken
        )
        {
            await using var request = Store.Services.CreateAsyncScope();
            var patch = ScimPatchParser.Parse(
                JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        schemas = new[] { ScimMessageUris.PatchOp },
                        Operations = operations,
                    }),
                ScimCustomAttributeValues.BadgeSubject.Type);

            return await request
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .PatchAsync(grant, ScimCustomAttributeValues.BadgeSubject.Type, Id, patch, null, cancellationToken);
        }
    }
}
