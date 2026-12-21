using Doka.AspNetCore.Scim.Tests.Admission;
using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Async;
using Doka.Scim.Protocol.Bulk;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostBulk_DeferredUnderOnePermitInEitherReservationMode_KeepsEachPartAtItsOriginalIndex(
        bool reserve
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var probe = new ScimAdmissionProbe(
            new ScimAdmissionOptions
            {
                Capacity = 1,
                AllowWaiting = true,
                MaximumWait = s_admissionWait,
            });

        await RestartAsync(
            probe,
            cancellationToken,
            builder => builder.Services.AddSingleton(new ScimBulkOptions { ReserveSerialRequest = reserve }));

        // Act
        using var accepted = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(
                """
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
                {"method":"PATCH","path":"/Users/bulkId:a",
                "data":{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
                "Operations":[{"op":"replace","path":"active","value":false}]}},
                {"method":"POST","bulkId":"a","path":"/Users",
                "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice"}},
                {"method":"DELETE","path":"/Users/bulkId:a","version":"\"stale\""}]}
                """) { Async = true },
            cancellationToken);

        var txn = accepted
            .Headers
            .GetValues("Set-Txn")
            .Single();

        _authority.CanRun = true;
        var parts = new List<(string? Txn, string? Method, string? Status)>();
        for (var index = 0; index < 3; index++)
        {
            var child = await ResultAsync($"AsyncResults/{txn}/{index}", cancellationToken);
            var claims = await ScimSetCodec.VerifyAsync(child, Authority.Issuer, Authority.Audience, _authority.Key);
            var completion = claims
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse);

            parts.Add(
                (claims
                    .GetProperty("txn")
                    .GetString(), completion
                    .GetProperty("method")
                    .GetString(), completion
                    .GetProperty("status")
                    .GetString()));
        }

        await using var di = App.Services.CreateAsyncScope();
        var rows = await di
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimAsyncOperation>()
            .Where(row => EF.Property<string?>(row, "Directory") == txn)
            .OrderBy(row => EF.Property<int?>(row, "OriginalIndex"))
            .Select(row => new
            {
                Txn = EF.Property<string>(row, "TransactionId"),
                Method = EF.Property<string>(row, "Method"),
                Order = EF.Property<int?>(row, "ExecutionOrder"),
            })
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        Assert.Equal(
            [
                (ScimSecurityEvents.BulkTransaction(txn, 0), "PATCH", "200"),
                (ScimSecurityEvents.BulkTransaction(txn, 1), "POST", "201"),
                (ScimSecurityEvents.BulkTransaction(txn, 2), "DELETE", "412"),
            ],
            parts);

        Assert.Equal(
            [
                (ScimSecurityEvents.BulkTransaction(txn, 0), "PATCH"),
                (ScimSecurityEvents.BulkTransaction(txn, 1), "POST"),
                (ScimSecurityEvents.BulkTransaction(txn, 2), "DELETE"),
            ],
            rows.Select(row => (row.Txn, row.Method)));

        // WHY: The create has to run before the PATCH that refers to it, so the order of execution differs from
        // the positions of the request, which the results have to keep.
        Assert.Equal([1, 0, 2], rows.Select(row => row.Order));
    }
}
