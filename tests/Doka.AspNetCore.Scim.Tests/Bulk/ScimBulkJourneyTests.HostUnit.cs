using System.Transactions;
using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    private const string HostUnitDetail =
        "A SCIM write cannot run inside a host transaction or beside unsaved host changes.";

    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";

    public static TheoryData<string, string> HostUnitWrites()
    {
        var cases = new TheoryData<string, string>();
        foreach (var unit in new[] { "context", "ambient", "unsaved" })
        {
            foreach (var method in new[] { "POST", "PUT", "PATCH", "DELETE" })
            {
                cases.Add(unit, method);
            }
        }

        return cases;
    }

    [Theory]
    [MemberData(nameof(HostUnitWrites))]
    public async Task Write_InsideAUnitOfWorkOfTheHost_Returns500AndStoresNothing(
        string unit,
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var filter = new HostUnitFilter(unit);
        await using var host = await BulkHost.StartAsync(
            builder => builder.Services.AddSingleton<IStartupFilter>(filter),
            cancellationToken);

        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        filter.Enabled = true;

        // Act
        using var response = await host.Client.SendAsync(Write(method, ids[0]), cancellationToken);
        using var error = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));
        filter.Enabled = false;
        var stored = await StoredRecordsAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("500", Text(error.RootElement, "status"));
        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
        ScimTestExchange.AssertFailureDetail(HostUnitDetail, Text(error.RootElement, "detail"));
        Assert.Equal(1, filter.Entered);
        Assert.Equal(2, stored.Count);
        Assert.All(ids, id => Assert.Null(stored[id].DisplayName));
        Assert.All(ids, id => Assert.Equal(1, stored[id].Revision));
        Assert.Equal(2, journal);
    }

    // WHY: There is no ambient row. The SQLite provider of EF Core cannot read inside an ambient transaction at
    // all, so that combination fails in the host's own data access before the provider is asked.
    [Theory]
    [InlineData("context")]
    [InlineData("unsaved")]
    public async Task Read_InsideAUnitOfWorkOfTheHost_ReturnsTheUser(
        string unit
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var filter = new HostUnitFilter(unit);
        await using var host = await BulkHost.StartAsync(
            builder => builder.Services.AddSingleton<IStartupFilter>(filter),
            cancellationToken);

        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        filter.Enabled = true;

        // Act
        using var response = await host.Client.GetAsync(
            new Uri("Users/" + ids[0], UriKind.Relative),
            cancellationToken);

        using var user = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(ids[0], Text(user.RootElement, "id"));
        Assert.Equal(1, filter.Entered);
    }

    [Theory]
    [MemberData(nameof(HostUnitWrites))]
    public async Task Write_AfterTheHostEndedItsUnitOfWork_IsApplied(
        string unit,
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var filter = new HostUnitFilter(unit);
        await using var host = await BulkHost.StartAsync(
            builder => builder.Services.AddSingleton<IStartupFilter>(filter),
            cancellationToken);

        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        filter.Enabled = true;
        using var refused = await host.Client.SendAsync(Write(method, ids[0]), cancellationToken);
        filter.Enabled = false;

        // Act
        using var response = await host.Client.SendAsync(Write(method, ids[0]), cancellationToken);
        var stored = await StoredRecordsAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, refused.StatusCode);
        Assert.Equal(
            method switch
            {
                "POST" => HttpStatusCode.Created,
                "DELETE" => HttpStatusCode.NoContent,
                _ => HttpStatusCode.OK,
            },
            response.StatusCode);

        Assert.Equal(3, journal);
        Assert.Equal(
            method switch
            {
                "POST" => 3,
                "DELETE" => 1,
                _ => 2,
            },
            stored.Count);
    }

    private static HttpRequestMessage Write(
        string method,
        string id
    )
    {
        var (path, body) = method switch
        {
            "POST" => ("Users", $$"""{"schemas":["{{UserSchema}}"],"userName":"host-unit"}"""),
            "PUT" => ("Users/" + id, $$"""{"schemas":["{{UserSchema}}"],"userName":"host-unit","displayName":"x"}"""),
            "PATCH" => ("Users/" + id,
                """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
                + """{"op":"replace","path":"displayName","value":"x"}]}"""),
            _ => ("Users/" + id, null),
        };

        var request = new HttpRequestMessage(new HttpMethod(method), new Uri(path, UriKind.Relative));
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/scim+json");
        }

        return request;
    }

    // WHY: The host starts work of its own on the context of the request, or an ambient transaction, before the
    // provider is reached, and abandons it after the endpoint returned.
    private sealed class HostUnitFilter : IStartupFilter
    {
        private readonly string _unit;
        private int _entered;

        public HostUnitFilter(
            string unit
        )
        {
            _unit = unit;
        }

        internal bool Enabled { get; set; }
        internal int Entered => Volatile.Read(ref _entered);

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
                return;
            }

            Interlocked.Increment(ref _entered);
            var db = http.RequestServices.GetRequiredService<HostContext>();
            switch (_unit)
            {
                case "ambient":
                    {
                        using var scope = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled);
                        await next(http);
                        break;
                    }

                case "context":
                    {
                        await using var transaction = await db.Database.BeginTransactionAsync(http.RequestAborted);
                        await next(http);
                        break;
                    }

                default:
                    {
                        var row = await db
                            .Set<ScimResourceRecord>()
                            .FirstAsync(http.RequestAborted);

                        db.Entry(row)
                            .State = EntityState.Modified;

                        await next(http);
                        break;
                    }
            }
        }
    }
}
