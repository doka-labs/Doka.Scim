using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    [Fact]
    public async Task Worker_SecondCollectionRemountedAfterBothRowsWereSaved_CommitsNothingAndKeepsBothPending()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var cycle = await SubmitMixedCycleAsync(cancellationToken);

        // Act
        await cycle.AsyncAuthority.Rechecked.Task.WaitAsync(cancellationToken);

        // Assert
        await using var lifetime = App.Services.CreateAsyncScope();
        var db = lifetime.ServiceProvider.GetRequiredService<Host>();
        Assert.Equal(
            0,
            await db
                .Set<ScimResourceRecord>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            0,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            2,
            await db
                .Set<ScimAsyncOperation>()
                .CountAsync(row => EF.Property<int?>(row, "Status") == null, cancellationToken));
    }

    [Fact]
    public async Task GetBulkChild_SecondPartWhileItsCollectionIsRemounted_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var cycle = await SubmitMixedCycleAsync(cancellationToken);
        await cycle.AsyncAuthority.Rechecked.Task.WaitAsync(cancellationToken);

        // Act
        using var hidden = await SendAsync(
            HttpMethod.Get,
            "/mixed/AsyncResults/" + cycle.Directory + "/1",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task GetBulkChild_MixedCycleAfterTheRemountWasUndone_Completes201UnderItsIndex(
        int index
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var cycle = await UndoMixedCycleRemountAsync(cancellationToken);

        // Act
        var claims = await ReadMixedCycleCompletionAsync(cycle, index, cancellationToken);

        // Assert
        Assert.Equal(
            ScimSecurityEvents.BulkTransaction(cycle.Directory, index),
            claims
                .GetProperty("txn")
                .GetString());

        Assert.Equal(
            "201",
            claims
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("status")
                .GetString());
    }

    [Fact]
    public async Task GetBulkChild_MixedCycleAfterTheRemountWasUndone_LinksEachResourceToTheOther()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var cycle = await UndoMixedCycleRemountAsync(cancellationToken);

        // Act
        var label = await ReadMixedCycleCompletionAsync(cycle, 0, cancellationToken);
        var folder = await ReadMixedCycleCompletionAsync(cycle, 1, cancellationToken);

        // Assert
        var labelResource = MixedCycleResource(label);
        var folderResource = MixedCycleResource(folder);
        Assert.EndsWith(
            "/Folders/"
            + folderResource
                .GetProperty("id")
                .GetString(),
            labelResource
                .GetProperty("folder")
                .GetString(),
            StringComparison.Ordinal);

        Assert.EndsWith(
            "/Labels/"
            + labelResource
                .GetProperty("id")
                .GetString(),
            folderResource
                .GetProperty("label")
                .GetString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetBulkChild_MixedCycleAfterTheRemountWasUndone_CommitsAndJournalsBothResources()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var cycle = await UndoMixedCycleRemountAsync(cancellationToken);

        // Act
        await ReadMixedCycleCompletionAsync(cycle, 0, cancellationToken);
        await ReadMixedCycleCompletionAsync(cycle, 1, cancellationToken);

        // Assert
        await using var lifetime = App.Services.CreateAsyncScope();
        var db = lifetime.ServiceProvider.GetRequiredService<Host>();
        Assert.Equal(
            2,
            await db
                .Set<ScimResourceRecord>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            2,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));
    }

    private static JsonElement MixedCycleResource(
        JsonElement claims
    ) => claims
        .GetProperty("events")
        .GetProperty(ScimEventUris.AsyncResponse)
        .GetProperty("response");

    /// <summary>
    /// Restarts with a label/folder catalog whose folder collection is remounted as soon as both cycle rows were saved,
    /// and submits a deferred bulk that creates a label and a folder referencing each other.
    /// </summary>
    private async Task<MixedCycle> SubmitMixedCycleAsync(
        CancellationToken cancellationToken,
        TimeSpan? retryLifetime = null
    )
    {
        var label = new ScimResourceTypeDefinition(
            "Label",
            "/Labels",
            new ScimSchemaDefinition(
                "urn:example:cycle:label",
                "Label",
                [new ScimAttributeDefinition("folder", ScimAttributeType.Reference, referenceTypes: ["Folder"])]));

        var folder = new ScimResourceTypeDefinition(
            "Folder",
            "/Folders",
            new ScimSchemaDefinition(
                "urn:example:cycle:folder",
                "Folder",
                [new ScimAttributeDefinition("label", ScimAttributeType.Reference, referenceTypes: ["Label"])]));

        var catalog = new ScimResourceCatalog([label, folder]);
        var authority = new MixedCycleAuthority(_authority, catalog, label, folder);
        var interceptor = new RemountAfterMixedSave(authority);
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        await StartAsync(
            new AsyncHostOptions
            {
                Configure = builder =>
                {
                    if (retryLifetime is { } lifetime)
                    {
                        AddRetryLifetime(builder.Services, lifetime);
                    }

                    builder.Services.AddSingleton<IScimAsyncAuthority>(authority);
                    builder.Services.AddDbContext<Host>(options => options.AddInterceptors(interceptor));
                },
                CycleCatalog = catalog,
            },
            cancellationToken);

        using var submitted = await SendAsync(
            HttpMethod.Post,
            "/mixed/Bulk",
            new AsyncSend(
                """
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
                 {"method":"POST","path":"/Labels","bulkId":"one","data":{"schemas":["urn:example:cycle:label"],
                 "folder":"bulkId:two"}},
                 {"method":"POST","path":"/Folders","bulkId":"two","data":{"schemas":["urn:example:cycle:folder"],
                 "label":"bulkId:one"}}]}
                """) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, submitted.StatusCode);
        var directory = submitted
            .Headers
            .GetValues("Set-Txn")
            .Single();

        // WHY: With a retry lifetime the case is about a part that cannot run from the start.
        authority.Remounted = retryLifetime is not null;
        _authority.CanRun = true;

        return new MixedCycle(authority, directory);
    }

    private async Task<MixedCycle> UndoMixedCycleRemountAsync(
        CancellationToken cancellationToken
    )
    {
        var cycle = await SubmitMixedCycleAsync(cancellationToken);
        await cycle.AsyncAuthority.Rechecked.Task.WaitAsync(cancellationToken);
        cycle.AsyncAuthority.Remounted = false;

        return cycle;
    }

    private async Task<JsonElement> ReadMixedCycleCompletionAsync(
        MixedCycle cycle,
        int index,
        CancellationToken cancellationToken
    )
    {
        var jwt = await ResultAsync(
            "/mixed/AsyncResults/" + cycle.Directory + "/" + index.ToString(CultureInfo.InvariantCulture),
            cancellationToken);

        return await ScimSetCodec.VerifyAsync(jwt, Authority.Issuer, Authority.Audience, _authority.Key);
    }

    private sealed record MixedCycle(
        MixedCycleAuthority AsyncAuthority,
        string Directory
    );

    private sealed class MixedCycleAuthority : IScimAsyncAuthority
    {
        private readonly ScimResourceCatalog _catalog;
        private readonly ScimResourceTypeDefinition _first;
        private readonly Authority _host;
        private readonly ScimResourceTypeDefinition _replacement;
        private readonly ScimResourceTypeDefinition _second;

        internal volatile bool Remounted;

        public MixedCycleAuthority(
            Authority host,
            ScimResourceCatalog catalog,
            ScimResourceTypeDefinition first,
            ScimResourceTypeDefinition second
        )
        {
            _host = host;
            _catalog = catalog;
            _first = first;
            _second = second;
            _replacement = new ScimResourceTypeDefinition(second.Name, "/OtherFolders", second.BaseSchema);
        }

        internal TaskCompletionSource Rechecked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<ClaimsPrincipal?> RestoreAsync(
            ScimProvisioningScope owner,
            CancellationToken cancellationToken
        ) => _host.RestoreAsync(owner, cancellationToken);

        public Task<ScimProvisioningScope?> IdentifyAsync(
            ClaimsPrincipal caller,
            CancellationToken cancellationToken
        ) => _host.IdentifyAsync(caller, cancellationToken);

        public async Task<ScimAsyncGrant?> ResolveAsync(
            ClaimsPrincipal caller,
            string resourceType,
            string method,
            string? resourceId,
            bool historicalResult,
            CancellationToken cancellationToken
        )
        {
            var grant = await _host.ResolveAsync(
                caller,
                resourceType,
                method,
                resourceId,
                historicalResult,
                cancellationToken);

            if (grant is null)
            {
                return null;
            }

            var type = resourceType == _first.Name
                ? _first
                : _second;

            if (type == _second && Remounted)
            {
                if (!historicalResult)
                {
                    Rechecked.TrySetResult();
                }

                type = _replacement;
            }

            return grant with
            {
                Scope = grant.Scope.WithReferenceCatalog(_catalog),
                ResourceType = type,
            };
        }
    }

    private sealed class RemountAfterMixedSave : SaveChangesInterceptor
    {
        private readonly MixedCycleAuthority _authority;

        private int _fired;

        public RemountAfterMixedSave(
            MixedCycleAuthority authority
        )
        {
            _authority = authority;
        }

        public override ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData data,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            if (data
                    .Context
                    ?.ChangeTracker
                    .Entries<ScimAsyncOperation>()
                    .Count(entry => entry.State == EntityState.Modified
                        && entry.Property<int?>("Status")
                            .CurrentValue
                        == 201)
                == 2
                && Interlocked.Exchange(ref _fired, 1) == 0)
            {
                _authority.Remounted = true;
            }

            return ValueTask.FromResult(result);
        }
    }
}
