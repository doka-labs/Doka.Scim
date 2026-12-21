using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.AspNetCore.Scim.Tests.Rest;
using Doka.Scim.Protocol.Admission;

namespace Doka.AspNetCore.Scim.Tests.Channels;

/// <summary>
/// A channel serves one kind of input: a SCIM request may only run as a SCIM channel, a REST request only as a REST
/// channel and a file only as a file channel; any other mapping is refused with 403 and logged.
/// </summary>
public sealed class ScimChannelKindTests
{
    private const string RestOnly = "rest-only";

    private const string Bob = """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"bob"}""";

    private const string BulkCreate = """
        {"method":"POST","path":"/Users","bulkId":"b",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"bob"}}
        """;

    [Theory]
    [InlineData("GET", "/Users")]
    [InlineData("POST", "/Users")]
    [InlineData("POST", "/Bulk")]
    public async Task ScimRequest_MappedToARestChannel_Returns403AndLogsTheMismatch(
        string method,
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        var policy = new ScimProviderTestPolicy
        {
            Log = log,
            ExtraChannels = catalog =>
            [
                new ScimChannel(
                    RestOnly,
                    ScimChannelKind.Rest,
                    ScimTestChannels.All,
                    [],
                    catalog
                        .ResourceTypes
                        .Select(ScimTestChannels.Full)
                        .ToList())
                {
                    TenantId = ScimProviderTestPolicy.TenantId,
                },
            ],
            ChannelOf = _ => RestOnly,
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        var body = (method, path) switch
        {
            ("POST", "/Bulk") => ScimChannelHttp.Bulk(BulkCreate),
            ("POST", _) => Bob,
            _ => null,
        };

        var (status, _) = await host.AnswerAsync(new HttpMethod(method), path, cancellationToken, body);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Contains(log.Entries, entry => entry is { EventId: 4042, Level: LogLevel.Warning });
        policy.ChannelOf = null;
        Assert.Equal(
            0,
            (await host.ReadAsync(HttpMethod.Get, "/Users", HttpStatusCode.OK, cancellationToken))
            .GetProperty("totalResults")
            .GetInt32());
    }

    [Theory]
    [InlineData("GET", null)]
    [InlineData("PUT", """{"personnelNumber":"P-1","login":"alice"}""")]
    public async Task RestRequest_MappedToAScimChannel_Returns403ProblemAndLogsTheMismatch(
        string method,
        string? body
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        var policy = new ScimProviderTestPolicy { Log = log };
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        policy.ChannelOf = _ => ScimProviderTestPolicy.TenantId;

        // Act
        var answer = await host.SendAsync(new HttpMethod(method), "/users/P-1", cancellationToken, body);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, answer.Status);
        Assert.Equal("application/problem+json", answer.MediaType);
        Assert.Contains(log.Entries, entry => entry is { EventId: 4042, Level: LogLevel.Warning });
        Assert.Equal(0, await host.CountScimUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task FileRun_AsARestChannel_Throws403AndLogsTheMismatch()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        var policy = new ScimProviderTestPolicy { Log = log };
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        var channel = new ScimFileChannel(
            ScimRestTestHost.RestChannel,
            new ScimFileResource(
                new ScimImportMap(
                    ScimIdentityResourceTypes.User,
                    [new ScimImportField(["login"], new ScimFilterPath(null, "userName", null))]),
                ["number"]),
            ScimSourceRemoval.Deactivate);

        // Act
        Exception? error;
        await using (var scope = host.Scim.Services.CreateAsyncScope())
        {
            error = await Record.ExceptionAsync(() => channel.RunAsync(
                new ScimFileRunHost(
                    new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "importer")], "job")),
                    scope.ServiceProvider,
                    new ScimResourceCatalog([ScimIdentityResourceTypes.User]),
                    new ScimLocalAdmission(new ScimAdmissionOptions(), TimeProvider.System)),
                new ScimSourceSnapshot(
                    ScimSourceRow.ReadJsonArray("""[{"number":"1","login":"bob"}]"""u8.ToArray()),
                    []),
                ScimSourceSyncMode.Changes,
                cancellationToken));
        }

        // Assert
        Assert.Equal(
            ScimHttpStatusCodes.Forbidden,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Contains(log.Entries, entry => entry is { EventId: 4042, Level: LogLevel.Warning });
        Assert.Equal(0, await host.CountScimUsersAsync(cancellationToken));
    }
}
