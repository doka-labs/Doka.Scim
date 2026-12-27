using System.Buffers;
using Doka.AspNetCore.Scim.Credentials;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Credentials;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;

namespace Doka.AspNetCore.Scim.Tests.Credentials;

/// <summary>
///     Device credentials against everything the host reports: log entries of every level with their exceptions and
///     scopes, activities with their tags and events, and error responses.
/// </summary>
public sealed class ScimDeviceDiagnosticsTests
{
    private const string PassKeyDigits = "739215";
    private const string VoucherBody = "QUJDREVGR0hJSktM";
    private const string RejectedVoucherBody = "TU5PUFFSU1RVVldY";
    private const string Irk = "AFCDEFFEDCBA9876543210ABCDEF0123";

    [Fact]
    public async Task PostDevice_AcceptedPassKey_LeavesNoKeyInTheDiagnostics()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await DiagnosticHost.StartAsync(cancellationToken);

        // Act
        using var created = await host.PostAsync(PassKeyDevice(PassKeyDigits), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        AssertNumberAbsent(host, PassKeyDigits);
    }

    [Fact]
    public async Task PostDevice_RejectedPassKey_LeavesNoKeyInTheDiagnosticsAndTheError()
    {
        // Arrange
        const string rejectedKey = "9" + PassKeyDigits;
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await DiagnosticHost.StartAsync(cancellationToken);

        // Act
        using var rejected = await host.PostAsync(PassKeyDevice(rejectedKey), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        ScimWholeNumber.AssertAbsent(rejectedKey, await rejected.Content.ReadAsStringAsync(cancellationToken));
        AssertNumberAbsent(host, rejectedKey);
    }

    [Fact]
    public async Task GetDevice_DisclosedPassKey_LeavesNoKeyInTheDiagnostics()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await DiagnosticHost.StartAsync(cancellationToken);
        using var created = await host.PostAsync(PassKeyDevice(PassKeyDigits), cancellationToken);
        created.EnsureSuccessStatusCode();

        // Act
        using var read = await host.Client.GetAsync("Devices", cancellationToken);

        // Assert
        Assert.Contains(
            PassKeyDigits,
            await read.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);

        AssertNumberAbsent(host, PassKeyDigits);
    }

    [Fact]
    public async Task PostDevice_AcceptedVoucher_LeavesNoVoucherInTheDiagnostics()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await DiagnosticHost.StartAsync(cancellationToken);

        // Act
        using var created = await host.PostAsync(VoucherDevice(Voucher(VoucherBody)), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        AssertAbsent(host, VoucherBody);
    }

    [Fact]
    public async Task PatchDevice_RejectedVoucher_LeavesNoVoucherInTheDiagnosticsAndTheError()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await DiagnosticHost.StartAsync(cancellationToken);
        using var created = await host.PostAsync(VoucherDevice(Voucher(VoucherBody)), cancellationToken);
        created.EnsureSuccessStatusCode();

        // Act
        using var rejected = await host.ReplaceVoucherAsync(
            created,
            "-----BEGIN CERTIFICATE-----\n" + RejectedVoucherBody + "\n-----END CERTIFICATE-----",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.DoesNotContain(
            RejectedVoucherBody,
            await rejected.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);

        AssertAbsent(host, RejectedVoucherBody);
    }

    [Theory]
    [InlineData(false, ScimDeliveryProgress.Confirmed)]
    [InlineData(true, ScimDeliveryProgress.Retrying)]
    public async Task DispatchAsync_VoucherHandedToTheOwner_LeavesNoVoucherInTheDiagnostics(
        bool ownerFails,
        ScimDeliveryProgress expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await DiagnosticHost.StartAsync(cancellationToken);
        host.Owner.Fails = ownerFails;
        using var created = await host.PostAsync(VoucherDevice(Voucher(VoucherBody)), cancellationToken);
        created.EnsureSuccessStatusCode();

        // Act
        var progress = await host.DispatchAsync(cancellationToken);

        // Assert
        Assert.Equal(expected, progress);
        Assert.Equal(Voucher(VoucherBody), host.Owner.Received);
        AssertAbsent(host, VoucherBody);
    }

    [Fact]
    public async Task PostDevice_IrkOfAnotherDevice_NamesNeitherTheKeyNorTheOtherDevice()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await DiagnosticHost.StartAsync(cancellationToken);
        using var first = await host.PostAsync(ResolvableDevice("42:00:00:9F:7F:AA"), cancellationToken);
        first.EnsureSuccessStatusCode();
        var other = await DiagnosticHost.IdOfAsync(first, cancellationToken);
        host.Diagnostics.Clear();

        // Act
        using var refused = await host.PostAsync(ResolvableDevice("42:00:01:09:CB:19"), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var body = await refused.Content.ReadAsStringAsync(cancellationToken);
        Assert.DoesNotContain(Irk, body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(other, body, StringComparison.OrdinalIgnoreCase);
        AssertAbsent(host, Irk);
        AssertAbsent(host, other);
    }

    private static void AssertAbsent(
        DiagnosticHost host,
        string secret
    ) => Assert.DoesNotContain(secret, Report(host), StringComparison.OrdinalIgnoreCase);

    private static void AssertNumberAbsent(
        DiagnosticHost host,
        string number
    ) => ScimWholeNumber.AssertAbsent(number, Report(host));

    private static string Report(
        DiagnosticHost host
    )
    {
        var report = host.Diagnostics.Report();

        // WHY: An empty capture would pass every absence check, so the capture must hold the database commands of the
        // write and the activity of the operation.
        Assert.Contains("INSERT INTO", report, StringComparison.Ordinal);
        Assert.NotEmpty(host.Diagnostics.Activities);

        return report;
    }

    private static string Voucher(
        string body
    ) => "-----BEGIN OWNERSHIP VOUCHER-----\n" + body + "\n-----END OWNERSHIP VOUCHER-----";

    private static string VoucherDevice(
        string voucher
    ) => $$$"""
        {"schemas":["{{{ScimSchemaUris.Device}}}","{{{ScimSchemaUris.FidoDeviceOnboard}}}"],"active":true,
         "{{{ScimSchemaUris.FidoDeviceOnboard}}}":{"fdoVoucher":{{{JsonSerializer.Serialize(voucher)}}} } }
        """;

    private static string PassKeyDevice(
        string key
    ) => BluetoothDevice(
        "02:00:00:00:00:01",
        string.Empty,
        ScimSchemaUris.PairingPassKey,
        ",\"" + ScimSchemaUris.PairingPassKey + "\":{\"key\":" + key + "}");

    private static string ResolvableDevice(
        string address
    ) => BluetoothDevice(
        address,
        "\"isRandom\":true,\"irk\":\"" + Irk + "\",",
        ScimSchemaUris.PairingNull,
        string.Empty);

    private static string BluetoothDevice(
        string address,
        string identity,
        string method,
        string pairing
    ) => $$$"""
        {"schemas":["{{{ScimSchemaUris.Device}}}","{{{ScimSchemaUris.Ble}}}"],"active":true,
         "{{{ScimSchemaUris.Ble}}}":{{{{identity}}}"deviceMacAddress":"{{{address}}}","versionSupport":["5.4"],
         "pairingMethods":["{{{method}}}"]{{{pairing}}} } }
        """;

    private sealed class DiagnosticHost : IAsyncDisposable
    {
        private static readonly ScimProvisioningScope s_scope = new("tenant", "network", "operator");
        private readonly WebApplication _app;
        private readonly SqliteConnection _connection;
        private readonly AsyncServiceScope _scope;

        private DiagnosticHost(
            SqliteConnection connection
        )
        {
            _connection = connection;
            var builder = WebApplication.CreateBuilder();
            builder.Services.AddScimTestBudget();
            builder
                .Logging
                .ClearProviders()
                .SetMinimumLevel(LogLevel.Trace)
                .AddFilter(null, LogLevel.Trace)
                .AddProvider(Diagnostics);

            builder.Services.AddScimTestChallenge();
            builder
                .WebHost
                .UseKestrel()
                .UseUrls("http://127.0.0.1:0");

            var services = builder.Services;
            services.AddSingleton<IScimProvisioningAccessResolver>(new Access(s_scope));
            services.AddSingleton<IScimUserNamePreparation, ScimUserNamePreparation>();
            services.AddDbContext<DbContext>(options => options.UseSqlite(connection, sqlite => sqlite.UseScim()));
            services
                .AddScimTestTransport()
                .AddScimResourceStore<DbContext>();

            services.AddSingleton<IDataProtectionProvider>(new ScimReplaceableKeyRing());
            services.AddSingleton<IScimDeviceCredentialProtection, ScimDeviceCredentialProtection>();
            services.AddSingleton<IScimDeviceCredentialDisclosure>(new Disclosure());
            services.AddSingleton<IScimFdoTransferProtection, ScimFdoTransferProtection>();
            services.AddSingleton<IScimManufacturerIrkCodec, HexCodec>();
            services.AddSingleton<IScimIndexKeyProtection, IndexKeys>();
            services.AddScimTestChannels(new ScimResourceCatalog([ScimDeviceResourceTypes.Device]), "tenant");
            services.AddSingleton(Owner);
            services.AddScimFdoOwner<DbContext, VoucherOwner>(
                new ScimFdoOwnerRoute("tenant", "network", "owner", "handoff", 1));

            _app = builder.Build();
            _app.Use(async (http, next) =>
            {
                http.User = new ClaimsPrincipal(
                    new ClaimsIdentity([new Claim(ClaimTypes.Name, s_scope.ActorId)], "fixture"));

                await next();
            });

            _app.MapScimIdentities(resourceTypes: [ScimDeviceResourceTypes.Device]);
            _scope = _app.Services.CreateAsyncScope();
        }

        internal ScimDiagnosticCapture Diagnostics { get; } = new();

        internal VoucherOwner Owner { get; } = new();

        internal HttpClient Client { get; } = new() { Timeout = Timeout.InfiniteTimeSpan };

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _scope.DisposeAsync();
            await _app.StopAndDisposeAsync();
            await _connection.DisposeAsync();
            Diagnostics.Dispose();
        }

        internal static async Task<DiagnosticHost> StartAsync(
            CancellationToken cancellationToken
        )
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync(cancellationToken);
            var host = new DiagnosticHost(connection);
            await host
                ._scope
                .ServiceProvider
                .GetRequiredService<DbContext>()
                .Database
                .EnsureCreatedAsync(cancellationToken);

            await host._app.StartAsync(cancellationToken);
            host.Client.BaseAddress = new Uri(host._app.Urls.Single());

            return host;
        }

        internal static async Task<string> IdOfAsync(
            HttpResponseMessage created,
            CancellationToken cancellationToken
        )
        {
            using var document = JsonDocument.Parse(await created.Content.ReadAsStringAsync(cancellationToken));

            return document
                    .RootElement
                    .GetProperty("id")
                    .GetString()
                ?? throw new InvalidOperationException("The device has no id.");
        }

        internal async Task<HttpResponseMessage> PostAsync(
            string body,
            CancellationToken cancellationToken
        )
        {
            using var content = new StringContent(body, Encoding.UTF8, "application/scim+json");

            return await Client.PostAsync("Devices", content, cancellationToken);
        }

        internal async Task<HttpResponseMessage> ReplaceVoucherAsync(
            HttpResponseMessage created,
            string voucher,
            CancellationToken cancellationToken
        )
        {
            var body = $$"""
                {"schemas":["{{ScimMessageUris.PatchOp}}"],"Operations":[
                 {"op":"replace","path":"{{ScimSchemaUris.FidoDeviceOnboard}}:fdoVoucher",
                  "value":{{JsonSerializer.Serialize(voucher)}}}]}
                """;

            using var content = new StringContent(body, Encoding.UTF8, "application/scim+json");

            return await Client.PatchAsync(
                "Devices/" + await IdOfAsync(created, cancellationToken),
                content,
                cancellationToken);
        }

        internal Task<ScimDeliveryProgress> DispatchAsync(
            CancellationToken cancellationToken
        ) => _app
            .Services
            .GetServices<IScimDeliveryRegistration>()
            .Single()
            .Resolve(_scope.ServiceProvider)
            .DispatchAsync(cancellationToken);
    }

    private sealed class Access : IScimProvisioningAccessResolver
    {
        private readonly ScimProvisioningScope _scope;

        public Access(
            ScimProvisioningScope scope
        )
        {
            _scope = scope;
        }

        public ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition resourceType,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimProvisioningAccess?>(
            new ScimProvisioningAccess(
                _scope,
                new Uri("https://devices.example"),
                _ => true,
                (_, _) => true,
                (_, _) => true));
    }

    private sealed class Disclosure : IScimDeviceCredentialDisclosure
    {
        public string GetRevision(
            ScimProvisioningScope scope
        ) => "1";

        public bool CanRead(
            ScimProvisioningScope scope,
            string resourceId,
            string schemaId,
            string attribute
        ) => true;
    }

    private sealed class HexCodec : IScimManufacturerIrkCodec
    {
        public int Decode(
            ReadOnlySpan<char> text,
            Span<byte> destination
        ) => Convert.FromHexString(text, destination, out _, out var count) == OperationStatus.Done
            ? count
            : 0;
    }

    private sealed class IndexKeys : IScimIndexKeyProtection
    {
        private readonly IDataProtector _keys = new EphemeralDataProtectionProvider().CreateProtector("index");

        public byte[] Protect(
            ScimIndexKeyBinding binding,
            byte[] operationalKey
        ) => _keys.Protect(operationalKey);

        public byte[] Unprotect(
            ScimIndexKeyBinding binding,
            byte[] envelope
        ) => _keys.Unprotect(envelope);
    }

    private sealed class VoucherOwner : IScimFdoOwner
    {
        internal bool Fails { get; set; }

        internal string? Received { get; private set; }

        public bool CanRepeatUnknown => true;

        public Task<bool> IsAuthorizedAsync(
            ScimTargetOperation operation,
            CancellationToken cancellationToken
        ) => Task.FromResult(true);

        public Task<ScimFdoOwnerResult> ImportAsync(
            ScimTargetOperation operation,
            ReadOnlyMemory<byte> voucherPem,
            CancellationToken cancellationToken
        )
        {
            Received = Encoding.UTF8.GetString(voucherPem.Span);

            return Fails
                ? throw new InvalidOperationException("The owner service is down.")
                : Task.FromResult(
                    new ScimFdoOwnerResult(
                        ScimTargetOutcome.Confirmed,
                        new ScimVerifiedTargetEffect(operation.MessageId, operation.Sequence, Guid.NewGuid())));
        }
    }
}
