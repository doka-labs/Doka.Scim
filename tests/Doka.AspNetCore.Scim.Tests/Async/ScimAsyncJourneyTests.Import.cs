using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Doka.AspNetCore.Scim.Events;
using Doka.Scim.Protocol.Admission;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string CustomerFile = "customer-file";
    private static readonly string[] s_patchSchemas = ["urn:ietf:params:scim:api:messages:2.0:PatchOp"];

    private static readonly DateTimeOffset s_importDayTwo = new(
        2026,
        1,
        2,
        3,
        4,
        5,
        TimeSpan.Zero);

    public static TheoryData<bool, bool> ImportCases { get; } = new()
    {
        { true, false },
        { false, false },
        { true, true },
        { false, true },
    };

    private static (bool FromHttp, bool Push)[] ImportCaseRows()
        => [(true, false), (false, false), (true, true), (false, true)];

    private static HashSet<string> EventUris(
        JsonElement configuration
    ) => configuration
        .GetProperty("securityEvents")
        .GetProperty("eventUris")
        .EnumerateArray()
        .Select(uri => uri.GetString() ?? string.Empty)
        .ToHashSet(StringComparer.Ordinal);

    private static string DisplayNamePatch(
        string value
    ) => JsonSerializer.Serialize(
        new
        {
            schemas = s_patchSchemas,
            Operations = new[]
            {
                new
                {
                    op = "replace",
                    path = "displayName",
                    value,
                },
            },
        });

    /// <summary>
    /// Starts the import host on day one behind a pinned loopback TLS listener (and a push receiver when pushing),
    /// reads the advertised event catalog, creates the base user through HTTP or the customer file, and consumes its
    /// create events.
    /// </summary>
    private async Task<ImportScenario> StartImportScenarioAsync(
        bool fromHttp,
        bool push,
        CancellationToken cancellationToken
    )
    {
        Client.Dispose();
        await App.DisposeAsync();
        var scenario = await ImportScenario.CreateAsync(_authority, push, cancellationToken);
        _authority.OriginalCapabilities = () => scenario.Subscriptions.Capabilities;
        await BeginImportHostAsync(scenario, s_importDayTwo.AddDays(-1), cancellationToken);
        scenario.Advertised = EventUris(await ReadImportCatalogAsync(cancellationToken));
        scenario.Id = fromHttp
            ? await CreateBaseUserOverHttpAsync(cancellationToken)
            : await CreateBaseUserThroughTheFileAsync(cancellationToken);

        return scenario;
    }

    /// <summary>
    /// Continues the scenario: consumes the create events and restarts on day two, keeping the user view.
    /// </summary>
    private async Task<ImportScenario> StartImportDayTwoAsync(
        bool fromHttp,
        bool push,
        CancellationToken cancellationToken
    )
    {
        var scenario = await StartImportScenarioAsync(fromHttp, push, cancellationToken);
        await ConsumeImportEventsAsync(scenario, cancellationToken);
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        await BeginImportHostAsync(scenario, s_importDayTwo, cancellationToken);
        using var priorRead = await SendAsync(HttpMethod.Get, "Users/" + scenario.Id, cancellationToken);
        RequireOutcome(HttpStatusCode.OK, priorRead.StatusCode);
        scenario.PriorTag = priorRead.Headers.ETag
            ?? throw new InvalidOperationException("The arranged value is no EntityTagHeaderValue.");

        if (scenario.PriorTag.IsWeak)
        {
            throw new InvalidOperationException("An arranged precondition does not hold.");
        }

        return scenario;
    }

    private Task BeginImportHostAsync(
        ImportScenario scenario,
        DateTimeOffset now,
        CancellationToken cancellationToken
    ) => StartAsync(
        new AsyncHostOptions
        {
            Clock = new ImportClock(now),
            Configure = builder =>
            {
                builder.WebHost.UseKestrel(options => options.Listen(
                    IPAddress.Loopback,
                    0,
                    listen => listen.UseHttps(scenario.Certificate)));

                string[] fileFields = ["externalId", "userName"];

                // WHY: The customer file shares its fields with the SCIM channel of the tenant, which the start
                // allows only with a rank for each writer; the SCIM channel of the test channels writes with rank 0.
                builder.Services.AddScimChannels(
                    new ScimResourceCatalog([ScimIdentityResourceTypes.User]),
                    channels => channels.Add(
                        new ScimChannel(
                            CustomerFile,
                            ScimChannelKind.File,
                            ScimChannelOperations.Read | ScimChannelOperations.Create | ScimChannelOperations.Replace,
                            [],
                            [
                                new ScimChannelResourceGrant(
                                    "User",
                                    fileFields,
                                    fileFields,
                                    fileFields.ToDictionary(field => field, _ => 0, StringComparer.Ordinal)),
                            ])
                        {
                            TenantId = "tenant",
                        }));

                builder.Services.AddSingleton<IScimPublicationSubscriptions>(scenario.Subscriptions);
                if (scenario.Receiver is not null)
                {
                    builder
                        .Services
                        .AddHttpClient("Doka.Scim.SET")
                        .ConfigurePrimaryHttpMessageHandler(scenario.ClientHandler);
                }
            },
            ClientHandler = scenario.ClientHandler(),
        },
        cancellationToken);

    private async Task<string> CreateBaseUserOverHttpAsync(
        CancellationToken cancellationToken
    )
    {
        using var written = await SendAsync(
            HttpMethod.Post,
            "Users",
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"public-user"}""",
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, written.StatusCode);

        return (await ReadAsync(written, cancellationToken))
            .GetProperty("id")
            .GetString()
            ?? throw new InvalidOperationException("The arranged value is missing.");
    }

    /// <summary>Creates the base user as the one record of the customer file, the main source of the tenant.</summary>
    private async Task<string> CreateBaseUserThroughTheFileAsync(
        CancellationToken cancellationToken
    )
    {
        await using var earlier = App.Services.CreateAsyncScope();
        var channel = new ScimFileChannel(
            CustomerFile,
            new ScimFileResource(
                new ScimImportMap(
                    ScimIdentityResourceTypes.User,
                    [new ScimImportField(["login"], new ScimFilterPath(null, "userName", null))]),
                ["number"]),
            ScimSourceRemoval.Deactivate);

        var report = await channel.RunAsync(
            new ScimFileRunHost(
                Authority.Principal("original"),
                earlier.ServiceProvider,
                new ScimResourceCatalog([ScimIdentityResourceTypes.User]),
                new ScimLocalAdmission(new ScimAdmissionOptions(), TimeProvider.System)),
            new ScimSourceSnapshot(
                ScimSourceRow.ReadJsonArray("""[{"number":"public-user","login":"public-user"}]"""u8.ToArray()),
                []),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        var created = Assert.Single(report.Results);
        RequireOutcome(ScimSourceSyncOutcome.Created, created.Outcome);

        return created.ResourceId ?? throw new InvalidOperationException("The arranged value is missing.");
    }

    private async Task<JsonElement> ReadImportCatalogAsync(
        CancellationToken cancellationToken
    )
    {
        using var response = await SendAsync(HttpMethod.Get, "ServiceProviderConfig", cancellationToken);
        response.EnsureSuccessStatusCode();

        return await ReadAsync(response, cancellationToken);
    }

    /// <summary>
    /// Per-test state of the import journey: TLS material, push receiver, subscriptions and the base user.
    /// </summary>
    private sealed class ImportScenario : IAsyncDisposable
    {
        private readonly ECDsa _tls;

        private ImportScenario(
            ECDsa tls,
            X509Certificate2 certificate,
            CsvSubscriptions subscriptions
        )
        {
            _tls = tls;
            Certificate = certificate;
            Subscriptions = subscriptions;
        }

        internal X509Certificate2 Certificate { get; }

        internal CsvSubscriptions Subscriptions { get; }

        internal ImportPushReceiver? Receiver { get; private set; }

        internal HashSet<string> Observed { get; } = new(StringComparer.Ordinal);

        internal HashSet<string> Advertised { get; set; } = new(StringComparer.Ordinal);

        internal string Id { get; set; } = string.Empty;

        internal EntityTagHeaderValue PriorTag { get; set; } = EntityTagHeaderValue.Any;

        public async ValueTask DisposeAsync()
        {
            if (Receiver is not null)
            {
                await Receiver.DisposeAsync();
            }

            Certificate.Dispose();
            _tls.Dispose();
        }

        internal static async Task<ImportScenario> CreateAsync(
            Authority authority,
            bool push,
            CancellationToken cancellationToken
        )
        {
            var tls = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var request = new CertificateRequest("CN=localhost", tls, HashAlgorithmName.SHA256);
            var names = new SubjectAlternativeNameBuilder();
            names.AddIpAddress(IPAddress.Loopback);
            request.CertificateExtensions.Add(names.Build());
            var scenario = new ImportScenario(
                tls,
                request.CreateSelfSigned(s_anchorNotBefore, s_anchorNotAfter),
                new CsvSubscriptions(authority));

            if (push)
            {
                scenario.Receiver = await ImportPushReceiver.StartAsync(
                    scenario.Certificate,
                    authority,
                    cancellationToken);
            }

            return scenario;
        }

        internal HttpClientHandler ClientHandler()
        {
            var pinned = Certificate.RawData;

            return new HttpClientHandler
            {
                AllowAutoRedirect = false,
                ServerCertificateCustomValidationCallback = (_, peer, _, errors) => peer is not null
                    && (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) == 0
                    && peer
                        .RawData
                        .AsSpan()
                        .SequenceEqual(pinned),
            };
        }
    }
}
