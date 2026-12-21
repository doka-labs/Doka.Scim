using System.Runtime.CompilerServices;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.AspNetCore.Scim.Tests.Rest;

namespace Doka.AspNetCore.Scim.Tests.Channels;

/// <summary>
///     One tenant with a SCIM, a REST and a file channel under one configuration, and a SCIM channel of a higher rank
///     that arranges one stored user, so that each kind of input meets the same rule of the SCIM pipeline.
/// </summary>
internal sealed partial class ScimPipelineLab : IAsyncDisposable
{
    /// <summary>The SCIM channel under test; the tenant channel arranges the stored user.</summary>
    private const string ScimChannel = "pipeline-scim";

    /// <summary>The file channel under test, a main source keyed by <c>externalId</c>.</summary>
    private const string FileChannel = "pipeline-file";

    /// <summary>The rank of every field the tested channels write; the arranging channel writes above it.</summary>
    private const int TestedRank = 1;

    private const string ArrangedUser = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"externalId":"P-1","userName":"alice",
        "displayName":"Alice"}
        """;

    private const string ArrangedBadgedUser = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User","urn:example:pipeline:badge"],"externalId":"P-1",
        "userName":"alice","displayName":"Alice","urn:example:pipeline:badge":{"badge":"B-1"}}
        """;

    private readonly ScimFileChannel _file;
    private readonly ScimRestTestHost _host;
    private readonly HostUnits _units;
    private readonly ScimResourceTypeDefinition _userType;

    private ScimPipelineLab(
        ScimRestTestHost host,
        ScimProviderTestPolicy policy,
        HostUnits units,
        ScimResourceTypeDefinition userType,
        string id
    )
    {
        _host = host;
        Policy = policy;
        _units = units;
        _userType = userType;
        _file = File(userType);
        Id = id;
    }

    /// <summary>
    ///     Gets the User type with an extension that every User must carry, which a lab started with it mounts.
    /// </summary>
    internal static ScimResourceTypeDefinition BadgedUserType { get; } = new(
        "User",
        "/Users",
        ScimIdentitySchemas.User,
        [
            new ScimSchemaExtension(ScimIdentitySchemas.EnterpriseUser, false),
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    BadgeSchema,
                    "Badge",
                    [new ScimAttributeDefinition("badge", ScimAttributeType.Text)]),
                true),
        ]);

    /// <summary>Gets the policy of the host, whose access decisions apply to every channel alike.</summary>
    internal ScimProviderTestPolicy Policy { get; }

    /// <summary>Gets the id of the stored user.</summary>
    internal string Id { get; }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    /// <summary>
    ///     Starts the host with the three tested channels, each allowed the operations and writing every field but the
    ///     excluded ones, and stores the user <c>P-1</c> through the tenant channel.
    /// </summary>
    internal static async Task<ScimPipelineLab> StartAsync(
        CancellationToken cancellationToken,
        ScimChannelOperations operations = ScimTestChannels.All,
        Func<string, bool>? notWritable = null,
        ScimResourceTypeDefinition? userType = null
    )
    {
        var type = userType ?? ScimIdentityResourceTypes.User;
        var units = new HostUnits();
        var scimChannel = new StrongBox<string>(ScimProviderTestPolicy.TenantId);
        var policy = new ScimProviderTestPolicy
        {
            MountedTypes = userType is null
                ? null
                : [type, ScimIdentityResourceTypes.Group],
            ChannelGrant = grantType => Grant(grantType, _ => false, TestedRank + 1),
            ExtraChannels = catalog =>
            [
                Tested(ScimChannel, ScimChannelKind.Scim, operations, notWritable, catalog),
                Tested(ScimRestTestHost.RestChannel, ScimChannelKind.Rest, operations, notWritable, catalog),
                Tested(FileChannel, ScimChannelKind.File, operations, notWritable, catalog),
            ],
            ChannelOf = _ => scimChannel.Value,
            ConfigureServices = units.Register,
        };

        var host = await ScimRestTestHost.StartAsync(
            cancellationToken,
            policy,
            userType is null
                ? null
                : RestChannel(type));

        var id = (await host.Scim.ReadAsync(
                HttpMethod.Post,
                "/Users",
                HttpStatusCode.Created,
                cancellationToken,
                userType is null
                    ? ArrangedUser
                    : ArrangedBadgedUser))
            .GetProperty("id")
            .GetString()
            ?? throw new InvalidOperationException("The arranged user has no id.");

        scimChannel.Value = ScimChannel;

        return new ScimPipelineLab(host, policy, units, type, id);
    }

    /// <summary>Sends a SCIM request as the tested SCIM channel and returns its status.</summary>
    internal async Task<HttpStatusCode> ScimAsync(
        HttpMethod method,
        string path,
        string json,
        CancellationToken cancellationToken,
        string? ifMatch = null
    ) => (await ScimDetailAsync(method, path, json, cancellationToken, ifMatch)).Status;

    /// <summary>Sends a SCIM request as the tested SCIM channel and returns its status and error detail.</summary>
    internal async Task<(HttpStatusCode Status, string? Detail)> ScimDetailAsync(
        HttpMethod method,
        string path,
        string json,
        CancellationToken cancellationToken,
        string? ifMatch = null
    )
    {
        using var request = new HttpRequestMessage(
            method,
            new Uri(ScimProviderTestHost.BasePath + path, UriKind.Relative));

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "client");
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        request.Content = new StringContent(json, Encoding.UTF8, "application/scim+json");
        using var response = await _host.Scim.Client.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        return (response.StatusCode, Detail(body));
    }

    /// <summary>Sends a record to the tested REST channel.</summary>
    internal Task<ScimRestAnswer> RestAsync(
        HttpMethod method,
        string path,
        string json,
        CancellationToken cancellationToken,
        string? ifMatch = null
    ) => _host.SendAsync(method, path, cancellationToken, json, ifMatch: ifMatch);

    /// <summary>
    ///     Runs a changes file with the one record through the tested file channel, without an HTTP context, and
    ///     returns the outcome of the record.
    /// </summary>
    internal async Task<ScimSourceSyncOutcome> FileAsync(
        string record,
        CancellationToken cancellationToken
    )
    {
        await using var scope = _host.Scim.Services.CreateAsyncScope();
        await _units.EnterAsync(scope.ServiceProvider, cancellationToken);
        var report = await _file.RunAsync(
            new ScimFileRunHost(
                new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "importer")], "job")),
                scope.ServiceProvider,
                new ScimResourceCatalog([_userType]),
                _units.Admission),
            new ScimSourceSnapshot(ScimSourceRow.ReadJsonArray(Encoding.UTF8.GetBytes("[" + record + "]")), []),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        return Assert.Single(report.Results)
            .Outcome;
    }

    /// <summary>Reads the display and given name of the stored user and the number of users from the store.</summary>
    internal async Task<(string? DisplayName, string? GivenName, int Users)> StoredAsync(
        CancellationToken cancellationToken
    )
    {
        await using var scope = _host.Scim.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IScimResourceService>();
        var inventory = new ScimProvisioningScope(
            ScimProviderTestPolicy.TenantId,
            ScimProviderTestPolicy.SourceId,
            "client").WithServiceBase(ScimProviderTestPolicy.ServiceBase);

        var user = await store.GetAsync(inventory, _userType, Id, cancellationToken)
            ?? throw new InvalidOperationException("The stored user is missing.");

        var users = await _host.Scim.CountAsync<ScimResourceRecord>(
            row => row.ResourceType == _userType.Name,
            cancellationToken);

        var resource = user.Resource;
        var given = resource.TryGetProperty("name", out var name) && name.TryGetProperty("givenName", out var value)
            ? value.GetString()
            : null;

        return (resource.TryGetProperty("displayName", out var display)
            ? display.GetString()
            : null, given, users);
    }

    private static string? Detail(
        string body
    )
    {
        if (body.Length == 0)
        {
            return null;
        }

        using var document = JsonDocument.Parse(body);

        return document.RootElement.TryGetProperty("detail", out var detail)
            ? detail.GetString()
            : null;
    }

    private static ScimChannel Tested(
        string id,
        ScimChannelKind kind,
        ScimChannelOperations operations,
        Func<string, bool>? notWritable,
        ScimResourceCatalog catalog
    ) => new(
        id,
        kind,
        operations,
        [],
        catalog
            .ResourceTypes
            .Select(type => Grant(type, notWritable ?? (_ => false), TestedRank))
            .ToList())
    {
        TenantId = ScimProviderTestPolicy.TenantId,
    };

    private static ScimChannelResourceGrant Grant(
        ScimResourceTypeDefinition type,
        Func<string, bool> notWritable,
        int rank
    )
    {
        var grant = ScimTestChannels.Except(type, _ => false, notWritable);

        return new ScimChannelResourceGrant(
            type.Name,
            grant.Read,
            grant.Write,
            grant.Write.ToDictionary(path => path, _ => rank, StringComparer.Ordinal));
    }
}
