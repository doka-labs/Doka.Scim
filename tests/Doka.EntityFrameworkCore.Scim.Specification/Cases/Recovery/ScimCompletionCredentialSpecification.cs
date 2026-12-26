namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimCompletionCredentialSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimCompletionCredentialSpecification(
        TServer server
    ) : base(server) { }

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    [Theory]
    [DatabaseLines]
    public async Task PostEndpointApps_RespondAsync_QueuesTheCreationUnderOneTransaction(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var host = await QueuedEndpointApp.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            TestCancellationToken);

        // Act
        using var queued = await host.QueueAsync(TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, queued.StatusCode);
        Assert.Single(queued.Headers.GetValues("Set-Txn"));
    }

    [Theory]
    [DatabaseLines]
    public async Task FindResultAsync_QueuedCreationCompleted_StoresAProtectedResultOfTheCreatedRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var host = await QueuedEndpointApp.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            TestCancellationToken);

        using var queued = await host.QueueAsync(TestCancellationToken);

        // Act
        var record = await host.AwaitCompletionAsync(TestCancellationToken);

        // Assert
        Assert.IsType<byte[]>(record.ProtectedResult);
        var operation = await host
            .Db
            .Set<ScimAsyncOperation>()
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);

        Assert.Equal(201, operation.Status);
        Assert.Equal(1L, operation.ResourceRevision);
    }

    [Theory]
    [DatabaseLines]
    public async Task FindResultAsync_QueuedDeviceWithTheFirstIdentityKeyOfTheTenant_CompletesTheCreation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var host = await QueuedEndpointApp.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            TestCancellationToken);

        var body = JsonSerializer.Serialize(
            ScimManufacturerPolicyLab.Bluetooth("42:00:00:9F:7F:AA", true, ScimManufacturerPolicyLab.Irk));

        using var queued = await host.QueueAsync("Devices", body, TestCancellationToken);

        // Act
        await host.AwaitCompletionAsync(TestCancellationToken);

        // Assert
        var operation = await host
            .Db
            .Set<ScimAsyncOperation>()
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);

        Assert.Equal(201, operation.Status);
        Assert.Equal(1L, operation.ResourceRevision);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsyncResults_CompletedCreation_ReturnsTheNewTokenOnlyInsideTheEncryptedResult(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var host = await QueuedEndpointApp.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            TestCancellationToken);

        await host.ArrangeCompletedAsync(TestCancellationToken);

        // Act
        var completion = await host.FetchCompletionAsync(TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, completion.Status);
        Assert.Equal(
            "Original",
            completion
                .Response
                .GetProperty("applicationName")
                .GetString());

        Assert.Equal(
            32,
            Convert.FromBase64String(completion.Secret)
                .Length);

        Assert.DoesNotContain(completion.Secret, completion.Jwe, StringComparison.Ordinal);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_OwnerWithTokenDisclosure_ReadsTheTokenOfTheCompletionResult(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var host = await QueuedEndpointApp.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            TestCancellationToken);

        var completion = await host.ArrangeFetchedAsync(TestCancellationToken);

        // Act
        var app = await host.Resources.GetAsync(
            QueuedEndpointApp.Scope,
            ScimDeviceResourceTypes.EndpointApp,
            completion.Id,
            TestCancellationToken);

        // Assert
        Assert.NotNull(app);
        var token = Assert.IsType<string>(
            app
                .Resource
                .GetProperty("clientToken")
                .GetString());

        Assert.True(
            CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(completion.Secret),
                Encoding.UTF8.GetBytes(token)));
    }

    [Theory]
    [DatabaseLines]
    public async Task FindResultAsync_CompletedCreation_KeepsTheTokenOutOfTheProtectedResult(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var host = await QueuedEndpointApp.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            TestCancellationToken);

        var completion = await host.ArrangeFetchedAsync(TestCancellationToken);

        // Act
        var record = await host.Results.FindResultAsync(
            host.TransactionId,
            QueuedEndpointApp.Scope,
            TestCancellationToken);

        // Assert
        Assert.NotNull(record);
        var protectedResult = Assert.IsType<byte[]>(record.ProtectedResult);
        Assert.Equal(
            -1,
            protectedResult
                .AsSpan()
                .IndexOf(Encoding.UTF8.GetBytes(completion.Secret)));
    }

    [Theory]
    [DatabaseLines]
    public async Task AsyncWorker_QueuedCreation_StagesOneMappingImageWithoutTheToken(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var host = await QueuedEndpointApp.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            TestCancellationToken);

        using var queued = await host.QueueAsync(TestCancellationToken);

        // Act
        await host.AwaitCompletionAsync(TestCancellationToken);

        // Assert
        var initial = Assert.Single(host.Capture.Images);
        Assert.False(initial.TryGetProperty("clientToken", out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task AsyncWorker_CompletedCreation_JournalsTheNameButNeitherTheTokenNorItsAttribute(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var host = await QueuedEndpointApp.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            TestCancellationToken);

        var completion = await host.ArrangeFetchedAsync(TestCancellationToken);
        var id = completion.Id;

        // Act
        var journal = await host
            .Db
            .Set<ScimJournalEntry>()
            .AsNoTracking()
            .SingleAsync(row => row.ResourceId == id, TestCancellationToken);

        // Assert
        Assert.DoesNotContain("Original", journal.ReleasedValues ?? string.Empty, StringComparison.Ordinal);
        var released = host.OpenJournalValues(journal);
        Assert.Contains("Original", released, StringComparison.Ordinal);
        Assert.DoesNotContain(completion.Secret, released, StringComparison.Ordinal);
        Assert.DoesNotContain("clientToken", released, StringComparison.Ordinal);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_CompletedEndpointApp_RemovesTheResource(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var host = await QueuedEndpointApp.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            TestCancellationToken);

        var completion = await host.ArrangeFetchedAsync(TestCancellationToken);

        // Act
        await host.Resources.DeleteAsync(
            QueuedEndpointApp.Scope,
            ScimDeviceResourceTypes.EndpointApp,
            completion.Id,
            null,
            TestCancellationToken);

        // Assert
        Assert.Null(
            await host.Resources.GetAsync(
                QueuedEndpointApp.Scope,
                ScimDeviceResourceTypes.EndpointApp,
                completion.Id,
                TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_CompletedEndpointApp_KeepsTheProtectedResultUnchanged(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var host = await QueuedEndpointApp.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            TestCancellationToken);

        using var queued = await host.QueueAsync(TestCancellationToken);
        var original = (await host.AwaitCompletionAsync(TestCancellationToken)).ProtectedResult
            ?? throw new InvalidOperationException("The completion holds no protected result.");

        var completion = await host.FetchCompletionAsync(TestCancellationToken);

        // Act
        await host.Resources.DeleteAsync(
            QueuedEndpointApp.Scope,
            ScimDeviceResourceTypes.EndpointApp,
            completion.Id,
            null,
            TestCancellationToken);

        // Assert
        var retained = await host.Results.FindResultAsync(
            host.TransactionId,
            QueuedEndpointApp.Scope,
            TestCancellationToken);

        Assert.NotNull(retained);
        Assert.Equal(original, retained.ProtectedResult);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_CompletedEndpointApp_StagesNoImageWithTheToken(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var host = await QueuedEndpointApp.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            TestCancellationToken);

        var completion = await host.ArrangeFetchedAsync(TestCancellationToken);

        // Act
        await host.Resources.DeleteAsync(
            QueuedEndpointApp.Scope,
            ScimDeviceResourceTypes.EndpointApp,
            completion.Id,
            null,
            TestCancellationToken);

        // Assert
        Assert.All(host.Capture.Images, item => Assert.False(item.TryGetProperty("clientToken", out _)));
    }
}
