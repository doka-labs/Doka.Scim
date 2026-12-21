using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    [Fact]
    public async Task EvidenceAsync_FailedCreation_RecordsTheReservedSubjectAnd409WithoutARevision()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var txn = await CompleteLostNameCreationAsync(cancellationToken);
        await using var di = App.Services.CreateAsyncScope();
        var store = di.ServiceProvider.GetRequiredService<IScimAsyncStore>();

        // Act
        var evidence = await store.EvidenceAsync(txn, s_originalScope, DateTimeOffset.MinValue, cancellationToken);

        // Assert
        Assert.NotNull(evidence);
        Assert.Equal(ReservedSubjectId, evidence.SubjectId);
        Assert.Equal(409, evidence.Status);
        Assert.Null(evidence.ResourceRevision);
    }

    [Fact]
    public async Task PurgeAsync_FailedCreationResult_AnswersGone()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var txn = await CompleteLostNameCreationAsync(cancellationToken);
        await using var di = App.Services.CreateAsyncScope();
        var store = di.ServiceProvider.GetRequiredService<IScimAsyncStore>();
        var evidence = await store.EvidenceAsync(txn, s_originalScope, DateTimeOffset.MinValue, cancellationToken);
        if (evidence is null)
        {
            throw new InvalidOperationException("The arranged value evidence is missing.");
        }

        // Act
        var purged = await store.PurgeAsync(evidence.Completed, 1, cancellationToken);

        // Assert
        Assert.Equal(1, purged);
        using var gone = await SendAsync(HttpMethod.Get, "AsyncResults/" + txn, cancellationToken);
        Assert.Equal(HttpStatusCode.Gone, gone.StatusCode);
    }

    [Fact]
    public async Task PurgeEvidenceAsync_FailedCreationAfterTheResultPurge_ForgetsTheTransaction()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var txn = await CompleteLostNameCreationAsync(cancellationToken);
        var completed = await PurgeFailedCreationResultAsync(txn, cancellationToken);
        await using var di = App.Services.CreateAsyncScope();
        var store = di.ServiceProvider.GetRequiredService<IScimAsyncStore>();

        // Act
        var purged = await store.PurgeEvidenceAsync(completed, 1, cancellationToken);

        // Assert
        Assert.Equal(1, purged);
        Assert.Null(await store.EvidenceAsync(txn, s_originalScope, DateTimeOffset.MinValue, cancellationToken));
        using var removed = await SendAsync(HttpMethod.Get, "AsyncResults/" + txn, cancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, removed.StatusCode);
    }

    [Fact]
    public async Task PostUser_ReservedIdAfterResultAndHistoryRemoval_Returns409WithoutCreatingIt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var ids = await RemoveFailedCreationHistoryAsync(cancellationToken);
        ids.Candidate = ReservedSubjectId;

        // Act
        using var recycling = await SendAsync(
            HttpMethod.Post,
            "Users",
            ContestedUser("still-available"),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, recycling.StatusCode);
        using var unused = await SendAsync(HttpMethod.Get, ReservedSubject, cancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, unused.StatusCode);
    }

    [Fact]
    public async Task PostUser_FreshIdAfterResultAndHistoryRemoval_Returns201UnderThatId()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var ids = await RemoveFailedCreationHistoryAsync(cancellationToken);
        ids.Candidate = "fresh-subject";

        // Act
        using var control = await SendAsync(
            HttpMethod.Post,
            "Users",
            ContestedUser("still-available"),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, control.StatusCode);
        Assert.Equal(
            "fresh-subject",
            (await ReadAsync(control, cancellationToken))
            .GetProperty("id")
            .GetString());
    }

    private async Task<DateTimeOffset> PurgeFailedCreationResultAsync(
        string txn,
        CancellationToken cancellationToken
    )
    {
        await using var di = App.Services.CreateAsyncScope();
        var store = di.ServiceProvider.GetRequiredService<IScimAsyncStore>();
        var evidence = await store.EvidenceAsync(txn, s_originalScope, DateTimeOffset.MinValue, cancellationToken);
        if (evidence is null)
        {
            throw new InvalidOperationException("The arranged value evidence is missing.");
        }

        RequireOutcome(1, await store.PurgeAsync(evidence.Completed, 1, cancellationToken));

        return evidence.Completed;
    }

    private async Task<SubjectCandidates> RemoveFailedCreationHistoryAsync(
        CancellationToken cancellationToken
    )
    {
        var ids = await RestartWithSubjectCandidatesAsync(cancellationToken);
        var txn = await CompleteLostNameCreationAsync(ids, cancellationToken);
        var completed = await PurgeFailedCreationResultAsync(txn, cancellationToken);
        await using var di = App.Services.CreateAsyncScope();
        RequireOutcome(
            1,
            await di
                .ServiceProvider
                .GetRequiredService<IScimAsyncStore>()
                .PurgeEvidenceAsync(completed, 1, cancellationToken));

        return ids;
    }
}
