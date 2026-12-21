using Doka.AspNetCore.Scim.Tests.Admission;
using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Bulk;

namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    [Fact]
    public async Task PostBulk_IndependentPatchesWithOnePermitUnderHostIsolation_RunsSeriallyAndUpdatesBoth()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var probe = new ScimAdmissionProbe(new ScimAdmissionOptions { Capacity = 1 });
        await using var host = await StartWithBudgetAsync(probe, false, cancellationToken);
        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        probe.Reset();

        // Act
        using var result = await host.PostAsync(DisplayNamePatches(ids, -1), cancellationToken);
        var rows = result.Operations;
        var (immediate, peak, held) = (probe.Attempts, probe.Peak, probe.Held);
        var met = host.Isolation.Attempts;
        var locked = host.Isolation.Held;
        var stored = await StoredRecordsAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(2, rows.GetArrayLength());
        Assert.All(rows.EnumerateArray(), row => Assert.Equal("200", Text(row, "status")));
        Assert.DoesNotContain("\"status\":\"503\"", rows.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(1, immediate);
        Assert.Equal(1, peak);
        Assert.Equal(0, held);
        Assert.Equal(0, met);
        Assert.False(locked);
        Assert.All(ids, id => Assert.Equal("updated", stored[id].DisplayName));
        Assert.All(ids, id => Assert.Equal(2, stored[id].Revision));
        Assert.Equal(4, journal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task PostBulk_IndependentPatchesWithSparePermitsUnderHostIsolation_RunsBothAtOnceUnderTwoPermits(
        int capacity
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var probe = new ScimAdmissionProbe(new ScimAdmissionOptions { Capacity = capacity });
        await using var host = await StartWithBudgetAsync(probe, false, cancellationToken);
        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        probe.Reset();

        // Act
        using var result = await host.PostAsync(DisplayNamePatches(ids, -1), cancellationToken);
        var rows = result.Operations;
        var (immediate, peak, held) = (probe.Attempts, probe.Peak, probe.Held);
        var met = host.Isolation.Attempts;
        var stored = await StoredRecordsAsync(host, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.All(rows.EnumerateArray(), row => Assert.Equal("200", Text(row, "status")));
        Assert.Equal(1, immediate);
        Assert.Equal(2, peak);
        Assert.Equal(0, held);
        Assert.Equal(2, met);
        Assert.All(ids, id => Assert.Equal("updated", stored[id].DisplayName));
    }

    [Fact]
    public async Task PostBulk_ReservedIndependentPatchesUnderHostIsolation_RunsSeriallyUnderTheReservation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var probe = new ScimAdmissionProbe(new ScimAdmissionOptions { Capacity = 2 });
        await using var host = await StartWithBudgetAsync(probe, true, cancellationToken);
        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        probe.Reset();

        // Act
        using var result = await host.PostAsync(DisplayNamePatches(ids, -1), cancellationToken);
        var rows = result.Operations;
        var (entries, immediate, peak, held) = (probe.Entries, probe.Attempts, probe.Peak, probe.Held);
        var met = host.Isolation.Attempts;
        var locked = host.Isolation.Held;
        var stored = await StoredRecordsAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(2, rows.GetArrayLength());
        Assert.All(rows.EnumerateArray(), row => Assert.Equal("200", Text(row, "status")));
        Assert.Equal(1, entries);
        Assert.Equal(0, immediate);
        Assert.Equal(1, peak);
        Assert.Equal(0, held);
        Assert.Equal(0, met);
        Assert.False(locked);
        Assert.All(ids, id => Assert.Equal("updated", stored[id].DisplayName));
        Assert.All(ids, id => Assert.Equal(2, stored[id].Revision));
        Assert.Equal(4, journal);
    }

    private static Task<BulkHost> StartWithBudgetAsync(
        ScimAdmissionProbe probe,
        bool reserve,
        CancellationToken cancellationToken
    ) => BulkHost.StartAsync(
        builder =>
        {
            builder.Services.AddSingleton<IScimAdmissionCoordinator>(probe);

            // The last registration is the one the endpoint reads; the limits repeat those of the host.
            builder.Services.AddSingleton(
                new ScimBulkOptions
                {
                    MaxOperations = 2,
                    MaxPayloadBytes = 1024,
                    ReserveSerialRequest = reserve,
                });
        },
        cancellationToken);
}
