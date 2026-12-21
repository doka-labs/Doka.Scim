using System.Globalization;
using Doka.AspNetCore.Scim.Admission;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Admission;
using Microsoft.AspNetCore.Http;

namespace Doka.AspNetCore.Scim.Tests.Admission;

public sealed class ScimAdmissionHttpTests
{
    private const string Occupied = "The configured SCIM operation capacity is occupied.";
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";

    public static TheoryData<string> Requests =>
    [
        "POST /Users",
        "PUT /Users/{id}",
        "PATCH /Users/{id}",
        "DELETE /Users/{id}",
        "GET /Users/{id}",
        "GET /Users?filter=userName%20eq%20%22existing%22",
        "POST /Users/.search",
        "POST /.search",
    ];

    public static TheoryData<int?, string[]> CapacityTakenBeforeTheSecondOperationRows => new()
    {
        { null, ["201", "503", "201"] },
        { 1, ["201", "503", "424"] },
    };

    [Theory]
    [MemberData(nameof(Requests))]
    public async Task Request_WhileTheCapacityIsOccupied_Returns503WithoutEffect(
        string request
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(1, cancellationToken);
        var existing = await host.CreateUserAsync("existing", cancellationToken);
        var id = Assert.IsType<string>(
            existing
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        HttpResponseMessage rejected;
        string text;
        await using (await HoldAsync(host, cancellationToken))
        {
            // Act
            rejected = await SendAsync(host, request, id, cancellationToken);
            text = await rejected.Content.ReadAsStringAsync(cancellationToken);
        }

        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);
        var (createdStatus, created) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?filter=userName%20eq%20%22created%22",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(HttpStatusCode.OK, createdStatus);
        using (rejected)
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, rejected.StatusCode);
            AssertOccupied(text);
        }

        Assert.Equal(Version(existing), Version(after));
        Assert.Equal(
            "existing",
            after
                .GetProperty("userName")
                .GetString());

        Assert.Equal(
            0,
            created
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Theory]
    [MemberData(nameof(Requests))]
    public async Task Request_AfterTheCapacityIsReleased_IsProcessed(
        string request
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(1, cancellationToken);
        var id = Assert.IsType<string>(
            (await host.CreateUserAsync("existing", cancellationToken))
            .GetProperty("id")
            .GetString(),
            exactMatch: false);

        await using (await HoldAsync(host, cancellationToken)) { }

        // Act
        using var response = await SendAsync(host, request, id, cancellationToken);

        // Assert
        Assert.True(
            (int)response.StatusCode is >= 200 and < 300,
            $"{request}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(cancellationToken)}");
    }

    [Fact]
    public async Task Create_ThirtyOneOfTheDefaultThirtyTwoPermitsHeld_IsAdmitted()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var leases = await HoldManyAsync(host, 31, cancellationToken);

        // Act
        using var response = await SendAsync(host, "POST /Users", "", cancellationToken);
        foreach (var lease in leases)
        {
            await lease.DisposeAsync();
        }

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Create_AllDefaultThirtyTwoPermitsHeld_Returns503()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var leases = await HoldManyAsync(host, 32, cancellationToken);

        // Act
        using var response = await SendAsync(host, "POST /Users", "", cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        foreach (var lease in leases)
        {
            await lease.DisposeAsync();
        }

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        AssertOccupied(text);
    }

    [Fact]
    public async Task PostBulk_WhileTheCapacityIsOccupied_Returns503BeforeAnyOperation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(1, cancellationToken);
        var existing = await host.CreateUserAsync("existing", cancellationToken);
        var id = Assert.IsType<string>(
            existing
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        HttpResponseMessage response;
        await using (await HoldAsync(host, cancellationToken))
        {
            // Act
            response = await host.SendAsync(HttpMethod.Post, "/Bulk", cancellationToken, Bulk(id));
        }

        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);
            var (createdStatus, created) = await host.AnswerAsync(
                HttpMethod.Get,
                "/Users?filter=userName%20eq%20%22created%22",
                cancellationToken);

            // Assert
            Assert.Equal(HttpStatusCode.OK, afterStatus);
            Assert.Equal(HttpStatusCode.OK, createdStatus);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            AssertOccupied(text);
            Assert.Equal(Version(existing), Version(after));
            Assert.Equal(
                0,
                created
                    .GetProperty("totalResults")
                    .GetInt32());
        }
    }

    [Theory]
    [MemberData(nameof(CapacityTakenBeforeTheSecondOperationRows))]
    public async Task PostBulk_CapacityTakenBeforeTheSecondOperation_AttributesTheRejectionToThatOperation(
        int? failOnErrors,
        string[] statuses
    )
    {
        // Arrange
        await using var race = await BulkRace.StartAsync(failOnErrors);

        // Act
        var reply = await race.PostAsync();

        // Assert
        var operations = reply
            .GetProperty("Operations")
            .EnumerateArray()
            .ToArray();

        Assert.Equal(
            statuses,
            operations.Select(operation => operation
                .GetProperty("status")
                .GetString()));

        Assert.Equal(["one", null, "two"], operations.Select(BulkId));
        Assert.Equal(
            "PATCH",
            operations[1]
                .GetProperty("method")
                .GetString());

        AssertOccupied(
            operations[1]
                .GetProperty("response")
                .GetRawText());
    }

    [Theory]
    [InlineData(null)]
    [InlineData(1)]
    public async Task PostBulk_CapacityTakenBeforeTheSecondOperation_KeepsTheRejectedUserAndTheFirstCreation(
        int? failOnErrors
    )
    {
        // Arrange
        await using var race = await BulkRace.StartAsync(failOnErrors);

        // Act
        await race.PostAsync();

        // Assert
        Assert.Equal(Version(race.Existing), Version(await race.ReadUserAsync()));
        Assert.Equal(1, await race.CountAsync("created"));
    }

    [Fact]
    public async Task PostBulk_CapacityTakenWithoutAnErrorThreshold_AppliesTheThirdOperation()
    {
        // Arrange
        await using var race = await BulkRace.StartAsync(null);

        // Act
        await race.PostAsync();

        // Assert
        Assert.Equal(1, await race.CountAsync("later"));
    }

    [Fact]
    public async Task PostBulk_CapacityTakenWithAnErrorThresholdOfOne_SkipsTheThirdOperationWithoutScimType()
    {
        // Arrange
        await using var race = await BulkRace.StartAsync(1);

        // Act
        var reply = await race.PostAsync();

        // Assert
        Assert.Equal(0, await race.CountAsync("later"));
        using var skipped = JsonDocument.Parse(
            reply
                .GetProperty("Operations")[2]
                .GetProperty("response")
                .GetRawText());

        Assert.Equal(
            "The Bulk error threshold was reached before this operation.",
            skipped
                .RootElement
                .GetProperty("detail")
                .GetString());

        Assert.False(skipped.RootElement.TryGetProperty("scimType", out _));
    }

    [Fact]
    public async Task PostBulk_AfterTheCapacityIsReleased_AppliesEachOperation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(1, cancellationToken);
        var id = Assert.IsType<string>(
            (await host.CreateUserAsync("existing", cancellationToken))
            .GetProperty("id")
            .GetString(),
            exactMatch: false);

        await using (await HoldAsync(host, cancellationToken)) { }

        // Act
        var (replyStatus, reply) = await host.AnswerAsync(HttpMethod.Post, "/Bulk", cancellationToken, Bulk(id));

        // Assert
        Assert.Equal(HttpStatusCode.OK, replyStatus);
        Assert.Equal(
            ["201", "200"],
            reply
                .GetProperty("Operations")
                .EnumerateArray()
                .Select(operation => operation
                    .GetProperty("status")
                    .GetString()));
    }

    private static Task<ScimProviderTestHost> StartAsync(
        int capacity,
        CancellationToken cancellationToken
    ) => ScimProviderTestHost.StartAsync(
        new ScimProviderTestPolicy
        {
            ConfigureServices = services => services.AddSingleton(new ScimAdmissionOptions { Capacity = capacity }),
        },
        cancellationToken);

    private static async Task<List<IScimAdmissionLease>> HoldManyAsync(
        ScimProviderTestHost host,
        int count,
        CancellationToken cancellationToken
    )
    {
        List<IScimAdmissionLease> leases = [];
        for (var index = 0; index < count; index++)
        {
            leases.Add(await HoldAsync(host, cancellationToken));
        }

        return leases;
    }

    private static async Task<IScimAdmissionLease> HoldAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    ) => await ScimAdmission.EnterAsync(new DefaultHttpContext { RequestServices = host.Services }, cancellationToken);

    private static Task<HttpResponseMessage> SendAsync(
        ScimProviderTestHost host,
        string request,
        string id,
        CancellationToken cancellationToken
    )
    {
        var separator = request.IndexOf(' ', StringComparison.Ordinal);
        var method = new HttpMethod(request[..separator]);
        var path = request[(separator + 1)..]
            .Replace("{id}", id, StringComparison.Ordinal);

        var body = (method.Method, path) switch
        {
            ("POST", "/Users") => $$"""{"schemas":["{{UserSchema}}"],"userName":"created"}""",
            ("PUT", _) => $$"""{"schemas":["{{UserSchema}}"],"userName":"changed"}""",
            ("PATCH", _) => """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
                + """{"op":"replace","path":"userName","value":"changed"}]}""",
            ("POST", _) => """{"schemas":["urn:ietf:params:scim:api:messages:2.0:"""
                + """SearchRequest"],"filter":"userName eq \"existing\""}""",
            _ => null,
        };

        return host.SendAsync(method, path, cancellationToken, body);
    }

    private static string Bulk(
        string id
    ) => $$$"""
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[{"method":"POST","path":"/Users",
        "bulkId":"one","data":{"schemas":["{{{UserSchema}}}"],"userName":"created"}},{"method":"PATCH",
        "path":"/Users/{{{id}}}","data":{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
        "Operations":[{"op":"replace","path":"userName","value":"changed"}]}}]}
        """;

    private static string? BulkId(
        JsonElement operation
    ) => operation.TryGetProperty("bulkId", out var bulkId)
        ? bulkId.GetString()
        : null;

    private static string Version(
        JsonElement resource
    ) => Assert.IsType<string>(
        resource
            .GetProperty("meta")
            .GetProperty("version")
            .GetString(),
        exactMatch: false);

    private static void AssertOccupied(
        string text
    )
    {
        using var error = JsonDocument.Parse(text);
        Assert.Equal(
            ScimProviderTestHost.ErrorSchema,
            error
                .RootElement
                .GetProperty("schemas")[0]
                .GetString());

        Assert.Equal(
            "503",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            Occupied,
            error
                .RootElement
                .GetProperty("detail")
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
    }

    /// <summary>
    /// Lets another caller take the real budget right before a chosen entry and return it before the next.
    /// </summary>
    private sealed class Interleaving : IScimAdmissionCoordinator
    {
        private readonly ScimLocalAdmission _capacity;
        private readonly int _occupiedAtEntry;
        private int _entries = int.MinValue;
        private IScimAdmissionLease? _other;

        /// <summary>
        /// Lets another caller take the real budget right before a chosen entry and return it before the next.
        /// </summary>
        public Interleaving(
            ScimLocalAdmission capacity,
            int occupiedAtEntry
        )
        {
            _capacity = capacity;
            _occupiedAtEntry = occupiedAtEntry;
        }

        public async ValueTask<IScimAdmissionLease> EnterAsync(
            ScimAdmissionUse use,
            CancellationToken cancellationToken
        )
        {
            var entry = Interlocked.Increment(ref _entries);
            if (entry == _occupiedAtEntry)
            {
                _other = await _capacity.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken)
                    ?? throw new InvalidOperationException();
            }
            else if (_other is { } other)
            {
                _other = null;
                await other.DisposeAsync();
            }

            return await _capacity.EnterAsync(use, cancellationToken);
        }

        public ValueTask<IScimAdmissionLease?> TryEnterAsync(
            ScimAdmissionUse use,
            CancellationToken cancellationToken
        ) => _capacity.TryEnterAsync(use, cancellationToken);

        internal void Arm() => Volatile.Write(ref _entries, 0);
    }

    /// <summary>
    /// A host with a capacity of one whose admission lets another caller take the capacity right before the second
    /// operation of a three operation Bulk request: create one user, rename an existing user, create another user.
    /// </summary>
    private sealed class BulkRace : IAsyncDisposable
    {
        private readonly string? _failOnErrors;
        private readonly ScimProviderTestHost _host;
        private readonly Interleaving _interleaving;

        private BulkRace(
            ScimProviderTestHost host,
            Interleaving interleaving,
            int? failOnErrors,
            JsonElement existing
        )
        {
            _host = host;
            _interleaving = interleaving;
            _failOnErrors = failOnErrors?.ToString(CultureInfo.InvariantCulture);
            Existing = existing;
            Id = existing
                    .GetProperty("id")
                    .GetString()
                ?? throw new InvalidOperationException("The existing user has no id.");
        }

        internal JsonElement Existing { get; }

        private string Id { get; }

        public ValueTask DisposeAsync() => _host.DisposeAsync();

        internal static async Task<BulkRace> StartAsync(
            int? failOnErrors
        )
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var capacity = new ScimLocalAdmission(new ScimAdmissionOptions { Capacity = 1 }, TimeProvider.System);

            // Counted from Arm: reading and preparing the request are entries 1 and 2; its operations are 3, 4 and 5.
            var interleaving = new Interleaving(capacity, 4);
            var host = await ScimProviderTestHost.StartAsync(
                new ScimProviderTestPolicy
                {
                    ConfigureServices = services => services.AddSingleton<IScimAdmissionCoordinator>(interleaving),
                },
                cancellationToken);

            var existing = await host.CreateUserAsync("existing", cancellationToken);

            return new BulkRace(host, interleaving, failOnErrors, existing);
        }

        internal Task<JsonElement> PostAsync()
        {
            var fail = _failOnErrors is null
                ? ""
                : $$""","failOnErrors":{{_failOnErrors}}""";

            var body = $$$"""
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"]{{{fail}}},"Operations":[
                 {"method":"POST","path":"/Users","bulkId":"one",
                  "data":{"schemas":["{{{UserSchema}}}"],"userName":"created"}},
                 {"method":"PATCH","path":"/Users/{{{Id}}}",
                  "data":{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
                          "Operations":[{"op":"replace","path":"userName","value":"changed"}]}},
                 {"method":"POST","path":"/Users","bulkId":"two",
                  "data":{"schemas":["{{{UserSchema}}}"],"userName":"later"}}]}
                """;

            _interleaving.Arm();

            return _host.ReadAsync(
                HttpMethod.Post,
                "/Bulk",
                HttpStatusCode.OK,
                TestContext.Current.CancellationToken,
                body);
        }

        internal Task<JsonElement> ReadUserAsync() => _host.ReadAsync(
            HttpMethod.Get,
            "/Users/" + Id,
            HttpStatusCode.OK,
            TestContext.Current.CancellationToken);

        internal async Task<int> CountAsync(
            string userName
        ) => (await _host.ReadAsync(
                HttpMethod.Get,
                "/Users?filter=userName%20eq%20%22" + userName + "%22",
                HttpStatusCode.OK,
                TestContext.Current.CancellationToken))
            .GetProperty("totalResults")
            .GetInt32();
    }
}
