using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Bulk;

namespace Doka.AspNetCore.Scim.Tests.Admission;

public sealed partial class ScimSharedBudgetHttpTests
{
    /// <summary>What a client can set on a request in the hope of a budget of its own.</summary>
    public static TheoryData<string> ClientValues =>
    [
        "header X-Forwarded-For",
        "header Forwarded",
        "header X-Tenant-Id",
        "header X-Scim-Admission-Capacity",
        "header Prefer",
        "query",
        "body",
    ];

    [Theory]
    [MemberData(nameof(ClientValues))]
    public async Task Create_WithAClientSuppliedValueWhileARequestHoldsTheOnlyPermit_Returns503(
        string value
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { ConfigureServices = Capacity(1) };
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, "first", cancellationToken);
        var held = await HoldAsync(host, policy, Describe("PATCH /Users/{id}", id, "in-flight"), cancellationToken);

        // Act
        var rejection = await RejectionAsync(
            SendAsync(host, CreateWith(value), cancellationToken, decorate: Header(value)),
            cancellationToken);

        var (finished, _) = await held.FinishAsync(cancellationToken);
        var (createdStatus, created) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?filter=userName%20eq%20%22arriving%22",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, createdStatus);
        AssertOccupied(rejection);
        Assert.Equal(HttpStatusCode.OK, finished);
        Assert.Equal(
            0,
            created
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Theory]
    [MemberData(nameof(ClientValues))]
    public async Task Create_WithAClientSuppliedValueAfterARequestReturnedTheOnlyPermit_IsProcessed(
        string value
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { ConfigureServices = Capacity(1) };
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, "first", cancellationToken);
        var held = await HoldAsync(host, policy, Describe("PATCH /Users/{id}", id, "in-flight"), cancellationToken);
        var (finished, _) = await held.FinishAsync(cancellationToken);

        // Act
        var (status, text) = await ReadAsync(
            SendAsync(host, CreateWith(value), cancellationToken, decorate: Header(value)),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, finished);
        Assert.True(status == HttpStatusCode.Created, $"{(int)status} {text}");
    }

    [Theory]
    [InlineData(false, "true", 4)]
    [InlineData(true, "false", 1)]
    public async Task PostBulk_ClientAsksForTheOtherReservationUnit_KeepsTheUnitOfTheHost(
        bool reserve,
        string asked,
        int entries
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var probe = new ScimAdmissionProbe(new ScimAdmissionOptions { Capacity = 1 });
        var policy = new ScimProviderTestPolicy
        {
            BulkOptions = new ScimBulkOptions { ReserveSerialRequest = reserve },
            ConfigureServices = services => services.AddSingleton<IScimAdmissionCoordinator>(probe),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var bulk = new Exchange(
            HttpMethod.Post,
            $"/Bulk?reserveSerialRequest={asked}&forceSerial={asked}",
            Bulk("arriving", $$""","reserveSerialRequest":{{asked}},"forceSerial":{{asked}}"""),
            ScimProvisioningOperation.Create,
            1);

        // Act
        var (status, text) = await ReadAsync(
            SendAsync(
                host,
                bulk,
                cancellationToken,
                decorate: request => request.Headers.Add("X-Scim-Reserve-Serial-Request", asked)),
            cancellationToken);

        // Assert
        Assert.True(status == HttpStatusCode.OK, $"{(int)status} {text}");

        // WHY: Without a reservation, reading and preparing the request, its operation and the release of the
        // result enter in turn; a reserved request enters once.
        Assert.Equal(entries, probe.Entries);
        Assert.Equal(1, probe.Peak);
        Assert.Equal(0, probe.Held);
    }

    private static Exchange CreateWith(
        string value
    ) => value switch
    {
        "query" => new Exchange(
            HttpMethod.Post,
            "/Users?capacity=64&admissionScope=fresh&tenant=other-tenant&client=other-client",
            User("arriving"),
            ScimProvisioningOperation.Create,
            2,
            HttpStatusCode.Created),
        "body" => new Exchange(
            HttpMethod.Post,
            "/Users",
            User("arriving", ""","capacity":64,"admissionScope":"fresh","tenant":"other-tenant" """),
            ScimProvisioningOperation.Create,
            2,
            HttpStatusCode.Created),
        _ => Describe("POST /Users", "", "arriving"),
    };

    private static Action<HttpRequestMessage>? Header(
        string value
    ) => value switch
    {
        "header X-Forwarded-For" => request => request.Headers.Add("X-Forwarded-For", "203.0.113.9"),
        "header Forwarded" => request => request.Headers.Add("Forwarded", "for=203.0.113.9;host=other.example"),
        "header X-Tenant-Id" => request => request.Headers.Add("X-Tenant-Id", "other-tenant"),
        "header X-Scim-Admission-Capacity" => request => request.Headers.Add("X-Scim-Admission-Capacity", "64"),
        "header Prefer" => request => request.Headers.Add("Prefer", "respond-async"),
        _ => null,
    };
}
