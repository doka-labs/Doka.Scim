using System.Transactions;
using Doka.AspNetCore.Scim.Tests.Admission;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Admission;

namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostBulk_InsideATransactionOfTheHost_Returns500BeforeAnyOperationStarts(
        bool ambient
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var filter = new HostTransactionFilter(ambient);
        var probe = new ScimAdmissionProbe(new ScimAdmissionOptions { Capacity = 2 });
        await using var host = await BulkHost.StartAsync(
            builder =>
            {
                builder.Services.AddSingleton<IStartupFilter>(filter);
                builder.Services.AddSingleton<IScimAdmissionCoordinator>(probe);
            },
            cancellationToken);

        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        var writes = RecordWrites(host);
        probe.Reset();
        filter.Enabled = true;

        // Act
        using var result = await host.PostAsync(DisplayNamePatches(ids, -1), cancellationToken);
        filter.Enabled = false;
        var stored = await StoredRecordsAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, result.Status);
        Assert.Equal("500", Text(result.Root, "status"));
        Assert.False(result.Root.TryGetProperty("scimType", out _));
        ScimTestExchange.AssertFailureDetail(
            "A Bulk request cannot run inside a host transaction.",
            Text(result.Root, "detail"));

        Assert.False(result.Root.TryGetProperty(OperationsMember, out _));
        Assert.Equal(1, filter.Completed);
        Assert.Equal(0, probe.Entries);
        Assert.Equal(0, probe.Attempts);
        Assert.Equal(0, probe.Held);
        Assert.Equal(0, host.Isolation.LockRequests);
        Assert.DoesNotContain(Committed, writes.Events);
        Assert.All(ids, id => Assert.Null(stored[id].DisplayName));
        Assert.All(ids, id => Assert.Equal(1, stored[id].Revision));
        Assert.Equal(2, journal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostBulk_AfterTheHostEndedItsTransaction_UpdatesBothUsers(
        bool ambient
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var filter = new HostTransactionFilter(ambient);
        await using var host = await BulkHost.StartAsync(
            builder => builder.Services.AddSingleton<IStartupFilter>(filter),
            cancellationToken);

        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        filter.Enabled = true;
        using var refused = await host.PostAsync(DisplayNamePatches(ids, -1), cancellationToken);
        filter.Enabled = false;

        // Act
        using var result = await host.PostAsync(DisplayNamePatches(ids, -1), cancellationToken);
        var stored = await StoredRecordsAsync(host, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, refused.Status);
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(s_updatedTwice, Statuses(result.Operations));
        Assert.All(ids, id => Assert.Equal("updated", stored[id].DisplayName));
        Assert.All(ids, id => Assert.Equal(2, stored[id].Revision));
    }

    // WHY: The host wraps the request in a transaction of its own, on the context of the request or as an ambient
    // transaction, and completes it after the endpoint returned.
    private sealed class HostTransactionFilter : IStartupFilter
    {
        private readonly bool _ambient;
        private int _completed;

        public HostTransactionFilter(
            bool ambient
        )
        {
            _ambient = ambient;
        }

        internal bool Enabled { get; set; }
        internal int Completed => Volatile.Read(ref _completed);

        public Action<IApplicationBuilder> Configure(
            Action<IApplicationBuilder> next
        ) => app =>
        {
            app.Use(InvokeAsync);
            next(app);
        };

        private async Task InvokeAsync(
            HttpContext http,
            RequestDelegate next
        )
        {
            if (!Enabled)
            {
                await next(http);
            }
            else if (_ambient)
            {
                using var scope = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled);
                await next(http);
                scope.Complete();
                Interlocked.Increment(ref _completed);
            }
            else
            {
                var db = http.RequestServices.GetRequiredService<HostContext>();
                await using var transaction = await db.Database.BeginTransactionAsync(http.RequestAborted);
                await next(http);
                await transaction.CommitAsync(http.RequestAborted);
                Interlocked.Increment(ref _completed);
            }
        }
    }
}
